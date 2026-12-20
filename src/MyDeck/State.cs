using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text.Json.Nodes;
using System.Threading;

namespace MyDeck
{
    /// 키 상태를 주기적으로 계산해서 알림 (400ms)
    ///  on:   키id → 켜짐(두 번째 상태)
    ///  off:  키id → 대상이 연결 안 됨 (흐리게, 누를 수 없음)
    ///  run:  키id → 프로그램 실행 중 (초록 점)
    ///  active: 기기id → 지금 쓰는 프로필 id (스마트 프로필·프로필 전환 반영)
    static class State
    {
        public static event Action<JsonObject> Changed;
        public static JsonObject Current { get; private set; } = new JsonObject();

        static readonly ConcurrentDictionary<string, bool> Toggles = new();
        static readonly AutoResetEvent Wake = new(false);
        static string _last = "";
        static HashSet<string> _procs = new(StringComparer.OrdinalIgnoreCase);
        static DateTime _procsAt = DateTime.MinValue, _displayAt = DateTime.MinValue, _devAt = DateTime.MinValue;
        static List<Audio.Device> _outs = new(), _ins = new();

        public static int MonValue(string monitor, string what)
        {
            var mon = Current["mon"] as JsonObject;
            if (mon == null || mon.Count == 0) return -1;
            var node = (!string.IsNullOrEmpty(monitor) && monitor != "all" ? mon[monitor] : null) ?? mon.First().Value;
            return node.Int(what == "contrast" ? "c" : "b", -1);
        }

        public static void Start() => new Thread(Loop) { IsBackground = true, Name = "state" }.Start();
        public static void Poke() => Wake.Set();
        public static void Flip(string id) => Toggles.AddOrUpdate(id, true, (_, v) => !v);

        static void Loop()
        {
            while (true)
            {
                try { Compute(); } catch (Exception e) { Log.Write("state: " + e.Message); }
                Wake.WaitOne(400);
            }
        }

        public static bool IsOn(JsonNode key) => Current["on"]?[key.Str("id")]?.GetValue<bool>() ?? false;
        // 누름 피드백과 독립적인 상태 표시. 별도 상태 설정이 없는 기본 슬라이더도 지원한다.
        public static string StatusRing(JsonNode key)
        {
            var st = key["state"];
            var a = key["action"];
            bool muted = st.Str("source") switch
            {
                "outputMuted" or "micMuted" or "siteMuted" or "mvMuted" or "mvAllMuted" => IsOn(key),
                "" or "none" => a.Str("type") switch
                {
                    "slider" when a.Str("target") == "mic" => Current.Bool("micMuted"),
                    "slider" when a.Str("target") is "" or "output" => Current.Bool("outMuted"),
                    "mic" => Current.Bool("micMuted"),
                    "volume" when a.Str("mode") is "mute" or "muteOn" or "muteOff" => Current.Bool("outMuted"),
                    _ => false
                },
                _ => false
            };
            if (muted) return st.Str("color") is { Length: > 0 } color ? color : "#9b2c2c";
            if (st.Str("source") == "mvFocus" && key.Str("image") != "" && IsOn(key)) return "#3fae78";   // 크게 보는 방송: 그림이 바탕색을 가려서 테두리로
            if (Current["cur"]?[key.Str("id")] == null) return null;
            return key.Str("deviceRingColor") is { Length: > 0 } rim ? rim : "#4da3ff";
        }

        public static bool IsOff(JsonNode key) => Current["off"]?[key.Str("id")]?.GetValue<bool>() ?? false;

