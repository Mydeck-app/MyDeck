using System;
using System.Diagnostics;
using System.IO;
using System.Text.Json.Nodes;
using System.Threading.Tasks;

namespace MyDeck
{
    /// 밖에서 쓰기: 도우미(mydeck-funnel.exe)가 Tailscale Funnel 공개 주소를 만들어 이 PC 서버로 이어 줌.
    /// 폰에는 VPN이 필요 없음. 켜고 끄기는 이 PC에서만 (data\funnel.json)
    static class Funnel
    {
        public static string Exe => Path.Combine(Paths.AppDir, "mydeck-funnel.exe");
        static string Dir => Path.Combine(Paths.Data, "tailscale");
        static string OnFile => Path.Combine(Paths.Data, "funnel.json");
        /// 공개 주소로 들어오는 곳은 PIN이 이만큼 길어야 함 (4자리는 인터넷에서 맞히기 쉬움)
        public const int MinPin = 6;

        public static bool Available => File.Exists(Exe);
        public static bool PinOk => Store.I.Pin.Length >= MinPin;
        public static bool On
        {
            get { try { return !File.Exists(OnFile) || JsonNode.Parse(File.ReadAllText(OnFile))?["on"]?.GetValue<bool>() != false; } catch { return true; } }   // 기본으로 켬
            set { try { File.WriteAllText(OnFile, new JsonObject { ["on"] = value }.ToJsonString()); } catch (Exception e) { Log.Write("밖에서 쓰기 저장 실패: " + e.Message); } Apply(); }
        }

        static readonly object _lock = new();
        static Process _p;
        static bool _stopping;
        public static string State { get; private set; } = "off";
        public static string Url { get; private set; } = "";
        public static string Msg { get; private set; } = "";
        public static event Action Changed;

        static void Set(string state, string url = "", string msg = "")
        {
            if (state == State && url == Url && msg == Msg) return;
            State = state; Url = url ?? ""; Msg = msg ?? "";
            Changed?.Invoke();
        }

        public static JsonObject Info() => new()
        {
            ["available"] = Available, ["on"] = On, ["pinOk"] = PinOk, ["minPin"] = MinPin,
            ["state"] = State, ["url"] = Url, ["msg"] = Msg,
        };

        /// 켜져 있으면 도우미를 띄우고, 꺼져 있거나 PIN이 짧으면 내림
        public static void Apply()
        {
            if (On && Available && PinOk) Start();
            else { Stop(); Set(On && !PinOk ? "pin" : "off"); }
        }

        static void Start()
        {
            lock (_lock)
            {
                if (_p != null && !_p.HasExited) return;
                _stopping = false;
                try
                {
                    Directory.CreateDirectory(Dir);
                    var psi = new ProcessStartInfo(Exe)
                    {
                        UseShellExecute = false, CreateNoWindow = true,
                        RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true,
                        StandardOutputEncoding = System.Text.Encoding.UTF8,
                    };
                    psi.ArgumentList.Add("-dir"); psi.ArgumentList.Add(Dir);
                    psi.ArgumentList.Add("-port"); psi.ArgumentList.Add(Server.I.Port.ToString());
                    psi.ArgumentList.Add("-name"); psi.ArgumentList.Add("mydeck");
                    var p = new Process { StartInfo = psi, EnableRaisingEvents = true };
                    p.OutputDataReceived += (s, e) => { if (e.Data != null) OnLine(e.Data); };
                    p.ErrorDataReceived += (s, e) => { };
                    p.Exited += (s, e) => OnExit(p);
                    p.Start();
                    p.BeginOutputReadLine(); p.BeginErrorReadLine();
                    _p = p;
                    Set("starting");
                    Log.Write("밖에서 쓰기 시작");
                }
                catch (Exception e) { Set("error", "", e.Message); Log.Write("밖에서 쓰기 시작 실패: " + e.Message); }
            }
        }

        public static void Stop()
        {
            lock (_lock)
            {
                _stopping = true;
                var p = _p; _p = null;
                if (p == null) return;
                try { if (!p.HasExited) p.Kill(); } catch { }
                p.Dispose();
                Log.Write("밖에서 쓰기 끔");
            }
        }

        /// Tailscale 연결을 끊고 로그인 정보를 지움 (다른 계정으로 다시 로그인할 때)
        public static void SignOut()
        {
            Stop();
            try { if (Directory.Exists(Dir)) Directory.Delete(Dir, true); } catch (Exception e) { Log.Write("Tailscale 정보 지우기 실패: " + e.Message); }
            Apply();
        }

        /// 로그인·Funnel 허용 링크를 PC 기본 브라우저로 엶 (도우미가 준 Tailscale 링크만)
        public static void OpenLink()
        {
            var u = Url;
            if ((State != "login" && State != "enable") || !Uri.TryCreate(u, UriKind.Absolute, out var uri) || uri.Scheme != "https"
                || !(uri.Host == "tailscale.com" || uri.Host.EndsWith(".tailscale.com"))) return;
            try { Process.Start(new ProcessStartInfo(uri.AbsoluteUri) { UseShellExecute = true }); } catch (Exception e) { Log.Write("링크 열기 실패: " + e.Message); }
        }

        static void OnLine(string line)
        {
            try
            {
                var o = JsonNode.Parse(line) as JsonObject;
                if (o == null) return;
                var st = o.Str("state");
                Set(st, o.Str("url"), o.Str("msg"));
                if (st == "ready") Log.Write("밖에서 쓰기 주소 " + o.Str("url"));
                else if (st == "error") Log.Write("밖에서 쓰기 오류: " + o.Str("msg"));
            }
            catch { }
        }

        static void OnExit(Process p)
        {
            lock (_lock) { if (_p != p || _stopping) return; _p = null; }
            Set("error", "", "도우미 꺼짐");
            // 예기치 않게 꺼짐 → 잠시 뒤 다시
            Task.Delay(5000).ContinueWith(_ => { if (On && !_stopping) Apply(); });
        }
    }
}
