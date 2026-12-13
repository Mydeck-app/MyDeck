using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.WebSockets;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;

namespace MyDeck
{
    /// 폰 · 아이패드 트랙패드: 웹소켓으로 손가락 움직임을 받아 PC 마우스로 (SendInput)
    /// 한 줄에 하나:
    ///  "m,dx,dy" 이동 · "s,dx,dy" 스크롤 · "d,l" 누름 · "u,l" 뗌 (l 왼쪽 · r 오른쪽 · m 가운데) · "c,l" 클릭
    ///  "k,alt+left" 단축키 (제스처) · "z" 만지는 중 (커서 크게) · "M" 모니터 목록 · "g,x,y" 커서를 그 자리로
    ///  "v,x,y,w,h,ow,oh,rx,ry,rw,rh" 화면 보기 시작 · 바꾸기: PC 화면 x,y,w,h 를 ow×oh 로 계속 보냄 + 범위 rx,ry,rw,rh 전체를 저화질 바탕으로
    ///  "v" 화면 보기 끝 · "a" 사진 한 장 받음 (받지 않은 사진은 2장까지만: 느린 연결에서 쌓이지 않게)
    ///  "r,x,y,w,h" 폰에서 보내는 커서 이동을 이 안으로 가둠 · "r" 풀기 (끊기면 풀림. PC 마우스는 그대로)
    /// 사진(이진): 앞 28바이트 x, y, w, h, 커서 x, 커서 y, 종류(0 화면 · 1 바탕) · 화면이 그대로면 사진 대신 "c,x,y" 커서만
    static class Pad
    {
        static int _socks;
        public static async Task Accept(HttpListenerContext ctx)
        {
            WebSocket ws;
            try { ws = (await ctx.AcceptWebSocketAsync(null)).WebSocket; }
            catch { ctx.Response.StatusCode = 500; ctx.Response.Close(); return; }
            if (Interlocked.Increment(ref _socks) == 1) Log.Write("트랙패드 연결됨");
            var buf = new byte[4096];
            bool l = false, r = false, m = false;   // 이 연결이 누르고 있는 버튼 (끊기면 떼 줌)
            var sendLock = new SemaphoreSlim(1, 1);
            int[] want = null; var wantSig = new SemaphoreSlim(0); bool shotLogged = false;
            int credits = 2; var ackSig = new SemaphoreSlim(0);
            Rectangle? clamp = null;
            var cts = new CancellationTokenSource();
            async Task SendAsync(byte[] b, WebSocketMessageType t)
            {
                await sendLock.WaitAsync();
                try { if (ws.State == WebSocketState.Open) await ws.SendAsync(b, t, true, CancellationToken.None); }
                finally { sendLock.Release(); }
            }
            // 화면 사진 일꾼: 받기와 따로 (사진을 만드는 동안에도 손가락 움직임은 바로 처리)
            var shooter = Task.Run(async () =>
            {
                var last = DateTime.MinValue; int[] sentW = null, bgW = null; long sentVer = -2, bgVer = -2; var bgAt = DateTime.MinValue; PT sentCur = default;
                while (!cts.IsCancellationRequested)
                {
                    var w = Volatile.Read(ref want);
                    if (w == null) { sentW = null; bgW = null; try { await wantSig.WaitAsync(cts.Token); } catch { break; } continue; }
                    if (Volatile.Read(ref credits) <= 0)   // 폰이 아직 못 받은 사진이 2장: 받을 때까지 (1.5초 넘으면 잃어버린 셈 치고 다시)
                    {
                        bool got; try { got = await ackSig.WaitAsync(1500, cts.Token); } catch { break; }
                        if (!got) Volatile.Write(ref credits, 2);
                        continue;
                    }
                    var wait = 16 - (DateTime.Now - last).TotalMilliseconds;   // 초당 60장까지
                    if (wait > 0) { try { await Task.Delay((int)Math.Ceiling(wait), cts.Token); } catch { break; } }
                    last = DateTime.Now;
                    try
                    {
                        var view = new Rectangle(w[0], w[1], Math.Clamp(w[2], 16, 16384), Math.Clamp(w[3], 16, 16384));
                        var rng = new Rectangle(w[6], w[7], Math.Clamp(w[8], 16, 32768), Math.Clamp(w[9], 16, 32768));
                        long ver = ScreenCap.Update(Rectangle.Union(view, rng));
                        bool same = ver >= 0 && ver == sentVer && ReferenceEquals(w, sentW);
                        // 바탕(범위 전체 저화질): 범위가 바뀌면 바로, 화면이 바뀌었으면 1초마다
                        if (bgW == null || bgW[6] != w[6] || bgW[7] != w[7] || bgW[8] != w[8] || bgW[9] != w[9] || (ver != bgVer && (DateTime.Now - bgAt).TotalMilliseconds > 1000) || ver < 0 && (DateTime.Now - bgAt).TotalMilliseconds > 2000)
                        {
                            double k = Math.Min(1, Math.Min(720.0 / rng.Width, 720.0 / rng.Height));
                            var bg = Shot(rng, Math.Max(16, (int)(rng.Width * k)), Math.Max(16, (int)(rng.Height * k)), 1, 55L, ver >= 0);
                            await SendAsync(bg, WebSocketMessageType.Binary);
                            bgW = w; bgVer = ver; bgAt = DateTime.Now;
                        }
                        if (same)
                        {
                            GetCursorPos(out var cp);
                            if (cp.X != sentCur.X || cp.Y != sentCur.Y) { sentCur = cp; await SendAsync(Encoding.ASCII.GetBytes($"c,{cp.X},{cp.Y}"), WebSocketMessageType.Text); }
                            continue;
                        }
                        var jpg = Shot(view, Math.Clamp(w[4], 16, 2560), Math.Clamp(w[5], 16, 2560), 0, 70L, ver >= 0);
                        if (!shotLogged) { shotLogged = true; Log.Write("트랙패드 화면 보기 시작 (" + (ver >= 0 ? "그래픽카드" : "GDI") + ")"); }
                        Interlocked.Decrement(ref credits);
                        await SendAsync(jpg, WebSocketMessageType.Binary);
                        sentW = w; sentVer = ver; GetCursorPos(out sentCur);
                    }
                    catch (Exception e) { Log.Write("트랙패드 화면 사진 실패: " + e.Message); try { await Task.Delay(500, cts.Token); } catch { break; } }
                }
            });
            try
            {
                while (ws.State == WebSocketState.Open)
                {
                    var res = await ws.ReceiveAsync(buf, CancellationToken.None);
                    if (res.MessageType == WebSocketMessageType.Close) break;
                    if (!res.EndOfMessage) continue;   // 짧은 메시지만 씀
                    foreach (var line in Encoding.ASCII.GetString(buf, 0, res.Count).Split('\n'))
                    {
                        var p = line.Split(',');
                        if (p.Length < 1 || p[0] == "") continue;
                        try
                        {
                            switch (p[0])
                            {
                                case "m": Move(Int(p, 1), Int(p, 2), clamp); break;
                                case "s": Wheel(Int(p, 1), Int(p, 2)); break;
                                case "d": Btn(p[1], false); Set(p[1], true); break;
                                case "u": Btn(p[1], true); Set(p[1], false); break;
                                case "c": Btn(p[1], false); Btn(p[1], true); break;
                                case "k": if (p.Length > 1) Input.SendHotkey(p[1]); break;
                                case "z": BigCursor.Touch(); break;
                                case "g": SetCursorPos(Int(p, 1, 100000), Int(p, 2, 100000)); break;
                                case "M": await SendAsync(Encoding.UTF8.GetBytes("M," + Mons()), WebSocketMessageType.Text); break;
                                case "v":
                                    if (p.Length >= 11) { Volatile.Write(ref want, Enumerable.Range(1, 10).Select(i => Int(p, i, 100000)).ToArray()); wantSig.Release(); }
                                    else Volatile.Write(ref want, null);
                                    break;
                                case "a": Interlocked.Increment(ref credits); if (Volatile.Read(ref credits) > 2) Volatile.Write(ref credits, 2); ackSig.Release(); break;
                                case "r": clamp = p.Length >= 5 ? new Rectangle(Int(p, 1, 100000), Int(p, 2, 100000), Math.Max(1, Int(p, 3, 100000)), Math.Max(1, Int(p, 4, 100000))) : null; break;
                                case "p": await SendAsync(Encoding.ASCII.GetBytes("p," + (p.Length > 1 ? p[1] : "")), WebSocketMessageType.Text); break;   // 지연 재기
                            }
                        }
                        catch { }
                    }
                }
            }
            catch { }
            finally
            {
                cts.Cancel();
                if (l) Btn("l", true); if (r) Btn("r", true); if (m) Btn("m", true);
                if (Interlocked.Decrement(ref _socks) == 0) { Log.Write("트랙패드 끊김"); BigCursor.Restore(); }
                try { await shooter; } catch { }
                try { ws.Dispose(); } catch { }
            }
            void Set(string b, bool v) { if (b == "l") l = v; else if (b == "r") r = v; else if (b == "m") m = v; }
        }

