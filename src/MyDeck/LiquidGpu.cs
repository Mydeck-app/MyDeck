using System;
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Vortice.Direct3D11;
using Vortice.DXGI;
using Vortice.Mathematics;
using WM = System.Windows.Media;
using WMI = System.Windows.Media.Imaging;

namespace MyDeck
{
    /// 리퀴드 효과: docs\리퀴드 시안.html 의 WebGL 셰이더를 그대로 옮긴 그래픽카드 픽셀 셰이더 (웹 app.js LQ_FS와 같은 식)
    /// 버튼 하나를 (버튼 + 사방 여백) 크기의 그림으로 그려 줌: 바닥 배경 + 버튼 속 그림을 가장자리에서 굴절, RGB 갈라짐, 테두리 빛, 위아래 명암, 아래 그림자
    static class LiquidGpu
    {
        // 시안에서 사용자가 맞춘 값 (유리 두께 29 · 휘는 세기 33 · 테두리 빛 100)
        public const float Bev = 0.19f, Str = 0.14f, Lit = 1.0f;   // 기본값 = 사용자가 맞춘 값 (두께 19 · 세기 14 · 빛 100)
        public const float Pad = 0.25f;   // 그림자 자리 (버튼 크기 배수)

        const string Hlsl = @"
cbuffer C : register(b0) {
  float4 rc;      // 버튼 자리 (px): x, y, 너비, 높이
  float4 bgX;     // 배경 그림 uv.x = dot(bgX.xyz, (p,1))
  float4 bgY;
  float4 imX;     // 버튼 속 그림 uv
  float4 imY;
  float4 bgClip;  // 배경이 깔린 자리 (px): x0, y0, x1, y1
  float4 base;    // 판 바탕색 rgb, w = 배경 불투명도
  float rad, bev, str, lit;
  float hasImg, hasBg, io, edge;  // edge = 시안의 1.5 * res.x / 500 (판 너비 기준 테두리 빛 폭)
};
Texture2D bgT : register(t0);
Texture2D imT : register(t1);
SamplerState S : register(s0);

float sdf(float2 p) { float2 h = rc.zw * .5; float2 q = abs(p - rc.xy - h) - h + rad; return length(max(q, 0.)) + min(max(q.x, q.y), 0.) - rad; }
float3 back(float2 p) {
  float3 b = base.rgb;
  if (hasBg > .5) {
    p = clamp(p, bgClip.xy, bgClip.zw);   // 버튼판 바깥은 배경 가장자리를 늘려 씀 (예전엔 검은 바닥이 비쳤음)
    float2 uv = float2(dot(bgX.xyz, float3(p, 1.)), dot(bgY.xyz, float3(p, 1.)));
    float4 c = bgT.SampleLevel(S, clamp(uv, .001, .999), 0);
    b = b * (1. - c.a * base.w) + c.rgb * base.w;
  }
  return b;
}
float3 scene(float2 p) {
  float3 b = back(p);
  if (hasImg < .5) return b;
  float2 uv = float2(dot(imX.xyz, float3(p, 1.)), dot(imY.xyz, float3(p, 1.)));
  float4 c = imT.SampleLevel(S, clamp(uv, .001, .999), 0);
  float3 inside = b * (1. - c.a * io) + c.rgb * io;
  return lerp(inside, b, smoothstep(-rc.z * bev * .2, rc.z * bev * .6, sdf(p)));
}
float4 VS(uint id : SV_VertexID) : SV_Position { float2 t = float2((id << 1) & 2, id & 2); return float4(t * float2(2, -2) + float2(-1, 1), 0, 1); }
float4 PS(float4 pos : SV_Position) : SV_Target {
  float2 p = pos.xy;
  float d = sdf(p);
  if (d > .75) { float s = .38 * exp(-max(sdf(p - float2(0., rc.z * .05)), 0.) / (rc.z * .06)); return float4(0., 0., 0., s); }
  float w = rc.z * bev;
  // flat center: no bend, rim, glow or shade -> one scene read (same result, was 5)
  if (d <= -w && d <= -edge) {
    float3 c0 = scene(p);
    if (hasImg < .5) c0 = lerp(c0, float3(1., 1., 1.), .05);
    return float4(c0, 1.);
  }
  float e = 1.;
  float2 n = normalize(float2(sdf(p + float2(e, 0.)) - sdf(p - float2(e, 0.)), sdf(p + float2(0., e)) - sdf(p - float2(0., e))) + 1e-5);
  float k = 1. - saturate(-d / w);
  float bend = w * str * pow(k, 2.2);
  float3 col;
  col.r = scene(p + n * bend * .955).r;
  col.g = scene(p + n * bend).g;
  col.b = scene(p + n * bend * 1.045).b;
  if (hasImg < .5) col = lerp(col, float3(1., 1., 1.), .05);
  float facing = dot(n, normalize(float2(-.55, -.83)));
  float rim = smoothstep(-edge, 0., d) * (pow(max(facing, 0.), 2.) + .3 * pow(max(-facing, 0.), 2.) + .12);
  float glow = pow(k, 3.) * pow(abs(facing), 3.) * .18;
  float L = (rim * 1.2 + glow) * lit;
  // rim light colour (two more scene reads) only where the light is visible (skip below 1/255)
  if (L > .002) {
    float3 tint = (scene(p - n * w * .6) + scene(p + n * w * 1.2)) * .5;
    col += lerp(tint * 1.5 + .15, float3(1., 1., 1.), .45) * L;
  }
  col *= 1. - .10 * pow(k, 2.) * max(-n.y, -.2) * -1.;
  float a = 1. - smoothstep(-.75, .75, d);
  return float4(col * a, a);
}";

