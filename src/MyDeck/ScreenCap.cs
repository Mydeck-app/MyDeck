using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Threading;
using Vortice.Direct3D;
using Vortice.Direct3D11;
using Vortice.DXGI;

namespace MyDeck
{
    /// 트랙패드 화면 보기용 화면 찍기 (그래픽카드): DXGI 화면 복제로 모니터 그림을 그래픽카드 안에서 받고,
    /// 그래픽카드에서 반씩 줄인 그림(밉맵)을 만들어 필요한 크기에 가까운 것만 가져옴 (CPU로 큰 그림을 옮기거나 줄이지 않음)
    /// 화면 보기를 쓰는 동안만 켜 두고 5초 동안 안 쓰면 다 놓음. 안 되는 때(보안 화면 등)는 null → 부르는 쪽이 GDI로
    static class ScreenCap
    {
        sealed class Out
        {
            public IDXGIOutput1 O; public ID3D11Device Dev; public ID3D11DeviceContext Ctx;
            public IDXGIOutputDuplication Dup; public ID3D11Texture2D Last; public ID3D11ShaderResourceView Srv;
            public Rectangle R; public int Levels; public bool Has, MipsStale;
            public ID3D11Texture2D Stage; public int StageW, StageH;
        }

        static readonly object _lk = new();
        static List<Out> _outs;
        static readonly List<ID3D11Device> _devs = new();
        static DateTime _used, _failUntil;
        static Timer _idle;
        static long _ver;
        static bool _logged;

        /// 화면이 바뀔 때마다 늘어나는 번호 (안 바뀌었으면 사진을 다시 안 보냄). -1 = 그래픽카드 찍기 못 씀
        public static long Update(Rectangle rc)
        {
            lock (_lk)
            {
                if (!Ensure()) return -1;
                try
                {
                    foreach (var o in _outs) if (o.R.IntersectsWith(rc)) Acquire(o);
                    return _ver;
                }
                catch (Exception e) { Fail(e); return -1; }
            }
        }

        /// PC 화면 rc 를 ow×oh 로 (32bpp). 못 하면 null
        public static Bitmap Read(Rectangle rc, int ow, int oh)
        {
            lock (_lk)
            {
                if (!Ensure()) return null;
                try
                {
                    // 그래픽카드에서 반씩 줄인 단계 중 요청 크기보다 작아지지 않는 가장 작은 것
                    int L = 0;
                    while (L < 12 && (rc.Width >> (L + 1)) >= ow && (rc.Height >> (L + 1)) >= oh) L++;
                    int bw = Math.Max(1, rc.Width >> L), bh = Math.Max(1, rc.Height >> L);
                    var bmp = new Bitmap(bw, bh, PixelFormat.Format32bppRgb);
                    using (var g = Graphics.FromImage(bmp)) g.Clear(Color.Black);
                    foreach (var o in _outs)
                    {
                        var i = Rectangle.Intersect(o.R, rc);
                        if (i.Width <= 0 || i.Height <= 0 || !o.Has) continue;
                        int lv = Math.Min(L, o.Levels - 1);
                        if (lv > 0 && o.MipsStale) { o.Ctx.GenerateMips(o.Srv); o.MipsStale = false; }
                        int ow0 = Math.Max(1, o.R.Width >> lv), oh0 = Math.Max(1, o.R.Height >> lv);
                        int sx0 = (i.X - o.R.X) >> lv, sy0 = (i.Y - o.R.Y) >> lv;
                        int sx1 = Math.Min(ow0, (i.Right - o.R.X + (1 << lv) - 1) >> lv), sy1 = Math.Min(oh0, (i.Bottom - o.R.Y + (1 << lv) - 1) >> lv);
                        int cw = sx1 - sx0, ch = sy1 - sy0;
                        if (cw <= 0 || ch <= 0) continue;
                        if (o.Stage == null || o.StageW < cw || o.StageH < ch)
                        {
                            o.Stage?.Dispose();
                            o.StageW = Math.Max(cw, o.StageW); o.StageH = Math.Max(ch, o.StageH);
                            o.Stage = o.Dev.CreateTexture2D(new Texture2DDescription(Format.B8G8R8A8_UNorm, (uint)o.StageW, (uint)o.StageH, 1, 1, BindFlags.None, ResourceUsage.Staging, CpuAccessFlags.Read));
                        }
                        o.Ctx.CopySubresourceRegion(o.Stage, 0, 0, 0, 0, o.Last, (uint)lv, new Vortice.Mathematics.Box(sx0, sy0, 0, sx1, sy1, 1));
                        var m = o.Ctx.Map(o.Stage, 0, MapMode.Read);
                        try
                        {
                            // 이 모니터 몫을 결과 그림의 제자리에 (단계 L 기준 좌표)
                            int dx = Math.Max(0, (i.X - rc.X) >> L), dy = Math.Max(0, (i.Y - rc.Y) >> L);
                            int w = Math.Min(cw, bw - dx), h = Math.Min(ch, bh - dy);
                            if (w > 0 && h > 0)
                            {
                                var bd = bmp.LockBits(new Rectangle(dx, dy, w, h), ImageLockMode.WriteOnly, PixelFormat.Format32bppRgb);
                                try
                                {
                                    unsafe
                                    {
                                        for (int y = 0; y < h; y++)
                                            Buffer.MemoryCopy((byte*)m.DataPointer + (long)y * m.RowPitch, (byte*)bd.Scan0 + (long)y * bd.Stride, (long)w * 4, (long)w * 4);
                                    }
                                }
                                finally { bmp.UnlockBits(bd); }
                            }
                        }
                        finally { o.Ctx.Unmap(o.Stage, 0); }
                    }
                    if (bw == ow && bh == oh) return bmp;
                    // 남은 조금만 CPU로 맞춤 (반 단계보다 작게만 줄임 → 가벼움)
                    var outBmp = new Bitmap(ow, oh, PixelFormat.Format32bppRgb);
                    using (var g2 = Graphics.FromImage(outBmp))
                    {
                        g2.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.Bilinear; g2.PixelOffsetMode = PixelOffsetMode.Half;
                        g2.DrawImage(bmp, new Rectangle(0, 0, ow, oh));
                    }
                    bmp.Dispose();
                    return outBmp;
                }
                catch (Exception e) { Fail(e); return null; }
            }
        }

