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
            var whole = new MemoryStream(); bool tooBig = false;   // 한 메시지가 여러 조각으로 올 때 모음 (다시 연결할 때 몰린 움직임 · 긴 글)
            bool l = false, r = false, m = false;   // 이 연결이 누르고 있는 버튼 (끊기면 떼 줌)
            var sendLock = new SemaphoreSlim(1, 1);
            int[] want = null; var wantSig = new SemaphoreSlim(0); bool shotLogged = false;
            var ackSig = new SemaphoreSlim(0, 1);
            var fc = new Flow();
            bool vidOk = false, keyReq = true;
            var cursor = new ViewCursor();
            var curSig = new SemaphoreSlim(0, 1);
            void WakeCursor() { if (curSig.CurrentCount == 0) curSig.Release(); }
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
                var last = DateTime.MinValue; int[] sentW = null, bgW = null; long sentVer = -2, bgVer = -2; var bgAt = DateTime.MinValue;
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
                    int reqW = Math.Clamp(w[4], 16, 2560), reqH = Math.Clamp(w[5], 16, 2560);
                    int fps = fc.FrameRate(reqW * reqH, video);
                    var wait = 1000.0 / fps - (DateTime.Now - last).TotalMilliseconds;
                    if (wait > 0) { try { await Task.Delay((int)Math.Ceiling(wait), cts.Token); } catch { break; } }
                    if (!ReferenceEquals(w, Volatile.Read(ref want))) continue;
                    last = DateTime.Now;
                    try
                    {
                        var view = new Rectangle(w[0], w[1], Math.Clamp(w[2], 16, 16384), Math.Clamp(w[3], 16, 16384));
                        var rng = new Rectangle(w[6], w[7], Math.Clamp(w[8], 16, 32768), Math.Clamp(w[9], 16, 32768));
                        long ver = ScreenCap.Update(Rectangle.Union(view, rng));
                        double sc = fc.Scale(reqW * reqH, video, fps);
                        int ow = Math.Max(16, (int)(reqW * sc)), oh = Math.Max(16, (int)(reqH * sc));
                        if (video) { ow = Math.Max(64, (ow + 8) / 16 * 16); oh = Math.Max(64, (oh + 8) / 16 * 16); }
                        bool sizeSame = ow == encW && oh == encH;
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
                        if (same) continue;
                        byte[] pic = null; bool picKey = false;
                        if (video && ver >= 0)
                        {
                            bool force = keyReq; keyReq = false;
                            var t0 = Environment.TickCount64;
                            // 압축기는 60fps 기준이므로 낮은 전송 빈도에서도 한 장당 충분한 비트를 준다.
                            int encoderRate = Math.Min(24000, fc.Kbps * 60 / fps);
                            var h264 = ScreenCap.Video(vid, view, ow, oh, encoderRate, force, out bool key);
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
                            encW = ow; encH = oh;
                        }
                        if (!shotLogged) { shotLogged = true; Log.Write("트랙패드 화면 보기 시작 (" + (ver >= 0 ? "그래픽카드" : "GDI") + ")"); }
                        fc.Sent(pic.Length, picKey);
                        if (fc.Stat() is string st) Log.Write("트랙패드 화면 보기: " + (pic.Length > 0 && video && !vid.Off ? "영상 " : "JPEG ") + st);
                        await SendAsync(pic, WebSocketMessageType.Binary);
                        sentW = w; sentVer = ver;
                    }
                    catch (Exception e) { Log.Write("트랙패드 화면 사진 실패: " + e.Message); try { await Task.Delay(500, cts.Token); } catch { break; } }
                }
            });
            // 영상과 무관하게 한 곳에서만 좌표와 이동 번호를 함께 전송한다.
            var curTask = Task.Run(async () =>
            {
                PT lastP = default; int lastS = -1;
                while (!cts.IsCancellationRequested)
                {
                    try { await curSig.WaitAsync(Volatile.Read(ref want) == null ? Timeout.Infinite : 50, cts.Token); }
                    catch { break; }
                    if (Volatile.Read(ref want) == null) { lastS = -1; continue; }
                    var (cp, sq) = cursor.Snapshot();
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
                    if (!tooBig) whole.Write(buf, 0, res.Count);
                    if (whole.Length > 1 << 20) { tooBig = true; whole.SetLength(0); }   // 1MB 넘는 건 버림
                    if (!res.EndOfMessage) continue;
                    if (tooBig) { tooBig = false; continue; }
                    var text = Encoding.ASCII.GetString(whole.GetBuffer(), 0, (int)whole.Length);
                    whole.SetLength(0);
                    foreach (var line in text.Split('\n'))
                    {
                        var p = line.Split(',');
                        if (p.Length < 1 || p[0] == "") continue;
                        try
                        {
                            switch (p[0])
                            {
                                case "m":
                                    int dx = Int(p, 1), dy = Int(p, 2);
                                    if (Volatile.Read(ref want) != null)
                                    {
                                        cursor.Move(dx, dy, Int(p, 3, int.MaxValue), clamp);
                                        WakeCursor();
                                    }
                                    else if (dx != 0 || dy != 0) Send(new MI { dx = dx, dy = dy, flags = 0x0001 });
                                    break;
                                case "s": Wheel(Int(p, 1), Int(p, 2)); break;
                                case "d": Btn(p[1], false); Set(p[1], true); break;
                                case "u": Btn(p[1], true); Set(p[1], false); break;
                                case "c": Btn(p[1], false); Btn(p[1], true); break;
                                case "k": if (p.Length > 1) Input.SendHotkey(p[1]); break;
                                case "t": if (p.Length > 1) Input.TypeText(Uri.UnescapeDataString(p[1])); break;   // 폰 키보드로 친 글자 (\b 지우기 · \n 엔터)
                                case "z": BigCursor.Touch(); break;
                                case "g":
                                    cursor.Jump(Int(p, 1, 100000), Int(p, 2, 100000), Int(p, 3, int.MaxValue));
                                    WakeCursor(); break;
                                case "M": cursor.UpdateScreens(); await SendAsync(Encoding.UTF8.GetBytes("M," + Mons()), WebSocketMessageType.Text); break;
                                case "v":
                                    if (p.Length >= 11)
                                    {
                                        bool vo = p.Length >= 12 && p[11] == "1";
                                        if (vo && !Volatile.Read(ref vidOk)) keyReq = true;
                                        Volatile.Write(ref vidOk, vo);
                                        bool startView = Volatile.Read(ref want) == null;
                                        if (startView) cursor.Begin(Int(p, 12, int.MaxValue));
                                        Volatile.Write(ref want, Enumerable.Range(1, 10).Select(i => Int(p, i, 100000)).ToArray());
                                        if (startView) { if (wantSig.CurrentCount == 0) wantSig.Release(); WakeCursor(); }
                                    }
                                    else { Volatile.Write(ref want, null); WakeCursor(); }
                                    break;
                                case "a": fc.Ack(); if (ackSig.CurrentCount == 0) ackSig.Release(); break;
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
        internal sealed class Flow
        {
            readonly object _lk = new();
            readonly System.Collections.Generic.Queue<(long t, int b, bool k)> _sent = new();
            double _rttMin = 1e9, _rttMinNext = 1e9; long _rttAt = Environment.TickCount64;   // 1e9 = 아직 모름
            long _downAt, _upAt = Environment.TickCount64, _tierAt, _overAt, _winAt = Environment.TickCount64, _statAt = Environment.TickCount64;
            int _over, _sinceUp, _winBytes, _statN; double _thr = -1, _statD;
            double _tier = 1;
            public int Kbps { get; private set; } = 8000;
            public long JpegQ => Kbps >= 6000 ? 85 : Kbps >= 3000 ? 77 : Kbps >= 1500 ? 68 : 55;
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
                    // 작은 변경만 전송할 때는 왕복 지연만으로 대역폭 부족을 판단하지 않는다.
                    double limit = _rttMin + Math.Max(0.12, _rttMin);
                    if (d > limit && (_thr >= Kbps * 0.35 || b > 12000 || d > limit + 0.25))
                    {
                        if (now - _overAt > 500) _over = 0;
                        _overAt = now;
                        if (++_over >= 4) { _over = 0; Down(0.85); }
                    }
                    else if (d <= limit && ++_sinceUp >= 16 && now - _upAt > 1000 && now - _downAt > 3000)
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
            // 글자 선명도를 우선해 전송 빈도부터 줄이고 부족할 때만 해상도를 낮춘다.
            static double BitsPerPixel(bool video) => video ? 0.055 : 1.1;
            public int FrameRate(int px, bool video)
            {
                int fps = (int)(Kbps * 1000.0 / (px * BitsPerPixel(video)));
                return video ? Math.Clamp(fps, 14, 60) : Math.Clamp(fps, 5, 20);
            }

            public double Scale(int px, bool video, int fps)
            {
                lock (_lk)
                {
                    double want = Math.Sqrt(Kbps * 1000.0 / (px * fps * BitsPerPixel(video)));
                    long now = Environment.TickCount64;
                    int i = Array.IndexOf(Tiers, _tier);
                    if (i < Tiers.Length - 1 && want < _tier * 0.8 && now - _tierAt > 2000) { _tier = Tiers[i + 1]; _tierAt = now; }
                    else if (i > 0 && want >= Tiers[i - 1] * 0.96 && now - _tierAt > 3000) { _tier = Tiers[i - 1]; _tierAt = now; }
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
            return new JsonObject { ["mons"] = sorted, ["cursorSeq"] = true, ["all"] = new JsonObject { ["x"] = v.X, ["y"] = v.Y, ["w"] = v.Width, ["h"] = v.Height } }.ToJsonString();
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
                using var ep = new EncoderParameters(1); ep.Param[0] = new EncoderParameter(System.Drawing.Imaging.Encoder.Quality, q);
                outBmp.Save(ms, Jpg, ep);
                return ms.ToArray();
            }
            finally { outBmp.Dispose(); }
        }

        // 입력 도우미는 비동기다. 명령 직후의 GetCursorPos는 이전 이동 위치일 수 있다.
        sealed class ViewCursor
        {
            readonly object _gate = new();
            Rectangle[] _screens = Array.Empty<Rectangle>();
            PT _pos;
            int _seq;
            long _lastMove = -1000;

            public void UpdateScreens() => _screens = System.Windows.Forms.Screen.AllScreens.Select(s => s.Bounds).ToArray();

            public void Begin(int seq)
            {
                lock (_gate)
                {
                    _seq = Math.Max(_seq, seq);
                    _lastMove = -1000;
                    SyncIdle();
                }
            }

            void SyncIdle()
            {
                if (Environment.TickCount64 - _lastMove >= 100 && GetCursorPos(out var actual)) _pos = actual;
            }

            public (PT pos, int seq) Snapshot()
            {
                lock (_gate) { SyncIdle(); return (_pos, _seq); }
            }

            static PT Bound(PT p, Rectangle b) => new PT {
                X = Math.Clamp(p.X, b.Left, b.Right - 1),
                Y = Math.Clamp(p.Y, b.Top, b.Bottom - 1)
            };

            // 모니터 높이가 다르면 가상 바탕화면 안에도 커서가 갈 수 없는 빈 곳이 있다.
            PT OnScreen(PT p)
            {
                PT best = p; long distance = long.MaxValue;
                foreach (var screen in _screens)
                {
                    if (screen.Contains(p.X, p.Y)) return p;
                    var q = Bound(p, screen);
                    long x = p.X - q.X, y = p.Y - q.Y, d = x * x + y * y;
                    if (d < distance) { best = q; distance = d; }
                }
                return best;
            }

            void Apply(PT next, int seq)
            {
                _pos = OnScreen(next);
                _seq = Math.Max(_seq, seq);
                SetCur(_pos.X, _pos.Y);
                _lastMove = Environment.TickCount64;
            }

            public void Jump(int x, int y, int seq)
            {
                lock (_gate) Apply(new PT { X = x, Y = y }, seq);
            }

            public void Move(int dx, int dy, int seq, Rectangle? range)
            {
                lock (_gate)
                {
                    SyncIdle();
                    PT p = range.HasValue ? Bound(_pos, range.Value) : _pos;
                    p.X += dx; p.Y += dy;
                    Apply(range.HasValue ? Bound(p, range.Value) : p, seq);
                }
            }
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