        [StructLayout(LayoutKind.Sequential)]
        struct Consts
        {
            public Vector4 rc, bgX, bgY, imX, imY, bgClip, bas;
            public float rad, bev, str, lit, hasImg, hasBg, io, edge;
        }

        [DllImport("d3dcompiler_47.dll", CharSet = CharSet.Ansi)]
        static extern int D3DCompile(byte[] src, nuint len, string name, IntPtr defines, IntPtr include, string entry, string target, uint f1, uint f2, out IntPtr code, out IntPtr errors);

        static unsafe byte[] BlobBytes(IntPtr blob)
        {
            var vt = *(IntPtr**)blob;
            var ptr = ((delegate* unmanaged[Stdcall]<IntPtr, IntPtr>)vt[3])(blob);
            var size = ((delegate* unmanaged[Stdcall]<IntPtr, nuint>)vt[4])(blob);
            var b = new byte[(int)size];
            Marshal.Copy(ptr, b, 0, b.Length);
            Marshal.Release(blob);
            return b;
        }
        static byte[] Compile(string entry, string target)
        {
            var src = System.Text.Encoding.ASCII.GetBytes(Hlsl);
            int hr = D3DCompile(src, (nuint)src.Length, "liquid", IntPtr.Zero, IntPtr.Zero, entry, target, 1 << 15 /* 최적화 3 */, 0, out var code, out var err);
            if (hr < 0)
            {
                string msg = err != IntPtr.Zero ? System.Text.Encoding.ASCII.GetString(BlobBytes(err)) : hr.ToString("X");
                throw new Exception("셰이더 만들기 실패: " + msg);
            }
            if (err != IntPtr.Zero) Marshal.Release(err);
            return BlobBytes(code);
        }

        static bool _tried, _ok;
        static ID3D11VertexShader _vs;
        static ID3D11PixelShader _ps;
        static ID3D11Buffer _cb;
        static ID3D11SamplerState _samp;
        static ID3D11DeviceContext _dc;   // 따로 쓰는 장면 기록판 (버튼판 Direct2D 상태를 건드리지 않게, 실행 뒤 원래 상태로 되돌림)
        static ID3D11ShaderResourceView _none;

        public static bool Ready
        {
            get
            {
                if (_tried) return _ok;
                _tried = true;
                try
                {
                    var dev = Gpu.D3D;
                    _vs = dev.CreateVertexShader(Compile("VS", "vs_4_0"));
                    _ps = dev.CreatePixelShader(Compile("PS", "ps_4_0"));
                    _cb = dev.CreateBuffer(new BufferDescription((uint)((Marshal.SizeOf<Consts>() + 15) / 16 * 16), BindFlags.ConstantBuffer, ResourceUsage.Default));
                    _samp = dev.CreateSamplerState(new SamplerDescription(Filter.MinMagMipLinear, TextureAddressMode.Clamp, TextureAddressMode.Clamp, TextureAddressMode.Clamp));
                    _dc = dev.CreateDeferredContext();
                    _none = Srv(new byte[] { 0, 0, 0, 0 }, 1, 1);
                    _ok = true;
                    Log.Write("리퀴드 셰이더 준비됨");
                }
                catch (Exception e) { Log.Write("리퀴드 셰이더 못 씀 → 예전 방식: " + e.Message); _ok = false; }
                return _ok;
            }
        }