        // ---------- 앞에 있는 프로그램 (스마트 프로필) ----------
        [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
        static string _fgName = ""; static uint _fgPid;

        static string ForegroundApp()
        {
            try
            {
                GetWindowThreadProcessId(GetForegroundWindow(), out var pid);
                if (pid == _fgPid) return _fgName;
                _fgPid = pid;
                using var p = Process.GetProcessById((int)pid);
                _fgName = p.ProcessName;
                // 내 스트림덱 창(버튼판·편집)이 앞에 오면 바로 전 앱 기준 유지
                if (p.Id == Environment.ProcessId) return _lastOther;
                _lastOther = _fgName;
            }
            catch { }
            return _fgName;
        }
        static string _lastOther = "";

        static string Proc(string s)
        {
            s = (s ?? "").Trim().Trim('"');
            if (s.Contains('\\') || s.Contains('/')) s = Path.GetFileName(s);
            if (s.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) s = s[..^4];
            return s;
        }

        static readonly Dictionary<string, DateTime> _offSince = new();
        static bool Has(List<Audio.Device> list, string name) =>
            !string.IsNullOrWhiteSpace(name) && list.Any(d => d.Id == name || d.Name.IndexOf(name, StringComparison.OrdinalIgnoreCase) >= 0);

        static void Compute()
        {
            int vol = -1, micVol = -1; bool outMuted = false, micMuted = false; string output = "", input = "", outputId = "", inputId = "", outKind = "스피커";
            try { (vol, outMuted) = Audio.GetVolMute(false); } catch { }
            try { (micVol, micMuted) = Audio.GetVolMute(true); } catch { }
            if (Audio.MicHwMuted) micMuted = true;
            try { if (Audio.Default(false) is { } d) (output, outputId) = (d.Name, d.Id); } catch { }
            try { if (Audio.Default(true) is { } d) (input, inputId) = (d.Name, d.Id); } catch { }
            try { outKind = Audio.OutputKind(); } catch { }
           
            if (DateTime.Now - _devAt > TimeSpan.FromSeconds(2))
            {
                _devAt = DateTime.Now;
                try { _outs = Audio.List(false); _ins = Audio.List(true); } catch { }
            }

           
            var cfg = Store.I.Get();
            var dyn = Dyn.Compute(cfg);
            var keys = Model.AllKeys(cfg).Select(x => x.key)
                .Concat(dyn.Select(kv => kv.Value?["items"]).OfType<JsonArray>().SelectMany(a => a.OfType<JsonObject>())).ToList();

            bool needProcs = false, needDisplay = false, needScreen = false, needStats = false, needTimer = false;
            foreach (var k in keys)
            {
                var a = k["action"]; var at = a.Str("type"); var tg = a.Str("target"); var lb = k.Str("label");
                if (k["state"].Str("source") == "appRunning" || at == "program" || at == "close" || at == "rgb") needProcs = true;
                if (at == "stat") needStats = true;
                if (at == "timer") needTimer = true;
                if (at == "display" || at == "monitor" || tg == "brightness" || tg == "contrast" || lb.Contains("{brightness}") || lb.Contains("{contrast}")) needDisplay = true;
                if ((at == "screen" && a.Str("what") is "refresh" or "resolution") || lb.Contains("{hz}") || lb.Contains("{res}")) needScreen = true;
            }
           
            if (needDisplay && DateTime.Now - _displayAt > TimeSpan.FromSeconds(5)) { _displayAt = DateTime.Now; try { Display.ReadAll(); } catch { } }
            if (needProcs && DateTime.Now - _procsAt > TimeSpan.FromSeconds(2))
            {
                _procsAt = DateTime.Now;
                var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (var p in Process.GetProcesses()) { try { set.Add(p.ProcessName); } catch { } p.Dispose(); }
                _procs = set;
            }
           
            var mons = needDisplay ? Display.List() : new List<Display.Mon>();
            var mvs = Mv.Current();

            var on = new JsonObject(); var off = new JsonObject(); var run = new JsonObject(); var cur = new JsonObject();
            // 버튼을 누르면 바뀔 장치가 지금 쓰는 장치인지 (같은 제품이 둘이어도 하나만 켜짐)
            bool IsOut(string dev) => DevNames.Find(_outs, dev) is { } d ? d.Id == outputId : dev != "" && output.IndexOf(dev, StringComparison.OrdinalIgnoreCase) >= 0;
            bool IsIn(string dev) => DevNames.Find(_ins, dev) is { } d ? d.Id == inputId : dev != "" && input.IndexOf(dev, StringComparison.OrdinalIgnoreCase) >= 0;
            foreach (var k in keys)
            {
                var id = k.Str("id");
                var a = k["action"];
                // 연결 안 된 대상 → 흐리게
               
                // 잠깐(6초 안) 안 되는 건 흐리게 안 함 (모니터·오디오·확장이 다시 잡히는 사이 깜빡임 방지). 되면 바로 또렷하게
                if (Unavailable(a, mons, mvs))
                {
                    if (!_offSince.TryGetValue(id, out var since)) _offSince[id] = since = DateTime.Now;
                    if (DateTime.Now - since > TimeSpan.FromSeconds(6)) off[id] = true;   // 0.4초마다 다시 봄
                }
                else _offSince.Remove(id);
                // 프로그램 실행 중 표시
                if (a.Str("type") == "program" && a.Bool("showRunning", true))
                {
                    var pn = Proc(a.Str("process") != "" ? a.Str("process") : a.Str("path"));
                    if (pn != "" && _procs.Contains(pn)) run[id] = true;
                }
                // 지금 쓰는 출력 · 입력 장치 전환 버튼 → 따로 표시 (색 · 그림과 상관없이 보이게)
                var at0 = a.Str("type");
                if ((at0 == "audioOut" && IsOut(a.Str("device"))) || (at0 == "audioIn" && IsIn(a.Str("device")))) cur[id] = true;
                var st = k["state"];
                var src = st.Str("source", "none");
                bool v;
                switch (src)
                {
                    case "toggle": v = Toggles.TryGetValue(id, out var t) && t; break;
                    case "micMuted": v = micMuted; break;
                    case "outputMuted": v = outMuted; break;
                    case "outputDevice": v = IsOut(st.Str("device")); break;
                    case "inputDevice": v = IsIn(st.Str("device")); break;
                    case "appRunning": v = Proc(st.Str("process")) is var pn2 && pn2 != "" && _procs.Contains(pn2); break;
                    case "siteMuted": v = Site.Muted(st.Str("site")); break;
                    default:
                        if (!src.StartsWith("mv")) continue;   // 멀티뷰 상태만 (아니면 멀티뷰 상태를 괜히 복사함)
                        var mv = Mv.On(src, k);
                        if (mv == null) continue;
                        v = mv.Value; break;
                }
                on[id] = v;
            }

           
            // 기기마다 지금 쓰는 프로필: 스마트 프로필(앞에 있는 프로그램) > 직접 전환 > 기본
            var fg = ForegroundApp();
            var active = new JsonObject();
            bool AppHit(JsonObject p) => (p["apps"] as JsonArray)?.Any(x => x is JsonValue xv && xv.TryGetValue(out string sx) && Proc(sx).Equals(fg, StringComparison.OrdinalIgnoreCase)) == true;
            var smartSet = fg == "" ? "" : Model.Profiles(cfg).FirstOrDefault(AppHit).Str("set");   // 한 기기 버튼판에만 적어도 묶음 전체가 바뀜
            foreach (var d in Model.Devices(cfg))
            {
                var devId = d.Str("id");
                var smart = fg == "" ? null : Model.Profiles(cfg, devId).FirstOrDefault(p => AppHit(p) || (smartSet != "" && p.Str("set") == smartSet));
                var manual = Profiles.Manual(devId);
                var pid = smart?.Str("id") ?? (Model.Profile(cfg, manual) != null ? manual : d.Str("profile"));
                active[devId] = pid;
            }

            var obj = new JsonObject
            {
                ["vol"] = vol, ["micVol"] = micVol, ["rgbNow"] = Rgb.Now, ["outMuted"] = outMuted, ["micMuted"] = micMuted, ["output"] = output, ["input"] = input, ["outKind"] = outKind,
                ["on"] = on, ["off"] = off, ["run"] = run, ["cur"] = cur, ["active"] = active, ["fg"] = fg,
            };
            obj["outputId"] = outputId; obj["inputId"] = inputId;
            IEnumerable<string> Used(string type) => keys.Where(k => k["action"].Str("type") == type).Select(k => k["action"].Str("device"));
            obj["devNames"] = new JsonObject { ["out"] = DevNames.Map(_outs, false, Used("audioOut")), ["in"] = DevNames.Map(_ins, true, Used("audioIn")) };
            if (needDisplay) { try { obj["mon"] = Display.Snapshot(); } catch { } }
            if (needScreen) { try { obj["screen"] = MonitorActions.ScreenSnapshot(); } catch { } }
            if (mons.Count > 0)   // 밝기·명암 버튼에 작게 보여 줄 모니터 제품명
            {
                var names = new JsonObject();
                foreach (var m in mons) names[m.Key] = m.Name;
                obj["monNames"] = names;
            }
            if (mvs != null) obj["mv"] = mvs;
            var site = Site.Snapshot();
            if (site != null) obj["site"] = site;
            if (dyn.Count > 0) obj["dyn"] = dyn;
            var timers = Timers.Snapshot();
            if (timers != null) obj["timer"] = timers;
            if (needTimer && Timers.LastAll() is { Count: > 0 } tl) obj["timerLast"] = tl;
            if (needStats) { try { obj["stat"] = Stats.Snapshot(); } catch (Exception e) { Log.Write("stat: " + e.Message); } }
           
            var s = obj.ToJsonString();
            if (s == _last) return;
            _last = s;
            Current = obj;
            Changed?.Invoke(obj);
        }

        /// 이 동작의 대상이 지금 연결돼 있지 않은지
        static bool Unavailable(JsonNode a, List<Display.Mon> mons, JsonObject mvs)
        {
            switch (a.Str("type"))
            {
                case "audioOut": return !Has(_outs, a.Str("device"));
                case "audioIn": return !Has(_ins, a.Str("device"));
                case "mic": return _ins.Count == 0;
                case "display":
                case "monitor": return !MonOk(a.Str("monitor", "all"), mons);
                case "mv": return mvs == null;
                case "siteVol": return !Site.Has(a.Str("site", "all"));
                case "rgb": return !Rgb.Available || !_procs.Contains("OpenRGB");
                case "slider":
                    var tg = a.Str("target");
                    if (tg == "brightness" || tg == "contrast") return !MonOk(a.Str("monitor", "all"), mons);
                    if (tg == "mic") return _ins.Count == 0;
                    if (tg == "site") return !Site.Has(a.Str("site", "all"));
                    if (tg == "mvTile") return mvs == null || Mv.Tile(a.Int("slot", 0)) == null;
                    return false;
            }
            return false;
        }

        static bool MonOk(string monitor, List<Display.Mon> mons) =>
            mons.Count > 0 && (monitor == "all" || monitor == "" || mons.Any(m => m.Key == monitor || m.Name == monitor));
    }

