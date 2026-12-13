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
            var ackSig = new SemaphoreSlim(0);
            var fc = new Flow();
            bool vidOk = false, keyReq = true;
            int mseq = 0; var curSig = new SemaphoreSlim(0);   // 폰이 보낸 이동 번호: 커서 자리와 같이 돌려줘서 폰이 맞춰 봄
            var vid = new ScreenCap.Vid();
            Rectangle? clamp = null;
            var cts = new CancellationTokenSource();
            async Task SendAsync(byte[] b, WebSocketMessageType t)
            {
                await sendLock.WaitAsync();
                try { if (ws.State == WebSocketState.Open) await ws.SendAsync(b, t, true, CancellationToken.None); }
                finally { sendLock.Release(); }
            }
            // 화면 사진 일꾼: 받기와 따로 (사진을 만드는 동안에도 손가락 움직임은 바로 처리)
            // 영상(H.264)이 되면 영상, 아니면 JPEG. 폰이 받았다는 답(a)이 오는 시간으로 망 속도를 보고 화질 · 크기를 맞춤
            var shooter = Task.Run(async () =>
            {
                var last = DateTime.MinValue; int[] sentW = null, bgW = null; long sentVer = -2, bgVer = -2; var bgAt = DateTime.MinValue; PT sentCur = default;
                int encW = 0, encH = 0; bool vidLogged = false;
                while (!cts.IsCancellationRequested)
                {
                    var w = Volatile.Read(ref want);
                    if (w == null) { sentW = null; bgW = null; try { await wantSig.WaitAsync(cts.Token); } catch { break; } continue; }
                    bool video = Volatile.Read(ref vidOk) && !vid.Off;
                    if (!fc.CanSend(video))   // 폰이 아직 못 받은 게 많음: 받을 때까지 (1.5초 넘으면 잃어버린 셈 치고 다시)
                    {
                        bool got; try { got = await ackSig.WaitAsync(1500, cts.Token); } catch { break; }
                        if (!got) fc.Lost();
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
                        int reqW = Math.Clamp(w[4], 16, 2560), reqH = Math.Clamp(w[5], 16, 2560);
                        double sc = fc.Scale(reqW * reqH, video);
                        int ow = Math.Max(16, (int)(reqW * sc)), oh = Math.Max(16, (int)(reqH * sc));
                        if (video) { ow = Math.Max(64, (ow + 8) / 16 * 16); oh = Math.Max(64, (oh + 8) / 16 * 16); }
                        bool sizeSame = video ? (ow == encW && oh == encH) : true;
                        bool same = ver >= 0 && ver == sentVer && ReferenceEquals(w, sentW) && sizeSame && !(video && keyReq);
                        // 바탕(범위 전체 저화질): 범위가 바뀌면 바로, 화면이 바뀌었으면 1초마다 (느린 망이면 3초)
                        double bgGap = fc.Kbps < 1500 ? 3000 : 1000;
                        if (bgW == null || bgW[6] != w[6] || bgW[7] != w[7] || bgW[8] != w[8] || bgW[9] != w[9] || (ver != bgVer && (DateTime.Now - bgAt).TotalMilliseconds > bgGap) || ver < 0 && (DateTime.Now - bgAt).TotalMilliseconds > 2000)
                        {
                            double k = Math.Min(1, Math.Min(720.0 / rng.Width, 720.0 / rng.Height));
                            var bg = Shot(rng, Math.Max(16, (int)(rng.Width * k)), Math.Max(16, (int)(rng.Height * k)), 1, 55L, ver >= 0);
                            await SendAsync(bg, WebSocketMessageType.Binary);
                            bgW = w; bgVer = ver; bgAt = DateTime.Now;
                        }
                        if (same)
                        {
                            GetCursorPos(out var cp);
                            if (cp.X != sentCur.X || cp.Y != sentCur.Y) { sentCur = cp; await SendAsync(Encoding.ASCII.GetBytes($"c,{cp.X},{cp.Y},{Volatile.Read(ref mseq)}"), WebSocketMessageType.Text); }
                            continue;
                        }
                        byte[] pic = null; bool picKey = false;
                        if (video && ver >= 0)
                        {
                            bool force = keyReq; keyReq = false;
                            var t0 = Environment.TickCount64;
                            var h264 = ScreenCap.Video(vid, view, ow, oh, fc.Kbps, force, out bool key);
                            if (h264 != null)
                            {
                                encW = ow; encH = oh;
                                if (!vidLogged) { vidLogged = true; Log.Write($"트랙패드 화면 보기: 영상 {vid.Name} ({Environment.TickCount64 - t0}ms)"); }
                                if (h264.Length == 0) { keyReq |= force; continue; }   // 압축기가 이번 장을 안 내놓음
                                pic = Header(view, key ? 3 : 2, h264); picKey = key;
                            }
                            else keyReq = true;
                        }
                        if (pic == null)
                        {
                            if (video && vid.Off) await SendAsync(Encoding.ASCII.GetBytes("V,0"), WebSocketMessageType.Text);   // 폰: 영상 끔
                            pic = Shot(view, ow, oh, 0, fc.JpegQ, ver >= 0);
                        }
                        if (!shotLogged) { shotLogged = true; Log.Write("트랙패드 화면 보기 시작 (" + (ver >= 0 ? "그래픽카드" : "GDI") + ")"); }
                        fc.Sent(pic.Length, picKey);
                        if (fc.Stat() is string st) Log.Write("트랙패드 화면 보기: " + (pic.Length > 0 && video && !vid.Off ? "영상 " : "JPEG ") + st);
                        await SendAsync(pic, WebSocketMessageType.Binary);
                        sentW = w; sentVer = ver; GetCursorPos(out sentCur);
                    }
                    catch (Exception e) { Log.Write("트랙패드 화면 사진 실패: " + e.Message); try { await Task.Delay(500, cts.Token); } catch { break; } }
                }
            });
            // 커서 알림 일꾼: 폰이 움직이면 곧바로 실제 커서 자리를 돌려줌 (화면 그림과 따로, 받기는 막지 않음)
            var curTask = Task.Run(async () =>
            {
                PT lastP = default; int lastS = -1;
                while (!cts.IsCancellationRequested)
                {
                    try { await curSig.WaitAsync(cts.Token); } catch { break; }
                    while (curSig.CurrentCount > 0) curSig.Wait(0);   // 몰린 건 하나로
                    if (Volatile.Read(ref want) == null) continue;
                    GetCursorPos(out var cp); int sq = Volatile.Read(ref mseq);
                    if (cp.X == lastP.X && cp.Y == lastP.Y && sq == lastS) continue;
                    lastP = cp; lastS = sq;
                    try { await SendAsync(Encoding.ASCII.GetBytes($"c,{cp.X},{cp.Y},{sq}"), WebSocketMessageType.Text); } catch { }
                    try { await Task.Delay(8, cts.Token); } catch { break; }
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
                                case "m":
                                    Move(Int(p, 1), Int(p, 2), clamp);
                                    if (p.Length > 3) { Volatile.Write(ref mseq, Int(p, 3, int.MaxValue)); curSig.Release(); }
                                    break;
                                case "s": Wheel(Int(p, 1), Int(p, 2)); break;
                                case "d": Btn(p[1], false); Set(p[1], true); break;
                                case "u": Btn(p[1], true); Set(p[1], false); break;
                                case "c": Btn(p[1], false); Btn(p[1], true); break;
                                case "k": if (p.Length > 1) Input.SendHotkey(p[1]); break;
                                case "t": if (p.Length > 1) Input.TypeText(Uri.UnescapeDataString(p[1])); break;   // 폰 키보드로 친 글자 (\b 지우기 · \n 엔터)
                                case "z": BigCursor.Touch(); break;
                                case "g": SetCur(Int(p, 1, 100000), Int(p, 2, 100000)); break;
                                case "M": await SendAsync(Encoding.UTF8.GetBytes("M," + Mons()), WebSocketMessageType.Text); break;
                                case "v":
                                    if (p.Length >= 11)
                                    {
                                        bool vo = p.Length >= 12 && p[11] == "1";
                                        if (vo && !Volatile.Read(ref vidOk)) keyReq = true;
                                        Volatile.Write(ref vidOk, vo);
                                        Volatile.Write(ref want, Enumerable.Range(1, 10).Select(i => Int(p, i, 100000)).ToArray()); wantSig.Release();
                                    }
                                    else Volatile.Write(ref want, null);
                                    break;
                                case "a": fc.Ack(); ackSig.Release(); break;
                                case "K": keyReq = true; break;   // 폰 영상 풀기 실패: 키 프레임부터 다시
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
                try { await curTask; } catch { }
                vid.Dispose();
                try { ws.Dispose(); } catch { }
            }
            void Set(string b, bool v) { if (b == "l") l = v; else if (b == "r") r = v; else if (b == "m") m = v; }
        }

        static byte[] Header(Rectangle r, int kind, byte[] body)
        {
            GetCursorPos(out var cp);
            var b = new byte[28 + body.Length];
            int o = 0;
            foreach (var v in new[] { r.X, r.Y, r.Width, r.Height, cp.X, cp.Y, kind }) { BitConverter.TryWriteBytes(b.AsSpan(o), v); o += 4; }
            body.CopyTo(b, 28);
            return b;
        }

        /// 망 속도 맞추기: 보낸 장마다 폰이 답(a)을 보냄. 답이 오는 데 걸린 시간이 가장 짧을 때보다 계속 길어지면 망이 밀리는 것 →
        /// 실제로 받은 양(초당 비트)에 맞춰 비트레이트를 낮춤. 안 밀리면 조금씩 올림. 비트레이트로 크기(해상도 단계)와 JPEG 화질도 정함
        /// 와이파이는 가끔 튀므로 한 번 늦은 건 무시하고, 키 프레임(큰 장)은 재지 않음
        sealed class Flow
        {
            readonly object _lk = new();
            readonly System.Collections.Generic.Queue<(long t, int b, bool k)> _sent = new();
            double _rttMin = 1e9, _rttMinNext = 1e9; long _rttAt = Environment.TickCount64;   // 1e9 = 아직 모름
            long _downAt, _upAt = Environment.TickCount64, _tierAt, _overAt, _winAt = Environment.TickCount64, _statAt = Environment.TickCount64;
            int _over, _sinceUp, _winBytes, _statN; double _thr = -1, _statD;
            double _tier = 1;
            public int Kbps { get; private set; } = 6000;
            public long JpegQ => Kbps >= 6000 ? 70 : Kbps >= 3000 ? 62 : Kbps >= 1500 ? 55 : 45;
            static readonly double[] Tiers = { 1, 0.75, 0.56, 0.42 };

            public bool CanSend(bool video)
            {
                lock (_lk)
                {
                    double rtt = _rttMin < 1e8 ? _rttMin : 0.1;
                    int max = (int)Math.Ceiling(rtt * 60 * 1.5) + 1;
                    max = video ? Math.Clamp(max, 3, 12) : Math.Clamp(max, 2, 4);
                    return _sent.Count < max;
                }
            }
            public void Sent(int bytes, bool key) { lock (_lk) _sent.Enqueue((Environment.TickCount64, bytes, key)); }
            public void Lost() { lock (_lk) { _sent.Clear(); Down(0.7); } }
            public void Ack()
            {
                lock (_lk)
                {
                    if (_sent.Count == 0) return;
                    long now = Environment.TickCount64;
                    var (t, b, k) = _sent.Dequeue();
                    double d = (now - t) / 1000.0;
                    _statN++; _statD += d;
                    // 실제로 받은 양: 1초마다
                    _winBytes += b;
                    if (now - _winAt >= 1000) { double kb = _winBytes * 8.0 / (now - _winAt); _thr = _thr < 0 ? kb : _thr * 0.6 + kb * 0.4; _winBytes = 0; _winAt = now; }
                    if (k) return;
                    _rttMin = Math.Min(_rttMin, d); _rttMinNext = Math.Min(_rttMinNext, d);
                    if (now - _rttAt > 6000 && _rttMinNext < 1e8) { _rttMin = _rttMinNext; _rttMinNext = 1e9; _rttAt = now; }   // 6초마다 다시 (경로가 바뀌어도 따라감)
                    double limit = _rttMin + Math.Max(0.1, _rttMin);
                    if (d > limit)
                    {
                        if (now - _overAt > 400) _over = 0;   // 이어서 늦을 때만 셈
                        _overAt = now;
                        if (++_over >= 4) { _over = 0; Down(0.85); }
                    }
                    else if (d < _rttMin + 0.04 && ++_sinceUp >= 20 && now - _upAt > 1000 && now - _downAt > 3000)
                    { Kbps = Math.Min(20000, (int)(Kbps * 1.15)); _upAt = now; _sinceUp = 0; }
                }
            }
            void Down(double f)
            {
                long now = Environment.TickCount64;
                if (now - _downAt < 1000) return;
                int k = (int)(Kbps * f);
                if (_thr > 0) k = Math.Min(k, Math.Max((int)(_thr * 0.9), (int)(Kbps * 0.6)));   // 받은 만큼으로 (한 번에 너무 많이는 안 내림)
                Kbps = Math.Max(500, k); _downAt = now; _sinceUp = 0;
            }
            /// 30초에 한 번 로그용 (없으면 null)
            public string Stat()
            {
                lock (_lk)
                {
                    long now = Environment.TickCount64;
                    if (now - _statAt < 30000 || _statN == 0) return null;
                    var r = $"{_statN * 1000.0 / (now - _statAt):0}장/초 · {Kbps / 1000.0:0.0}Mbps · 받은 {Math.Max(0, _thr) / 1000:0.0}Mbps · 지연 {_statD / _statN * 1000:0}ms (최소 {(_rttMin < 1e8 ? _rttMin * 1000 : 0):0}) · 크기 {_tier:0.##}";
                    _statAt = now; _statN = 0; _statD = 0;
                    return r;
                }
            }
            /// 요청 크기에서 얼마나 줄일지 (비트레이트에 맞춰, 자주 안 바뀌게 단계로)
            public double Scale(int px, bool video)
            {
                lock (_lk)
                {
                    double bpp = video ? 0.04 : 0.9;   // 화소당 비트 (JPEG은 훨씬 큼)
                    double want = Math.Sqrt(Math.Min(1, Kbps * 1000.0 / (px * 60 * bpp)));
                    long now = Environment.TickCount64;
                    int i = Array.IndexOf(Tiers, _tier);
                    if (i < Tiers.Length - 1 && want < _tier * 0.8 && now - _tierAt > 2000) { _tier = Tiers[i + 1]; _tierAt = now; }
                    else if (i > 0 && want > Tiers[i - 1] * 1.05 && now - _tierAt > 3000) { _tier = Tiers[i - 1]; _tierAt = now; }
                    return _tier;
                }
            }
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
                if (x != q.X || y != q.Y) SetCur(x, y);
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
        // 입력 도우미가 켜져 있으면 그쪽으로 (관리자 권한 창에도 들어감)
        static void Send(MI mi) { var a = new[] { new INPUT { type = 0, mi = mi } }; if (!InputHelper.TrySend(a)) SendInput(1, a, Marshal.SizeOf<INPUT>()); }
        static void SetCur(int x, int y) { if (!InputHelper.TrySetCursor(x, y)) SetCursorPos(x, y); }
        [DllImport("user32.dll")] static extern uint SendInput(uint n, INPUT[] i, int size);
        [DllImport("user32.dll")] static extern bool SetCursorPos(int x, int y);
        [DllImport("user32.dll")] static extern bool GetCursorPos(out PT p);
    }
}