        static void Acquire(Out o)
        {
            if (o.Dup == null) { try { o.Dup = o.O.DuplicateOutput(o.Dev); } catch { return; } }
            var hr = o.Dup.AcquireNextFrame(o.Has ? 0u : 150u, out var info, out var res);
            if (hr.Code == Vortice.DXGI.ResultCode.WaitTimeout.Code) return;
            if (hr.Code == Vortice.DXGI.ResultCode.AccessLost.Code) { o.Dup.Dispose(); o.Dup = null; return; }   // 해상도 바뀜 · 전체 화면 게임 등: 다음에 다시
            hr.CheckError();
            try
            {
                if (!o.Has || info.LastPresentTime != 0)   // 그림이 바뀐 때만 (커서만 움직였으면 그대로)
                {
                    using var tex = res.QueryInterface<ID3D11Texture2D>();
                    var d = tex.Description;
                    if (d.Width != (uint)o.R.Width || d.Height != (uint)o.R.Height) { /* 돌린 모니터 등: 크기가 다르면 건너뜀 */ }
                    else { o.Ctx.CopySubresourceRegion(o.Last, 0, 0, 0, 0, tex, 0); o.MipsStale = true; o.Has = true; _ver++; }
                }
            }
            finally { res.Dispose(); o.Dup.ReleaseFrame(); }
        }

        static bool Ensure()
        {
            _used = DateTime.Now;
            if (_outs != null) return true;
            if (DateTime.Now < _failUntil) return false;
            try
            {
                var outs = new List<Out>();
                using var f = DXGI.CreateDXGIFactory1<IDXGIFactory1>();
                for (uint a = 0; f.EnumAdapters1(a, out var ad).Success; a++)
                {
                    using (ad)
                    {
                        ID3D11Device dev = null;
                        for (uint k = 0; ad.EnumOutputs(k, out var op).Success; k++)
                        {
                            using (op)
                            {
                                var desc = op.Description;
                                if (!desc.AttachedToDesktop) continue;
                                var r = desc.DesktopCoordinates;
                                var R = new Rectangle(r.Left, r.Top, r.Right - r.Left, r.Bottom - r.Top);
                                if (R.Width <= 0 || R.Height <= 0) continue;
                                if (dev == null)
                                {
                                    D3D11.D3D11CreateDevice(ad, DriverType.Unknown, DeviceCreationFlags.BgraSupport,
                                        new[] { FeatureLevel.Level_11_1, FeatureLevel.Level_11_0, FeatureLevel.Level_10_1, FeatureLevel.Level_10_0 }, out dev).CheckError();
                                    _devs.Add(dev);
                                }
                                var o = new Out { O = op.QueryInterface<IDXGIOutput1>(), Dev = dev, Ctx = dev.ImmediateContext, R = R };
                                o.Last = dev.CreateTexture2D(new Texture2DDescription(Format.B8G8R8A8_UNorm, (uint)R.Width, (uint)R.Height, 1, 0,
                                    BindFlags.ShaderResource | BindFlags.RenderTarget, ResourceUsage.Default, CpuAccessFlags.None, 1, 0, ResourceOptionFlags.GenerateMips));
                                o.Levels = (int)o.Last.Description.MipLevels;
                                o.Srv = dev.CreateShaderResourceView(o.Last);
                                outs.Add(o);
                            }
                        }
                    }
                }
                if (outs.Count == 0) throw new Exception("모니터 없음");
                _outs = outs;
                _idle ??= new Timer(_ => { lock (_lk) { if (_outs != null && (DateTime.Now - _used).TotalSeconds > 5) Free(); } }, null, 2000, 2000);
                if (!_logged) { _logged = true; Log.Write($"화면 찍기: 그래픽카드 (모니터 {outs.Count}개)"); }
                return true;
            }
            catch (Exception e) { Fail(e); return false; }
        }

        static void Fail(Exception e)
        {
            Log.Write("화면 찍기 그래픽카드 실패, 잠깐 GDI로: " + e.Message);
            Free();
            _failUntil = DateTime.Now.AddSeconds(10);
        }

        static void Free()
        {
            if (_outs != null)
                foreach (var o in _outs)
                {
                    try { o.Dup?.Dispose(); } catch { }
                    try { o.Stage?.Dispose(); o.Srv?.Dispose(); o.Last?.Dispose(); o.O?.Dispose(); } catch { }
                }
            _outs = null;
            foreach (var d in _devs) { try { d.ImmediateContext.Dispose(); d.Dispose(); } catch { } }
            _devs.Clear();
        }
    }
}