        static unsafe ID3D11ShaderResourceView Srv(byte[] px, int w, int h)
        {
            var desc = new Texture2DDescription(Format.B8G8R8A8_UNorm, (uint)w, (uint)h, 1, 1, BindFlags.ShaderResource);
            fixed (byte* p = px)
            {
                using var tex = Gpu.D3D.CreateTexture2D(desc, new SubresourceData((IntPtr)p, (uint)(w * 4)));
                return Gpu.D3D.CreateShaderResourceView(tex);
            }
        }
        // 그림(움짤 장면 하나하나 포함) → 셰이더가 읽는 그림 (한 번 만든 건 기억)
        static readonly ConditionalWeakTable<WMI.BitmapSource, Holder> _tex = new();
        sealed class Holder { public ID3D11ShaderResourceView V; public int W, H; ~Holder() { V?.Dispose(); } }
        static Holder Tex(WMI.BitmapSource src)
        {
            if (src == null) return null;
            if (_tex.TryGetValue(src, out var hit)) return hit;
            WMI.BitmapSource s = src;
            if (s.Format != WM.PixelFormats.Pbgra32) s = new WMI.FormatConvertedBitmap(s, WM.PixelFormats.Pbgra32, null, 0);
            int w = s.PixelWidth, h = s.PixelHeight;
            var px = new byte[w * h * 4];
            s.CopyPixels(px, w * 4, 0);
            var r = new Holder { V = Srv(px, w, h), W = w, H = h };
            _tex.AddOrUpdate(src, r);
            return r;
        }
        public static (int w, int h) SizeOf(WMI.BitmapSource src) => Tex(src) is { } t ? (t.W, t.H) : (0, 0);

        /// 한 버튼의 그림판 (그래픽카드 그림 + 그것을 Direct2D로 그릴 그림)
        public sealed class Target : IDisposable
        {
            public ID3D11Texture2D Tex; public ID3D11RenderTargetView Rtv; public Vortice.Direct2D1.ID2D1Bitmap1 Bmp; public int N;
            public void Dispose() { Bmp?.Dispose(); Rtv?.Dispose(); Tex?.Dispose(); Bmp = null; Rtv = null; Tex = null; }
        }

        public struct Job
        {
            public int N;                       // 그림판 크기 (px, 정사각)
            public float KeyPx, PadPx, RadPx;   // 버튼 크기·여백·둥글기 (px)
            public Matrix3x2 PxToDeck;          // 그림판 px → 버튼판 좌표 (배경 자리 계산용)
            public WMI.BitmapSource Bg; public RectF BgDst, BgClip; public float BgOpacity;
            public WMI.BitmapSource Img; public Matrix3x2 PxToImgUv; public float ImgOpacity;
            public Vector3 Base;
            public float Bev, Str, Lit;         // 유리 두께·휘는 세기·테두리 빛
        }