    /// 기기마다 직접 전환한 프로필 (프로그램을 다시 켜면 기본 프로필로)
    static class Profiles
    {
        static readonly ConcurrentDictionary<string, string> Chosen = new();
        public static string Manual(string device) => Chosen.TryGetValue(device ?? "", out var p) ? p : null;
        /// 프로필 바꾸기: 같은 묶음(set)의 버튼판으로 모든 기기를 함께 바꿈. 그 묶음에 버튼판이 없는 기기는 기본 버튼판
        public static void Set(string device, string profile)
        {
            var cfg = Store.I.Get();
            var set = Model.Profile(cfg, profile).Str("set");
            if (set == "") Chosen[device ?? ""] = profile;
            else
                foreach (var d in Model.Devices(cfg))
                {
                    var b = Model.Profiles(cfg, d.Str("id")).FirstOrDefault(p => p.Str("set") == set);
                    if (b != null) Chosen[d.Str("id")] = b.Str("id"); else Chosen.TryRemove(d.Str("id"), out _);
                }
            State.Poke();
        }
        public static string Active(string device) => State.Current["active"].Str(device ?? "");
    }

    /// 키 누르기 (PC 창 / 폰 공통). how: press | double | hold
    static class Runner
    {
        public static (bool ok, string message) Press(string keyId, string how, string folderId, string device, string who, int secs = 0)
        {
            var k = Store.I.FindKey(keyId) ?? Dyn.Find(folderId, keyId);
            if (k == null) return (false, "키 없음 (설정 변경됨)");
            if (State.IsOff(k)) return (false, "연결 안 됨");
            var st = k["state"];
            JsonNode act = k["action"];
            if (how == "double") act = k["logic"]?["double"];
            else if (how == "hold")
            {
                act = k["logic"]?["hold"];
                // 프로그램 열기 키를 길게 누르면: 아무것도 안 함 / 닫기 / 강제 종료 (정품 Open Application)
                var main = k["action"];
                if (act == null && main.Str("type") == "program" && main.Str("hold", "none") != "none")
                    act = new JsonObject { ["type"] = "close", ["path"] = main.Str("process") != "" ? main.Str("process") : main.Str("path"), ["force"] = main.Str("hold") == "kill" };
                // 타이머를 길게 누르면 처음으로
                if (act == null && main.Str("type") == "timer") act = new JsonObject { ["type"] = "timerReset" };
            }
            else if (State.IsOn(k) && st?["action"] is JsonObject a2 && a2.Str("type", "none") != "none") act = a2;
            if (act == null) return (false, "이 누르기 방식에 지정된 동작 없음");
            try
            {
                var msg = act.Str("type") switch
                {
                    "timer" => Timers.Press(k.Str("id"), act, k.Str("label").Replace("{timer}", "").Trim(), how == "press" ? secs : 0),
                    "timerReset" => Timers.Reset(k.Str("id")),
                    _ => Actions.Run(act, 0, device),
                };
                if (how == "press" && st.Str("source") == "toggle") State.Flip(k.Str("id"));
                Log.Write($"[{who}] {k.Str("label")} ({how}) => OK {msg}");
                return (true, msg);
            }
            catch (Exception e)
            {
                Log.Write($"[{who}] {k.Str("label")} ({how}) => ERR {e.Message}");
                return (false, e.Message);
            }
            finally { State.Poke(); }
        }
    }
}