        static int Int(string[] p, int i, int lim = 5000) => p.Length > i && int.TryParse(p[i], out var v) ? Math.Clamp(v, -lim, lim) : 0;

        /// 모니터 목록 [{n 번호(윈도우 디스플레이 번호), x, y, w, h, p 주 모니터}] + 전체 범위
        static string Mons()
        {
            var a = new JsonArray();
            foreach (var s in System.Windows.Forms.Screen.AllScreens)
            {
                var digits = new string(s.DeviceName.Where(char.IsDigit).ToArray());
                int n = int.TryParse(digits, out var nn) ? nn : 0;
                a.Add(new JsonObject { ["n"] = n, ["x"] = s.Bounds.X, ["y"] = s.Bounds.Y, ["w"] = s.Bounds.Width, ["h"] = s.Bounds.Height, ["p"] = s.Primary });
            }
            var sorted = new JsonArray(a.OrderBy(x => x["n"]!.GetValue<int>()).Select(x => x!.DeepClone()).ToArray());
            var v = System.Windows.Forms.SystemInformation.VirtualScreen;
            return new JsonObject { ["mons"] = sorted, ["all"] = new JsonObject { ["x"] = v.X, ["y"] = v.Y, ["w"] = v.Width, ["h"] = v.Height } }.ToJsonString();
        }