        public static void Render(Vortice.Direct2D1.ID2D1DeviceContext ctx, ref Target t, in Job j)
        {
            if (t == null || t.N != j.N || t.Tex == null)
            {
                t?.Dispose();
                t ??= new Target();
                t.N = j.N;
                t.Tex = Gpu.D3D.CreateTexture2D(new Texture2DDescription(Format.B8G8R8A8_UNorm, (uint)j.N, (uint)j.N, 1, 1, BindFlags.RenderTarget | BindFlags.ShaderResource));
                t.Rtv = Gpu.D3D.CreateRenderTargetView(t.Tex);
                using var surf = t.Tex.QueryInterface<IDXGISurface>();
                t.Bmp = ctx.CreateBitmapFromDxgiSurface(surf, new Vortice.Direct2D1.BitmapProperties1(
                    new Vortice.DCommon.PixelFormat(Format.B8G8R8A8_UNorm, Vortice.DCommon.AlphaMode.Premultiplied), 96, 96, Vortice.Direct2D1.BitmapOptions.None));
            }
            var bg = Tex(j.Bg); var im = Tex(j.Img);
            var c = new Consts
            {
                rc = new Vector4(j.PadPx, j.PadPx, j.KeyPx, j.KeyPx),
                bas = new Vector4(j.Base, j.BgOpacity),
                rad = j.RadPx, bev = j.Bev, str = j.Str, lit = j.Lit,
                hasImg = im != null ? 1 : 0, hasBg = bg != null ? 1 : 0, io = j.ImgOpacity,
                edge = 1.5f * (j.KeyPx / 0.28f) / 500f,
            };
            if (bg != null)
            {
                // px → 버튼판 좌표 → 배경 그림 uv (꽉 채운 자리 BgDst 기준)
                var m = j.PxToDeck * Matrix3x2.CreateTranslation(-j.BgDst.X, -j.BgDst.Y) * Matrix3x2.CreateScale(1 / j.BgDst.Width, 1 / j.BgDst.Height);
                c.bgX = new Vector4(m.M11, m.M21, m.M31, 0); c.bgY = new Vector4(m.M12, m.M22, m.M32, 0);
                Matrix3x2.Invert(j.PxToDeck, out var inv);
                var a = Vector2.Transform(new Vector2(j.BgClip.X, j.BgClip.Y), inv);
                var b = Vector2.Transform(new Vector2(j.BgClip.X + j.BgClip.Width, j.BgClip.Y + j.BgClip.Height), inv);
                c.bgClip = new Vector4(Math.Min(a.X, b.X), Math.Min(a.Y, b.Y), Math.Max(a.X, b.X), Math.Max(a.Y, b.Y));
            }
            if (im != null)
            {
                var m = j.PxToImgUv;
                c.imX = new Vector4(m.M11, m.M21, m.M31, 0); c.imY = new Vector4(m.M12, m.M22, m.M32, 0);
            }
            var dc = _dc;
            dc.UpdateSubresource(c, _cb);
            dc.IASetPrimitiveTopology(Vortice.Direct3D.PrimitiveTopology.TriangleList);
            dc.VSSetShader(_vs);
            dc.PSSetShader(_ps);
            dc.PSSetConstantBuffer(0, _cb);
            dc.PSSetSampler(0, _samp);
            dc.PSSetShaderResources(0, new[] { bg?.V ?? _none, im?.V ?? _none });
            dc.RSSetViewport(new Vortice.Mathematics.Viewport(0, 0, j.N, j.N));
            dc.OMSetRenderTargets(t.Rtv);
            dc.OMSetBlendState(null);
            dc.ClearRenderTargetView(t.Rtv, new Vortice.Mathematics.Color4(0, 0, 0, 0));
            dc.Draw(3, 0);
            using var list = dc.FinishCommandList(false);
            Gpu.D3D.ImmediateContext.ExecuteCommandList(list, true);   // 실행 뒤 원래 상태로 (Direct2D가 쓰던 상태 그대로)
            if (_dump != null && _dumped < 8 && t.N > 150) Dump(t);
        }

        // 확인용: MYDECK_LQDUMP 폴더가 정해져 있으면 처음 몇 개를 그림 파일로 남김 (평소엔 안 씀)
        static readonly string _dump = Environment.GetEnvironmentVariable("MYDECK_LQDUMP");
        static int _dumped;
        static unsafe void Dump(Target t)
        {
            try
            {
                var imm = Gpu.D3D.ImmediateContext;
                var d = new Texture2DDescription(Format.B8G8R8A8_UNorm, (uint)t.N, (uint)t.N, 1, 1, BindFlags.None, ResourceUsage.Staging, CpuAccessFlags.Read);
                using var st = Gpu.D3D.CreateTexture2D(d);
                imm.CopyResource(st, t.Tex);
                var m = imm.Map(st, 0, MapMode.Read);
                var px = new byte[t.N * t.N * 4];
                for (int y = 0; y < t.N; y++) Marshal.Copy(m.DataPointer + (nint)(y * m.RowPitch), px, y * t.N * 4, t.N * 4);
                imm.Unmap(st, 0);
                var bs = WMI.BitmapSource.Create(t.N, t.N, 96, 96, WM.PixelFormats.Pbgra32, null, px, t.N * 4);
                var enc = new WMI.PngBitmapEncoder(); enc.Frames.Add(WMI.BitmapFrame.Create(bs));
                System.IO.Directory.CreateDirectory(_dump);
                using var fs = System.IO.File.Create(System.IO.Path.Combine(_dump, $"lq{_dumped++}.png"));
                enc.Save(fs);
            }
            catch (Exception e) { Log.Write("리퀴드 저장 실패: " + e.Message); _dumped = 99; }
        }
    }
}
