using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace MyDeck
{
    /// 폰/아이패드와 PC 편집 창이 쓰는 작은 웹 서버
    class Server
    {
        public static Server I;
        // 웹페이지 그림 받기: 공개 주소로만 (로그인한 기기가 PC를 거쳐 공유기 관리 화면 같은 집 안 주소를 열 수 없게)
        static readonly System.Net.Http.HttpClient _web = SiteIcon.PublicClient(TimeSpan.FromSeconds(10));
        public int Port { get; private set; }
        public bool LanEnabled { get; private set; }
        public string StartError { get; private set; }

        HttpListener _http;
        readonly ConcurrentDictionary<Guid, BlockingCollection<string>> _subs = new();
        readonly ConcurrentDictionary<string, (int count, DateTime until)> _fails = new();
        static readonly string Host = Dns.GetHostName().ToLowerInvariant();

        public Func<string> PickFile;          // PC에서 파일 선택 창 (UI 스레드에서)
        public Func<bool> GetAutostart;
        public Action<bool> SetAutostart;
        public Func<bool> TailnetReady;        // 밖에서 쓰기(Tailscale) 방화벽 규칙이 있는지
        public Action PhoneSetup;              // 폰 연결 설정 스크립트 실행 (관리자 권한)
        public Func<JsonObject> GetTops;       // 버튼판마다 '항상 위'인지

        public Server()
        {
            I = this;
            Store.I.Changed += v => Broadcast("config", v.ToString());
            Store.I.TokensCleared += () => Broadcast("logout", "0");
            // 상태 보내기: 자동 폴더 목록(dyn, 30KB 넘음)은 바뀔 때만. 아니면 빼고 dynSame (폰이 1초마다 37KB씩 받던 것)
            string lastDyn = null;
            State.Changed += s =>
            {
                var dyn = s["dyn"]?.ToJsonString() ?? "";
                if (dyn == lastDyn && s["dyn"] != null)
                {
                    var o = new JsonObject();
                    foreach (var kv in s) if (kv.Key != "dyn") o[kv.Key] = kv.Value?.DeepClone();
                    o["dynSame"] = true;
                    Broadcast("state", o.ToJsonString());
                }
                else { lastDyn = dyn; Broadcast("state", s.ToJsonString()); }
            };
            MyDeck.Funnel.Changed += () => Broadcast("funnel", MyDeck.Funnel.State);
        }

        public void Start()
        {
            Port = Store.I.Settings.Int("port", Defaults.Port);
            _http = new HttpListener();
            _http.Prefixes.Add($"http://+:{Port}/");
            try { _http.Start(); LanEnabled = true; }
            catch (HttpListenerException e)
            {
                // 관리자 설정(폰 연결 설정)이 안 돼 있으면 PC 안에서만 열림
                _http.Close();
                _http = new HttpListener();
                _http.Prefixes.Add($"http://localhost:{Port}/");
                // 멀티뷰·사이트 볼륨 확장은 127.0.0.1로 접속함. localhost만 열면 그 접속이 400(잘못된 호스트)으로 막힘. 관리자 권한 없이도 열 수 있음
                _http.Prefixes.Add($"http://127.0.0.1:{Port}/");
                try { _http.Start(); }
                catch (HttpListenerException)
                {
                    _http.Close();
                    _http = new HttpListener();
                    _http.Prefixes.Add($"http://localhost:{Port}/");
                    try { _http.Start(); Log.Write("127.0.0.1 열기 실패 (멀티뷰 연동 불가할 수 있음)"); }
                    catch (HttpListenerException e2) { StartError = e2.Message; Log.Write("서버 시작 실패: " + e2.Message); return; }
                }
                LanEnabled = false;
                Log.Write($"LAN 접속 불가 (폰 연결 설정 필요): {e.Message}");
            }
            Log.Write($"서버 시작 :{Port} lan={LanEnabled}");
            // 요청이 한꺼번에 와도 일꾼이 모자라 기다리지 않게 (실시간 연결은 따로 돌지만, 켜질 때 폰 · 확장이 몰림)
            ThreadPool.GetMinThreads(out var wMin, out var ioMin);
            ThreadPool.SetMinThreads(Math.Max(wMin, 32), ioMin);
            BigCursor.Startup();   // 트랙패드 큰 커서가 남아 있으면 되돌림
            new Thread(Loop) { IsBackground = true, Name = "http" }.Start();
        }

        void Loop()
        {
            while (_http.IsListening)
            {
                HttpListenerContext ctx;
                try { ctx = _http.GetContext(); } catch { break; }
                Task.Run(() =>
                {
                    try { Handle(ctx); }
                    catch (Exception e)
                    {
                        Log.Write("요청 처리 오류: " + e.Message);
                        try { Send(ctx, 500, new JsonObject { ["error"] = e.Message }); } catch { }
                    }
                });
            }
        }

        public static List<string> LanIps()
        {
            var res = new List<string>();
            foreach (var ni in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (ni.OperationalStatus != OperationalStatus.Up || ni.NetworkInterfaceType == NetworkInterfaceType.Loopback) continue;
                var props = ni.GetIPProperties();
                if (props.GatewayAddresses.Count == 0) continue;   // 공유기에 붙은 것만
                foreach (var a in props.UnicastAddresses)
                    if (a.Address.AddressFamily == AddressFamily.InterNetwork && IsPrivate(a.Address)) res.Add(a.Address.ToString());
            }
            return res.Distinct().OrderBy(x => x.StartsWith("192.168.") ? 0 : 1).ToList();
        }

        public List<string> Urls() => LanEnabled ? LanIps().Select(ip => $"http://{ip}:{Port}").ToList() : new List<string>();

        // Tailscale(100.64.0.0/10) 주소: 밖에서(데이터·다른 와이파이) 접속용
        public static List<string> TailnetIps()
        {
            var res = new List<string>();
            foreach (var ni in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (ni.OperationalStatus != OperationalStatus.Up) continue;
                foreach (var a in ni.GetIPProperties().UnicastAddresses)
                    if (IsTailnet(a.Address)) res.Add(a.Address.ToString());
            }
            return res.Distinct().ToList();
        }

        public List<string> RemoteUrls() => LanEnabled ? TailnetIps().Select(ip => $"http://{ip}:{Port}").ToList() : new List<string>();

        static bool IsTailnet(IPAddress ip)
        {
            if (ip.IsIPv4MappedToIPv6) ip = ip.MapToIPv4();
            if (ip.AddressFamily != AddressFamily.InterNetwork) return false;
            var b = ip.GetAddressBytes();
            return b[0] == 100 && b[1] >= 64 && b[1] <= 127;
        }

        internal static bool IsPrivate(IPAddress ip)
        {
            if (ip.IsIPv4MappedToIPv6) ip = ip.MapToIPv4();
            if (IPAddress.IsLoopback(ip)) return true;
            if (ip.AddressFamily == AddressFamily.InterNetworkV6) return ip.IsIPv6LinkLocal || ip.IsIPv6UniqueLocal;
            var b = ip.GetAddressBytes();
            return b[0] == 10 || (b[0] == 172 && b[1] >= 16 && b[1] <= 31) || (b[0] == 192 && b[1] == 168) || (b[0] == 169 && b[1] == 254);
        }

        // ---------------- 요청 처리 ----------------
        class Req
        {
            public HttpListenerContext Ctx;
            public string Path, Method, Ip;
            public bool Local;
            public string Token => Ctx.Request.Cookies["deck_token"]?.Value ?? "";
            public bool Tailnet;   // Tailscale로 들어온 내 기기 (내 Tailscale 계정에 로그인한 기기만 이 길로 올 수 있음) → PIN 없이
            public bool Funnel;    // 공개 주소(밖에서 쓰기)로 들어옴 → 인터넷 누구나일 수 있음, 꼭 PIN
            public bool Authed => Local || Tailnet || Store.I.TokenValid(Token);
        }

        void Handle(HttpListenerContext ctx)
        {
            var rq = ctx.Request;
            var addr = rq.RemoteEndPoint.Address;
            if (addr.IsIPv4MappedToIPv6) addr = addr.MapToIPv4();
            var r = new Req { Ctx = ctx, Path = rq.Url.AbsolutePath, Method = rq.HttpMethod, Ip = addr.ToString(), Local = IPAddress.IsLoopback(addr) };
            if (!r.Local && r.Path.StartsWith("/api/")) Store.I.TouchToken(r.Token, r.Ip);

            // 같은 공유기, 또는 Tailscale로 들어와 이 PC의 Tailscale 주소로 받은 요청만
            var local = rq.LocalEndPoint?.Address;
            bool viaTailnet = IsTailnet(addr) && local != null && IsTailnet(local);
            r.Tailnet = viaTailnet;
            // 밖에서 쓰기 도우미가 넘겨준 요청: PC 안에서 온 것처럼 보이지만 믿지 않음 (표시는 도우미가 늘 덮어씀)
            if (r.Local && rq.Headers["X-MyDeck-Funnel"] != null)
            {
                r.Local = false; r.Tailnet = false; r.Funnel = true;
                var xff = (rq.Headers["X-Forwarded-For"] ?? "").Split(',')[0].Trim();
                r.Ip = xff != "" ? "funnel:" + xff : "funnel";
                if (r.Path.StartsWith("/api/mv/") || r.Path.StartsWith("/api/site/")) { Send(ctx, 403, new JsonObject { ["error"] = "forbidden" }); return; }
            }
            if (!IsPrivate(addr) && !viaTailnet) { Send(ctx, 403, new JsonObject { ["error"] = "같은 네트워크에서만 접속 가능" }); return; }
            if (!HostOk(rq.UserHostName)) { Send(ctx, 403, new JsonObject { ["error"] = "bad host" }); return; }
            if (r.Path.StartsWith("/api/mv/")) { MvRequest(r); return; }
            // 사이트 볼륨 확장 (이 PC에서만, 웹소켓)
            if (r.Path == "/api/site/ws")
            {
                var o = rq.Headers["Origin"] ?? "";
                if (!r.Local || !rq.IsWebSocketRequest || (o != "" && !o.StartsWith("chrome-extension://"))) { Send(ctx, 403, new JsonObject { ["error"] = "forbidden" }); return; }
                _ = Site.Accept(ctx);   // 비동기로: 연결이 붙어 있는 동안 일꾼을 붙잡지 않음
                return;
            }

            // 폰 · 아이패드 트랙패드 (웹소켓): 로그인한 기기, 이 페이지에서 연 것만
            if (r.Path == "/api/pad/ws")
            {
                var o = rq.Headers["Origin"];
                var hn = r.Funnel ? rq.Headers["X-Forwarded-Host"] ?? "" : rq.UserHostName;
                bool ok = o != null && Uri.TryCreate(o, UriKind.Absolute, out var pu) && string.Equals(pu.Authority, hn, StringComparison.OrdinalIgnoreCase);
                if (!rq.IsWebSocketRequest || !r.Authed || !ok) { Send(ctx, 403, new JsonObject { ["error"] = "forbidden" }); return; }
                _ = Pad.Accept(ctx);   // 비동기로: 연결이 붙어 있는 동안 일꾼을 붙잡지 않음
                return;
            }

            if (r.Method == "POST")
            {
                // 다른 웹사이트가 몰래 보내는 요청 차단
                var origin = rq.Headers["Origin"];
                var hostName = r.Funnel ? rq.Headers["X-Forwarded-Host"] ?? "" : rq.UserHostName;
                bool originOk = origin == null || (Uri.TryCreate(origin, UriKind.Absolute, out var ou) && string.Equals(ou.Authority, hostName, StringComparison.OrdinalIgnoreCase));
                if (rq.Headers["X-Deck"] != "1" || !originOk)
                { Send(ctx, 403, new JsonObject { ["error"] = "forbidden" }); return; }
                JsonObject body;
                try
                {
                    if (rq.ContentLength64 > 96 * 1024 * 1024) throw new Exception("크기 초과");
                    // 폰이 큰 설정을 gzip으로 줄여 보낼 수 있음 (LTE에서 180KB → 20KB 안팎)
                    Stream input = rq.InputStream;
                    if (string.Equals(rq.Headers["Content-Encoding"], "gzip", StringComparison.OrdinalIgnoreCase))
                        input = new System.IO.Compression.GZipStream(input, System.IO.Compression.CompressionMode.Decompress);
                    using var sr = new StreamReader(new Limited(input, 96L * 1024 * 1024), Encoding.UTF8);
                    var txt = sr.ReadToEnd();
                    body = string.IsNullOrWhiteSpace(txt) ? new JsonObject() : (JsonNode.Parse(txt) as JsonObject ?? new JsonObject());
                }
                catch (Exception e) { Send(ctx, 400, new JsonObject { ["error"] = "잘못된 요청: " + e.Message }); return; }
                Post(r, body);
                return;
            }
            Get(r);
        }

        internal static bool HostOk(string host)
        {
            if (string.IsNullOrEmpty(host)) return false;
            var h = host.ToLowerInvariant();
            if (h.StartsWith("[")) h = h.Substring(1, Math.Max(0, h.IndexOf(']') - 1));
            else if (h.Contains(':')) h = h.Substring(0, h.LastIndexOf(':'));
            if (h == "localhost" || h == Host || h == Host + ".local") return true;
            return IPAddress.TryParse(h, out _);   // IP로 직접 접속은 OK (DNS 리바인딩 차단)
        }

        void Get(Req r)
        {
            var ctx = r.Ctx;
            switch (r.Path)
            {
                case "/api/state":
                    if (!r.Authed) { Send(ctx, 401, new JsonObject { ["error"] = "pin" }); return; }
                    var cfg = Store.I.Get();
                    if (!r.Local) ((JsonObject)cfg["settings"]).Remove("pin");
                    Send(ctx, 200, new JsonObject { ["config"] = cfg, ["local"] = r.Local, ["state"] = State.Current.DeepClone() });
                    return;
                case "/api/push/key":   // 폰 알림 구독용 공개 열쇠
                    if (!r.Authed) { Send(ctx, 401, new JsonObject { ["error"] = "pin" }); return; }
                    Send(ctx, 200, new JsonObject { ["key"] = Push.PublicKey });
                    return;
                case "/api/info":
                    if (!r.Authed) { Send(ctx, 401, new JsonObject { ["error"] = "pin" }); return; }
                    var info = new JsonObject
                    {
                        ["urls"] = new JsonArray(Urls().Select(u => (JsonNode)u).ToArray()),
                        // 기상·취침 스크립트가 있는지 (버튼 목록에 넣을지)
                        ["pc"] = Paths.HasPcScript,
                        ["remote"] = new JsonArray(RemoteUrls().Select(u => (JsonNode)u).ToArray()),
                        ["lan"] = LanEnabled, ["local"] = r.Local,
                    };
                    if (r.Local && GetAutostart != null) info["autostart"] = GetAutostart();
                    if (r.Local && TailnetReady != null) info["tailnetReady"] = TailnetReady();
                    if (r.Local) info["funnel"] = MyDeck.Funnel.Info();
                    else if (MyDeck.Funnel.State == "ready") info["funnelUrl"] = MyDeck.Funnel.Url;
                    if (GetTops != null) info["tops"] = GetTops();
                    // CPU 온도: 읽는 중이면 값, 아니면 켜기 필요 (PC에서 '켜기' → UAC)
                    info["cpuTemp"] = CpuTempHelper.Read();
                    info["inputHelper"] = InputHelper.Ping() ? 2 : InputHelper.Registered ? 1 : 0;   // 2 켜짐 · 1 등록만 · 0 없음
                    Send(ctx, 200, info);
                    return;
                case "/api/devices":   // 로그인한 기기 목록 (설정 › 연결)
                    if (!r.Authed) { Send(ctx, 401, new JsonObject { ["error"] = "pin" }); return; }
                    Send(ctx, 200, new JsonObject { ["devices"] = Store.I.Devices(r.Token) });
                    return;
                case "/api/update":   // 자동 업데이트 상태: 지금 버전·저장소·새 버전
                    if (!r.Authed) { Send(ctx, 401, new JsonObject { ["error"] = "pin" }); return; }
                    Send(ctx, 200, Updater.Info());
                    return;
                case "/api/audio-devices":
                    if (!r.Authed) { Send(ctx, 401, new JsonObject { ["error"] = "pin" }); return; }
                    Send(ctx, 200, new JsonObject { ["output"] = DeviceNames(false), ["input"] = DeviceNames(true) });
                    return;
                case "/api/fonts":   // PC에 설치된 글꼴 (버튼 글자 일괄 변경용). value = 영어 이름, name = 한국어 이름
                    if (!r.Authed) { Send(ctx, 401, new JsonObject { ["error"] = "pin" }); return; }
                    Send(ctx, 200, new JsonObject { ["fonts"] = FontList() });
                    return;
                case "/api/apps":   // 버튼 만들기: 시작 메뉴 프로그램 목록
                    if (!r.Authed) { Send(ctx, 401, new JsonObject { ["error"] = "pin" }); return; }
                    Send(ctx, 200, new JsonObject { ["apps"] = new JsonArray(Apps.List().Select(a => (JsonNode)new JsonObject { ["name"] = a.name, ["path"] = a.path }).ToArray()) });
                    return;
                case "/api/app-icon":   // ?p=경로&s=크기 → PNG
                    {
                        if (!r.Authed) { Send(ctx, 401, new JsonObject { ["error"] = "pin" }); return; }
                        var ip = ctx.Request.QueryString["p"] ?? "";
                        int.TryParse(ctx.Request.QueryString["s"], out var isz);
                        var png = Apps.Allowed(ip) ? Apps.Icon(ip, isz <= 0 ? 48 : isz) : null;
                        if (png == null) { Send(ctx, 404, new JsonObject { ["error"] = "no icon" }); return; }
                        var resp = ctx.Response;
                        resp.StatusCode = 200;
                        resp.ContentType = "image/png";
                        resp.Headers["Cache-Control"] = "private, max-age=3600";
                        resp.Headers["X-Content-Type-Options"] = "nosniff";
                        resp.ContentLength64 = png.Length;
                        resp.OutputStream.Write(png, 0, png.Length);
                        resp.Close();
                        return;
                    }
                case "/api/monitors":
                    if (!r.Authed) { Send(ctx, 401, new JsonObject { ["error"] = "pin" }); return; }
                    JsonArray mons;
                    try { mons = new JsonArray(Display.List().Select(m => (JsonNode)new JsonObject { ["key"] = m.Key, ["name"] = m.Name }).ToArray()); }
                    catch { mons = new JsonArray(); }
                    Send(ctx, 200, new JsonObject { ["monitors"] = mons });
                    return;
                case "/api/events":
                    if (!r.Authed) { Send(ctx, 401, new JsonObject { ["error"] = "pin" }); return; }
                    Long(() => Events(r));
                    return;
                case "/api/rgb":   // 조명: 쓸 수 있는지, 프로필 목록, 최근 색
                    if (!r.Authed) { Send(ctx, 401, new JsonObject { ["error"] = "pin" }); return; }
                    var avail = Rgb.Available;
                    var d = Rgb.Data();
                    Send(ctx, 200, new JsonObject
                    {
                        ["available"] = avail,
                        ["profiles"] = new JsonArray((avail ? Rgb.Profiles(r.Ctx.Request.QueryString["refresh"] == "1") : new List<string>()).Select(x => (JsonNode)x).ToArray()),
                        ["recent"] = d["recent"]?.DeepClone() ?? new JsonArray(),
                        ["last"] = d.Str("last"),
                        ["others"] = new JsonArray(Rgb.Others().Select(o => (JsonNode)new JsonObject { ["name"] = o.name, ["path"] = o.path }).ToArray()),
                    });
                    return;
            }
            if (r.Path.StartsWith("/icons/"))
            {
                var name = r.Path.Substring(7);
                if (!Regex.IsMatch(name, @"^(mv-)?[0-9a-f]{32}\.(png|jpg|gif|webp|svg)$")) { Send(ctx, 404, new JsonObject { ["error"] = "not found" }); return; }
                SendFile(ctx, Path.Combine(Paths.Icons, name), true);
                return;
            }
            var rel = r.Path == "/" ? "index.html" : Uri.UnescapeDataString(r.Path.TrimStart('/'));
            var full = Path.GetFullPath(Path.Combine(Paths.Web, rel));
            if (!full.StartsWith(Paths.Web + Path.DirectorySeparatorChar) || !File.Exists(full)) { Send(ctx, 404, new JsonObject { ["error"] = "not found" }); return; }
            SendFile(ctx, full, false);
        }

        static JsonArray DeviceNames(bool capture)
        {
            // 이름이 완전히 같은 장치가 둘이면 두 번째부터는 고유 번호로 (이름으로는 못 고름)
            try { var seen = new HashSet<string>(); return new JsonArray(Audio.List(capture).Select(d => (JsonNode)(seen.Add(d.Name) ? d.Name : d.Id)).ToArray()); }
            catch { return new JsonArray(); }
        }

        void Post(Req r, JsonObject body)
        {
            var ctx = r.Ctx;
            if (r.Path == "/api/login") { Login(r, body); return; }
            if (!r.Authed) { Send(ctx, 401, new JsonObject { ["error"] = "pin" }); return; }
            switch (r.Path)
            {
                case "/api/profile":   // 이 기기에서 쓸 프로필 바꾸기 {device, profile}
                    var pcfg = Store.I.Get();
                    var pp = Model.Profile(pcfg, body.Str("profile"));
                    if (pp == null || pp.Str("device") != body.Str("device")) { Send(ctx, 400, new JsonObject { ["error"] = "프로필 없음" }); return; }
                    Profiles.Set(body.Str("device"), pp.Str("id"));
                    Send(ctx, 200, new JsonObject { ["ok"] = true });
                    return;
                case "/api/press":   // {key, how: press|double|hold, folder(자동 폴더 키), device}
                    var res = Runner.Press(body.Str("key"), body.Str("how", "press"), body.Str("folder"), body.Str("device"), r.Local ? "PC" : r.Ip, body.Int("secs", 0));
                    Send(ctx, 200, new JsonObject { ["ok"] = res.ok, ["message"] = res.message });
                    return;
                case "/api/push/sub":   // 폰 알림 받기 {endpoint, keys:{p256dh, auth}}
                    try { Push.Subscribe(body, r.Ip); Store.I.SetTokenPush(r.Token, true); Send(ctx, 200, new JsonObject { ["ok"] = true }); }
                    catch (Exception e) { Send(ctx, 400, new JsonObject { ["error"] = e.Message }); }
                    return;
                case "/api/push/unsub":
                    Push.Unsubscribe(body.Str("endpoint"));
                    Store.I.SetTokenPush(r.Token, false);
                    Send(ctx, 200, new JsonObject { ["ok"] = true });
                    return;
                case "/api/push/test":   // 설정 '알림' 시험 보내기
                    Push.Send("MyDeck", "알림 연결됨", "test");
                    Send(ctx, 200, new JsonObject { ["ok"] = true, ["count"] = Push.Count });
                    return;
                case "/api/undo":   // Ctrl+Z / Ctrl+Y: 설정 한 단계 되돌리기·다시하기 {redo}
                    {
                        var (uok, uver) = Store.I.Step(!body.Bool("redo"));
                        var (un, rn) = Store.I.History;
                        Send(ctx, 200, new JsonObject { ["ok"] = uok, ["version"] = uver, ["undo"] = un, ["redo"] = rn });
                        return;
                    }
                case "/api/config":
                    var cfg = body["config"] as JsonObject;
                    if (cfg == null) { Send(ctx, 400, new JsonObject { ["error"] = "config 없음" }); return; }
                    cfg = (JsonObject)cfg.DeepClone();
                    (cfg["settings"] as JsonObject)?.Remove("pin");   // PIN은 newPin으로만
                    var newPin = body.Str("newPin");
                    if (newPin != "" && !Regex.IsMatch(newPin, @"^\d{6}$")) { Send(ctx, 400, new JsonObject { ["error"] = "PIN: 숫자 6자리" }); return; }
                    var (ok, ver, err) = Store.I.Save(cfg, body.Int("baseVersion", -1), newPin == "" ? null : newPin);
                    if (ok) Send(ctx, 200, new JsonObject { ["ok"] = true, ["version"] = ver });
                    else if (err == "conflict") Send(ctx, 409, new JsonObject { ["error"] = "다른 기기에서 먼저 변경됨", ["version"] = ver });
                    else Send(ctx, 400, new JsonObject { ["error"] = err });
                    return;
                case "/api/icon":
                    var m = Regex.Match(body.Str("data"), @"^data:image/(png|jpeg|jpg|gif|webp|svg\+xml);base64,(.+)$", RegexOptions.Singleline);
                    if (!m.Success) { Send(ctx, 400, new JsonObject { ["error"] = "이미지 파일만 가능" }); return; }
                    var ext = m.Groups[1].Value switch { "svg+xml" => "svg", "jpeg" => "jpg", var x => x };
                    var bytes = Convert.FromBase64String(m.Groups[2].Value);
                    try { Send(ctx, 200, new JsonObject { ["url"] = Icons.Save(bytes, ext, Math.Clamp(body.Int("max", Icons.MaxSide), Icons.MaxSide, 2560)) }); }   // 큰 그림은 자동으로 줄여서 저장
                    catch (Exception ie) { Send(ctx, 400, new JsonObject { ["error"] = ie.Message }); }
                    return;
                case "/api/icon-fetch":   // 웹페이지의 그림을 끌어다 놓았을 때: 주소에서 받아서 아이콘으로 저장
                    {
                        if (!Uri.TryCreate(body.Str("url"), UriKind.Absolute, out var u) || (u.Scheme != "http" && u.Scheme != "https"))
                        { Send(ctx, 400, new JsonObject { ["error"] = "이미지 주소 아님" }); return; }
                        try
                        {
                            using var resp = _web.GetAsync(u, System.Net.Http.HttpCompletionOption.ResponseHeadersRead).GetAwaiter().GetResult();
                            var ct = resp.Content.Headers.ContentType?.MediaType ?? "";
                            var ext2 = ct switch { "image/png" => "png", "image/jpeg" => "jpg", "image/gif" => "gif", "image/webp" => "webp", "image/svg+xml" => "svg", "image/x-icon" or "image/vnd.microsoft.icon" => "ico", _ => "" };
                            if (!resp.IsSuccessStatusCode || ext2 == "") { Send(ctx, 400, new JsonObject { ["error"] = "이미지 받기 실패 (파일로 저장 후 끌어다 놓기)" }); return; }
                            using var st = resp.Content.ReadAsStream();
                            using var ms = new MemoryStream();
                            var buf = new byte[81920]; int n2;
                            while ((n2 = st.Read(buf, 0, buf.Length)) > 0) { ms.Write(buf, 0, n2); if (ms.Length > 60 * 1024 * 1024) { Send(ctx, 400, new JsonObject { ["error"] = "60MB 초과 이미지 불가" }); return; } }
                            string url2;
                            try { url2 = Icons.Save(ms.ToArray(), ext2); }
                            catch (Exception ie) { Send(ctx, 400, new JsonObject { ["error"] = ie.Message }); return; }
                            Send(ctx, 200, new JsonObject { ["url"] = url2 });
                        }
                        catch { Send(ctx, 400, new JsonObject { ["error"] = "이미지 받기 실패 (파일로 저장 후 끌어다 놓기)" }); }
                        return;
                    }
                case "/api/volume":   // 슬라이더: {target: output|mic|brightness|contrast|site|mvTile, value | delta | toggleMute, monitor, site, slot}
                    try
                    {
                        var tgt = body.Str("target");
                        if (tgt == "site")
                        {
                            var site = body.Str("site", "all");
                            var msg = body.Bool("toggleMute") ? Site.Command(site, "mute", 0)
                                    : body["value"] != null ? Site.Command(site, "set", 0, body.Int("value"))
                                    : Site.Command(site, body.Int("delta") >= 0 ? "up" : "down", Math.Abs(body.Int("delta")));
                            Send(ctx, 200, new JsonObject { ["ok"] = true, ["message"] = msg, ["vol"] = Site.Vol(site) });
                            return;
                        }
                        if (tgt == "mvTile")
                        {
                            var slot = body.Int("slot", 0);
                            var cmd = body.Bool("toggleMute") ? new JsonObject { ["cmd"] = "mute", ["slot"] = slot }
                                    : body["value"] != null ? new JsonObject { ["cmd"] = "vol", ["slot"] = slot, ["value"] = body.Int("value") }
                                    : new JsonObject { ["cmd"] = "vol", ["slot"] = slot, ["mode"] = body.Int("delta") >= 0 ? "up" : "down", ["amount"] = Math.Abs(body.Int("delta")) };
                            var msg = Mv.Send(cmd);
                            Send(ctx, 200, new JsonObject { ["ok"] = true, ["message"] = msg, ["vol"] = Mv.VolOf(slot) });
                            return;
                        }
                        if (tgt == "brightness" || tgt == "contrast")
                        {
                            var code = Display.Code(tgt); var mon = body.Str("monitor", "all");
                            int v = body.Bool("toggleMute") ? Display.Toggle(mon, code)
                                  : body["value"] != null ? Display.Set(mon, code, body.Int("value"))
                                  : Display.Set(mon, code, Math.Max(0, Display.Get(mon, code)) + body.Int("delta"));
                            State.Poke();
                            Send(ctx, 200, new JsonObject { ["ok"] = true, ["vol"] = v });
                            return;
                        }
                        var micT = tgt == "mic";
                        if (body.Bool("toggleMute")) Audio.SetMute(micT, !Audio.GetMute(micT));
                        else if (body["value"] != null) Audio.SetVolume(body.Int("value"), micT);
                        else if (body["delta"] != null) Audio.SetVolume(Audio.GetVolume(micT) + body.Int("delta"), micT);
                        State.Poke();
                        Send(ctx, 200, new JsonObject { ["ok"] = true, ["vol"] = Audio.GetVolume(micT), ["muted"] = Audio.GetMute(micT) });
                    }
                    catch (Exception ex) { Send(ctx, 200, new JsonObject { ["ok"] = false, ["message"] = ex.Message }); }
                    return;
                case "/api/rgb":   // 색 고르기 창의 '적용' {color}
                    try { Send(ctx, 200, new JsonObject { ["ok"] = true, ["message"] = Rgb.SetColor(body.Str("color")) }); }
                    catch (Exception ex) { Send(ctx, 200, new JsonObject { ["ok"] = false, ["message"] = ex.Message }); }
                    finally { State.Poke(); }
                    return;
                case "/api/update":   // {action: check | install} (PC, 또는 PIN으로 로그인한 기기: 밖에서 쓰기 포함)
                    if (!r.Authed) { Send(ctx, 401, new JsonObject { ["error"] = "pin" }); return; }
                    if (body.Str("action") == "install") { Log.Write($"업데이트 설치 요청 ({(r.Local ? "PC" : r.Funnel ? "밖에서" : "집 와이파이")} {r.Ip})"); _ = Updater.Install(); Send(ctx, 200, Updater.Info()); return; }
                    Updater.Check().GetAwaiter().GetResult();
                    Send(ctx, 200, Updater.Info());
                    return;
                case "/api/devices":   // 기기 하나 로그아웃 {id}
                    Send(ctx, 200, new JsonObject { ["ok"] = Store.I.RemoveToken(body.Str("id")) });
                    return;
                case "/api/clientlog":   // 폰·태블릿 화면에서 생긴 문제 기록
                    Log.Write("화면: " + new string(body.Str("msg").Take(300).Where(c => !char.IsControl(c)).ToArray()));
                    Send(ctx, 200, new JsonObject { ["ok"] = true });
                    return;
                case "/api/logout-all":
                    Store.I.ClearTokens();
                    Send(ctx, 200, new JsonObject { ["ok"] = true });
                    return;
                case "/api/site-icon":   // 사이트 주소 버튼: 그 사이트 아이콘을 받아 버튼 그림으로 {url} → {url}
                    Send(ctx, 200, new JsonObject { ["url"] = SiteIcon.Get(body.Str("url")).GetAwaiter().GetResult() });
                    return;
                case "/api/app-key":   // 버튼 만들기: 프로그램 아이콘을 버튼 이미지로 저장 {path} → {url, name}
                    {
                        var ap = body.Str("path");
                        if (!Apps.Allowed(ap)) { Send(ctx, 400, new JsonObject { ["error"] = "파일 없음" }); return; }
                        var png = Apps.Icon(ap, 256);
                        Send(ctx, 200, new JsonObject { ["url"] = png != null ? Icons.Save(png, "png") : "", ["name"] = System.IO.Path.GetFileNameWithoutExtension(ap) });
                        return;
                    }
                case "/api/pick-file":
                    if (!r.Local || PickFile == null) { Send(ctx, 403, new JsonObject { ["error"] = "PC에서만 가능" }); return; }
                    Send(ctx, 200, new JsonObject { ["path"] = PickFile() ?? "" });
                    return;
                case "/api/phone-setup":   // 설정 '연결': 폰 연결 설정 (PC에서만)
                    if (!r.Local || PhoneSetup == null) { Send(ctx, 403, new JsonObject { ["error"] = "PC에서만 가능" }); return; }
                    PhoneSetup();
                    Send(ctx, 200, new JsonObject { ["ok"] = true });
                    return;
                case "/api/funnel":   // 설정 '연결': 밖에서 쓰기 켜기·끄기·Tailscale 로그아웃 (PC에서만)
                    if (!r.Local) { Send(ctx, 403, new JsonObject { ["error"] = "PC에서만 가능" }); return; }
                    if (body.Str("action") == "signout") MyDeck.Funnel.SignOut();
                    else if (body.Str("action") == "open") MyDeck.Funnel.OpenLink();   // 로그인·허용 링크를 PC 브라우저로
                    else MyDeck.Funnel.On = body.Bool("on");
                    Send(ctx, 200, MyDeck.Funnel.Info());
                    return;
                case "/api/inputhelper":   // 관리자 창 입력 켜기: 입력 도우미 등록 (PC 화면에 UAC 창, PC에서만)
                    if (!r.Local) { Send(ctx, 403, new JsonObject { ["error"] = "PC에서만 가능" }); return; }
                    Log.Write("입력 도우미 켜기 요청");
                    Send(ctx, 200, new JsonObject { ["ok"] = InputHelper.StartSetup() });
                    return;
                case "/api/cputemp":   // CPU 온도 켜기: 관리자 권한으로 PawnIO 설치·도우미 등록 (PC 화면에 UAC 창)
                    if (!r.Local) { Send(ctx, 403, new JsonObject { ["error"] = "PC에서만 가능" }); return; }
                    Log.Write("CPU 온도 켜기 요청");
                    Send(ctx, 200, new JsonObject { ["ok"] = CpuTempHelper.StartSetup() });
                    return;
                case "/api/autostart":
                    if (!r.Local || SetAutostart == null) { Send(ctx, 403, new JsonObject { ["error"] = "PC에서만 가능" }); return; }
                    SetAutostart(body.Bool("enabled"));
                    Send(ctx, 200, new JsonObject { ["ok"] = true, ["autostart"] = GetAutostart() });
                    return;
            }
            Send(ctx, 404, new JsonObject { ["error"] = "not found" });
        }

        // 공개 주소로 오는 PIN 시도는 모두 합쳐서 셈 (주소를 바꿔 가며 맞히는 것 막기)
        int _funnelFails; DateTime _funnelUntil;
        void Login(Req r, JsonObject body)
        {
            if (r.Funnel)
            {
                if (_funnelUntil > DateTime.Now) { Send(r.Ctx, 429, new JsonObject { ["error"] = $"시도 횟수 초과 · {(int)(_funnelUntil - DateTime.Now).TotalSeconds + 1}초 후 다시 시도" }); return; }
                if (!MyDeck.Funnel.PinOk) { Send(r.Ctx, 403, new JsonObject { ["error"] = "PIN 오류" }); return; }
            }
            var (count, until) = _fails.GetValueOrDefault(r.Ip);
            if (until > DateTime.Now) { Send(r.Ctx, 429, new JsonObject { ["error"] = $"시도 횟수 초과 · {(int)(until - DateTime.Now).TotalSeconds + 1}초 후 다시 시도" }); return; }
            var pin = body.Str("pin");
            var real = Store.I.Pin;
            if (real != "" && CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(pin), Encoding.UTF8.GetBytes(real)))
            {
                _fails.TryRemove(r.Ip, out _);
                var t = Store.I.AddToken(r.Ip, r.Ctx.Request.UserAgent);
                Log.Write("로그인 " + r.Ip);
                r.Ctx.Response.AddHeader("Set-Cookie", $"deck_token={t}; Max-Age=31536000; Path=/; HttpOnly; SameSite=Strict");
                Send(r.Ctx, 200, new JsonObject { ["ok"] = true });
                return;
            }
            count++;
            _fails[r.Ip] = count >= 5 ? (0, DateTime.Now.AddSeconds(60)) : (count, DateTime.MinValue);
            if (r.Funnel && ++_funnelFails >= 5) { _funnelFails = 0; _funnelUntil = DateTime.Now.AddMinutes(5); Log.Write("밖에서 PIN 5번 틀림 → 5분 잠금"); }
            Log.Write($"PIN 틀림 {r.Ip} ({count})");
            Send(r.Ctx, 403, new JsonObject { ["error"] = "PIN 오류" });
        }

        /// 오래 붙어 있는 실시간 알림 연결은 따로 된 스레드에서 (공용 일꾼을 붙잡고 있으면 다른 요청이 밀림)
        static void Long(Action a) => new Thread(() => { try { a(); } catch { } }) { IsBackground = true, Name = "sse" }.Start();

        // ---------------- 실시간 알림 (SSE) ----------------
        void Events(Req r)
        {
            var resp = r.Ctx.Response;
            resp.ContentType = "text/event-stream; charset=utf-8";
            resp.Headers["Cache-Control"] = "no-cache";
            resp.SendChunked = true;
            var q = new BlockingCollection<string>();
            var id = Guid.NewGuid();
            _subs[id] = q;
            var token = r.Token;
            try
            {
                var o = resp.OutputStream;
                void W(string s) { var b = Encoding.UTF8.GetBytes(s); o.Write(b, 0, b.Length); o.Flush(); }
                W($"event: hello\ndata: {Store.I.Version}\n\n");
                W($"event: state\ndata: {State.Current.ToJsonString()}\n\n");
                while (!q.IsCompleted)
                {
                    if (q.TryTake(out var msg, 20000))
                    {
                        if (msg.StartsWith("event: logout") && !r.Local && !r.Tailnet && !Store.I.TokenValid(token)) { W(msg); break; }
                        if (!msg.StartsWith("event: logout")) W(msg);
                    }
                    else W(": ping\n\n");
                }
            }
            catch { }
            finally
            {
                _subs.TryRemove(id, out _);
                try { resp.Close(); } catch { }
            }
        }

        // ---------------- 멀티뷰 확장 연결 (이 PC 안, 크롬 확장에서만) ----------------
        // 확장에 추가 권한을 주지 않고 쓰도록, 크롬 확장 출처에만 CORS 허용. 웹사이트는 읽거나 보낼 수 없음.

        void MvRequest(Req r)
        {
            var ctx = r.Ctx; var req = ctx.Request; var resp = ctx.Response;
            var origin = req.Headers["Origin"] ?? "";
            if (!r.Local || !Regex.IsMatch(origin, @"^chrome-extension://[a-p]{32}$")) { Send(ctx, 403, new JsonObject { ["error"] = "forbidden" }); return; }
            resp.Headers["Access-Control-Allow-Origin"] = origin;
            resp.Headers["Vary"] = "Origin";
            if (r.Method == "OPTIONS")
            {
                resp.Headers["Access-Control-Allow-Methods"] = "GET, POST";
                resp.Headers["Access-Control-Allow-Headers"] = "Content-Type, X-Deck";
                resp.Headers["Access-Control-Allow-Private-Network"] = "true";
                resp.Headers["Access-Control-Max-Age"] = "600";
                resp.StatusCode = 204;
                resp.Close();
                return;
            }
            if (r.Method == "GET" && r.Path == "/api/mv/events") { Long(() => MvEvents(r)); return; }
            if (r.Method == "POST" && (r.Path == "/api/mv/state" || r.Path == "/api/mv/bye"))
            {
                if (req.Headers["X-Deck"] != "1") { Send(ctx, 403, new JsonObject { ["error"] = "forbidden" }); return; }
                try
                {
                    if (req.ContentLength64 > 64 * 1024) throw new Exception("크기 초과");
                    using var sr = new StreamReader(req.InputStream, Encoding.UTF8);
                    var body = JsonNode.Parse(sr.ReadToEnd()) as JsonObject ?? throw new Exception("형식");
                    if (r.Path == "/api/mv/bye") Mv.Drop(body.Str("id"));
                    else Mv.SetState(body);
                    Send(ctx, 200, new JsonObject { ["ok"] = true });
                }
                catch (Exception e) { Send(ctx, 400, new JsonObject { ["error"] = e.Message }); }
                return;
            }
            Send(ctx, 404, new JsonObject { ["error"] = "not found" });
        }

        void MvEvents(Req r)
        {
            var resp = r.Ctx.Response;
            resp.ContentType = "text/event-stream; charset=utf-8";
            resp.Headers["Cache-Control"] = "no-cache";
            resp.SendChunked = true;
            var q = new BlockingCollection<string>();
            var id = Mv.Subscribe(q);
            try
            {
                var o = resp.OutputStream;
                void W(string s) { var b = Encoding.UTF8.GetBytes(s); o.Write(b, 0, b.Length); o.Flush(); }
                W($"event: hello\ndata: {id}\n\n");   // 연결 번호: 멀티뷰가 끊을 때 /api/mv/bye 로 알려 줌
                while (!q.IsCompleted)
                {
                    if (q.TryTake(out var msg, 5000)) W(msg);
                    else if (!q.IsCompleted) W(": ping\n\n");   // 탭이 그냥 닫혀도 5초 안에 알아챔
                }
            }
            catch { }
            finally
            {
                Mv.Unsubscribe(id);
                try { resp.Close(); } catch { }
            }
        }

        void Broadcast(string ev, string data)
        {
            var msg = $"event: {ev}\ndata: {data}\n\n";
            foreach (var (id, q) in _subs)
            {
                // 받아 가지 않는 연결 (폰이 잠들어 연결만 붙어 있는 경우 등): 쌓이기만 하니 끊음 → 다시 연결하면 새로 받음
                if (q.Count > 300) { _subs.TryRemove(id, out _); try { q.CompleteAdding(); } catch { } continue; }
                try { q.Add(msg); } catch (InvalidOperationException) { }
            }
        }

        /// 풀었을 때 너무 커지는 압축 요청 막기 (max 바이트까지만 읽음)
        sealed class Limited : Stream
        {
            readonly Stream _s; long _left;
            public Limited(Stream s, long max) { _s = s; _left = max; }
            public override int Read(byte[] b, int o, int c)
            {
                int n = _s.Read(b, o, (int)Math.Min(c, _left + 1));
                _left -= n;
                if (_left < 0) throw new Exception("크기 초과");
                return n;
            }
            public override bool CanRead => true; public override bool CanSeek => false; public override bool CanWrite => false;
            public override long Length => throw new NotSupportedException(); public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
            public override void Flush() { } public override long Seek(long o, SeekOrigin s) => throw new NotSupportedException();
            public override void SetLength(long v) => throw new NotSupportedException(); public override void Write(byte[] b, int o, int c) => throw new NotSupportedException();
            protected override void Dispose(bool d) { if (d) _s.Dispose(); base.Dispose(d); }
        }

        static bool AcceptsGzip(HttpListenerContext ctx) => (ctx.Request.Headers["Accept-Encoding"] ?? "").Contains("gzip", StringComparison.OrdinalIgnoreCase);
        static byte[] Gzip(byte[] b, System.IO.Compression.CompressionLevel level = System.IO.Compression.CompressionLevel.Fastest)
        {
            using var ms = new MemoryStream();
            using (var gz = new System.IO.Compression.GZipStream(ms, level, true)) gz.Write(b, 0, b.Length);
            return ms.ToArray();
        }

        // ---------------- 응답 ----------------
        static void Send(HttpListenerContext ctx, int code, JsonNode body)
        {
            var bytes = Encoding.UTF8.GetBytes(body.ToJsonString(J.Compact));
            var resp = ctx.Response;
            resp.StatusCode = code;
            resp.ContentType = "application/json; charset=utf-8";
            resp.Headers["Cache-Control"] = "no-cache";
            resp.Headers["X-Content-Type-Options"] = "nosniff";
            // 큰 응답(설정 전체 등)은 줄여서: 폰 브라우저가 알아서 풂
            if (bytes.Length > 4096 && AcceptsGzip(ctx)) { bytes = Gzip(bytes); resp.Headers["Content-Encoding"] = "gzip"; resp.Headers["Vary"] = "Accept-Encoding"; }
            resp.ContentLength64 = bytes.Length;
            resp.OutputStream.Write(bytes, 0, bytes.Length);
            resp.Close();
        }

        static readonly Dictionary<string, string> Mime = new()
        {
            [".html"] = "text/html; charset=utf-8", [".js"] = "text/javascript; charset=utf-8", [".css"] = "text/css; charset=utf-8", [".md"] = "text/plain; charset=utf-8",
            [".json"] = "application/json; charset=utf-8", [".webmanifest"] = "application/manifest+json", [".png"] = "image/png",
            [".jpg"] = "image/jpeg", [".gif"] = "image/gif", [".webp"] = "image/webp", [".svg"] = "image/svg+xml", [".ico"] = "image/x-icon",
        };

        // 줄인 화면 파일 (app.js 380KB → 90KB 안팎). 파일이 바뀌면(크기 · 시각) 새로
        static readonly ConcurrentDictionary<string, (string tag, byte[] gz)> _gz = new();
        static readonly HashSet<string> Texty = new() { ".html", ".js", ".css", ".md", ".json", ".webmanifest", ".svg" };

        static void SendFile(HttpListenerContext ctx, string path, bool cache)
        {
            var fi = new FileInfo(path);
            if (!fi.Exists) { Send(ctx, 404, new JsonObject { ["error"] = "not found" }); return; }
            var ext = System.IO.Path.GetExtension(path).ToLowerInvariant();
            var resp = ctx.Response;
            // 바뀌지 않았으면 내용 없이 304 (폰이 열 때마다 화면 파일 전체를 다시 받지 않게)
            var tag = $"\"{fi.Length:x}-{fi.LastWriteTimeUtc.Ticks:x}\"";
            resp.Headers["ETag"] = tag;
            resp.Headers["Cache-Control"] = cache ? "public, max-age=31536000, immutable" : "no-cache";
            resp.Headers["X-Content-Type-Options"] = "nosniff";
            if (ctx.Request.Headers["If-None-Match"] == tag) { resp.StatusCode = 304; resp.Close(); return; }
            var bytes = File.ReadAllBytes(path);
            resp.StatusCode = 200;
            resp.ContentType = Mime.GetValueOrDefault(ext, "application/octet-stream");
            if (ext == ".svg") resp.Headers["Content-Security-Policy"] = "script-src 'none'";
            if (Texty.Contains(ext) && bytes.Length > 1024 && AcceptsGzip(ctx))
            {
                if (!_gz.TryGetValue(path, out var z) || z.tag != tag) { z = (tag, Gzip(bytes, System.IO.Compression.CompressionLevel.SmallestSize)); _gz[path] = z; }
                bytes = z.gz;
                resp.Headers["Content-Encoding"] = "gzip"; resp.Headers["Vary"] = "Accept-Encoding";
            }
            resp.ContentLength64 = bytes.Length;
            resp.OutputStream.Write(bytes, 0, bytes.Length);
            resp.Close();
        }

        static JsonArray _fonts;
        static JsonArray FontList()
        {
            if (_fonts != null) return (JsonArray)_fonts.DeepClone();
            var ko = System.Windows.Markup.XmlLanguage.GetLanguage("ko-kr");
            var en = System.Windows.Markup.XmlLanguage.GetLanguage("en-us");
            var list = new List<(string v, string n)>();
            try
            {
                foreach (var f in System.Windows.Media.Fonts.SystemFontFamilies)
                {
                    string v = f.FamilyNames.TryGetValue(en, out var e) ? e : f.Source;
                    string n = f.FamilyNames.TryGetValue(ko, out var k) ? k : v;
                    if (string.IsNullOrWhiteSpace(v) || v.StartsWith("@")) continue;
                    list.Add((v, n));
                }
            }
            catch { }
            // 한글 이름이 있는 글꼴(한글 지원)을 먼저, 그 안에서는 이름순
            var arr = new JsonArray(list.DistinctBy(x => x.v)
                .OrderBy(x => x.n == x.v ? 1 : 0).ThenBy(x => x.n, StringComparer.CurrentCulture)
                .Select(x => (JsonNode)new JsonObject { ["value"] = x.v, ["name"] = x.n }).ToArray());
            _fonts = arr;
            return (JsonArray)arr.DeepClone();
        }
    }
}