        static readonly ImageCodecInfo Jpg = ImageCodecInfo.GetImageEncoders().First(c => c.FormatID == ImageFormat.Jpeg.Guid);

        /// PC 화면 r 을 ow×oh 로 줄여 JPEG. 앞 28바이트: x, y, w, h, 커서 x, 커서 y, 종류 (int, 리틀 엔디언)
        /// 그래픽카드로 먼저 (gpu), 안 되면 GDI
        static byte[] Shot(Rectangle r, int ow, int oh, int kind, long q, bool gpu)
        {
            ow = Math.Clamp(ow, 16, r.Width); oh = Math.Clamp(oh, 16, r.Height);
            var outBmp = gpu ? ScreenCap.Read(r, ow, oh) : null;
            if (outBmp == null)
            {
                using var src = new Bitmap(r.Width, r.Height, PixelFormat.Format32bppRgb);
                using (var g = Graphics.FromImage(src)) g.CopyFromScreen(r.X, r.Y, 0, 0, r.Size, CopyPixelOperation.SourceCopy);
                outBmp = new Bitmap(ow, oh, PixelFormat.Format24bppRgb);
                using var g2 = Graphics.FromImage(outBmp);
                g2.InterpolationMode = InterpolationMode.Bilinear; g2.PixelOffsetMode = PixelOffsetMode.Half;
                g2.DrawImage(src, new Rectangle(0, 0, ow, oh));
            }
            try
            {
                using var ms = new MemoryStream();
                GetCursorPos(out var cp);
                foreach (var v in new[] { r.X, r.Y, r.Width, r.Height, cp.X, cp.Y, kind }) ms.Write(BitConverter.GetBytes(v));
                var ep = new EncoderParameters(1); ep.Param[0] = new EncoderParameter(System.Drawing.Imaging.Encoder.Quality, q);
                outBmp.Save(ms, Jpg, ep);
                return ms.ToArray();
            }
            finally { outBmp.Dispose(); }
        }

        /// 커서 이동. 가둠(c)이 있으면: 벽 쪽으로 미는 건 버리고, 넘어갔으면 안으로 되돌림 (폰에서 온 이동만)
        static void Move(int dx, int dy, Rectangle? c)
        {
            if (dx == 0 && dy == 0) return;
            if (c is Rectangle b)
            {
                GetCursorPos(out var p);
                if ((dx < 0 && p.X <= b.Left) || (dx > 0 && p.X >= b.Right - 1)) dx = 0;
                if ((dy < 0 && p.Y <= b.Top) || (dy > 0 && p.Y >= b.Bottom - 1)) dy = 0;
                if (dx == 0 && dy == 0) return;
                Send(new MI { dx = dx, dy = dy, flags = 0x0001 });
                GetCursorPos(out var q);
                int x = Math.Clamp(q.X, b.Left, b.Right - 1), y = Math.Clamp(q.Y, b.Top, b.Bottom - 1);
                if (x != q.X || y != q.Y) SetCursorPos(x, y);
                return;
            }
            Send(new MI { dx = dx, dy = dy, flags = 0x0001 });
        }
        static void Wheel(int dx, int dy)
        {
            if (dy != 0) Send(new MI { data = dy, flags = 0x0800 });   // 세로 (+ 위로)
            if (dx != 0) Send(new MI { data = dx, flags = 0x1000 });   // 가로 (+ 오른쪽)
        }
        static void Btn(string b, bool up)
        {
            uint f = b switch { "l" => up ? 0x0004u : 0x0002u, "r" => up ? 0x0010u : 0x0008u, "m" => up ? 0x0040u : 0x0020u, _ => 0 };
            if (f != 0) Send(new MI { flags = f });
        }

        [StructLayout(LayoutKind.Sequential)] struct MI { public int dx, dy; public int data; public uint flags, time; public IntPtr extra; }
        [StructLayout(LayoutKind.Sequential)] struct INPUT { public uint type; public MI mi; }   // 64비트에서 40바이트 (마우스 칸이 가장 큼)
        [StructLayout(LayoutKind.Sequential)] struct PT { public int X, Y; }
        static void Send(MI mi) { var a = new[] { new INPUT { type = 0, mi = mi } }; SendInput(1, a, Marshal.SizeOf<INPUT>()); }
        [DllImport("user32.dll")] static extern uint SendInput(uint n, INPUT[] i, int size);
        [DllImport("user32.dll")] static extern bool SetCursorPos(int x, int y);
        [DllImport("user32.dll")] static extern bool GetCursorPos(out PT p);
    }
}
