using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using System.Threading;

namespace MyDeck
{
    /// 조명: OpenRGB(127.0.0.1:6742)의 SDK 서버와 직접 대화 (파이썬·스크립트 필요 없음, 한 번에 하나씩)
    /// 동작: color 헥스 / profile 이름(_Dark) / next / prev / dark / off / now
    static class Rgb
    {
        static readonly object RunLock = new();
        static readonly object DataLock = new();
        static List<string> _profiles;
        static DateTime _profilesAt = DateTime.MinValue;
        static readonly string DataFile = Path.Combine(Paths.Data, "rgb.json");

        /// OpenRGB 말고 이 PC에 깔린 조명 프로그램 (시작 메뉴 바로가기로 찾음). 이 프로그램들은 직접 조종할 방법이 없어서
        /// '열기' 버튼과, 그 프로그램에 정해 둔 프로필 단축키를 누르는 버튼으로 씀
        static readonly (string name, string pattern)[] OtherApps =
        {
            ("iCUE", @"^iCUE"), ("Razer Synapse", @"^Razer Synapse"), ("SignalRGB", @"^SignalRGB"), ("G HUB", @"^Logitech G HUB|^LGHUB|^G HUB"),
            ("Armoury Crate", @"^Armoury Crate"), ("NZXT CAM", @"^NZXT CAM"), ("MSI Center", @"^MSI Center"), ("Mystic Light", @"Mystic Light"),
            ("SteelSeries GG", @"^SteelSeries GG"), ("NGENUITY", @"NGENUITY"), ("L-Connect", @"^L-Connect"), ("RGB Fusion", @"RGB Fusion"),
            ("Gigabyte Control Center", @"^GIGABYTE Control Center"), ("Alienware Command Center", @"^Alienware Command Center"), ("Aura Creator", @"^Aura"),
        };
        public static List<(string name, string path)> Others()
        {
            var found = new List<(string, string)>();
            try
            {
                var roots = new[] { Environment.GetFolderPath(Environment.SpecialFolder.StartMenu), Environment.GetFolderPath(Environment.SpecialFolder.CommonStartMenu) };
                var links = roots.Where(Directory.Exists).SelectMany(r => Directory.EnumerateFiles(r, "*.lnk", SearchOption.AllDirectories)).ToList();
                foreach (var (name, pat) in OtherApps)
                {
                    var hit = links.FirstOrDefault(l => Regex.IsMatch(Path.GetFileNameWithoutExtension(l), pat, RegexOptions.IgnoreCase)
                        && !Regex.IsMatch(Path.GetFileNameWithoutExtension(l), "uninstall|제거", RegexOptions.IgnoreCase));
                    if (hit != null) found.Add((name, hit));
                }
            }
            catch { }
            return found;
        }

        /// OpenRGB가 이 PC에 있나 (켜져 있거나 설치돼 있으면).
        /// 5초 동안 기억: 상태 계산이 조명 버튼마다 불러서, 매번 프로세스 목록을 뒤지면 CPU 한 코어의 절반을 씀
        static bool _avail; static DateTime _availAt;
        public static bool Available
        {
            get
            {
                if (DateTime.Now - _availAt < TimeSpan.FromSeconds(5)) return _avail;
                _avail = Check(); _availAt = DateTime.Now;
                return _avail;
            }
        }
        static bool Check()
        {
            {
                if (Process.GetProcessesByName("OpenRGB").Length > 0) return true;
                string[] where =
                {
                    Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "OpenRGB", "OpenRGB.exe"),
                    Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "OpenRGB", "OpenRGB.exe"),
                    Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", "OpenRGB", "OpenRGB.exe"),
                    Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.StartMenu), "Programs", "OpenRGB.lnk"),
                    Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonStartMenu), "Programs", "OpenRGB.lnk"),
                };
                return where.Any(File.Exists);
            }
        }

        public static readonly Regex HexRe = new(@"^#?[0-9a-fA-F]{6}$");
        static readonly Regex NameRe = new(@"^[\p{L}\p{N}_ \-]{1,40}$");

        public static string NormHex(string h)
        {
            h = (h ?? "").Trim();
            if (!HexRe.IsMatch(h)) throw new Exception("색 형식 오류 (#RRGGBB)");
            return "#" + h.TrimStart('#').ToLowerInvariant();
        }

        /// OpenRGB에 붙어서 일 하나 하고 끊기 (한 번에 하나씩)
        static T With<T>(Func<OpenRgbClient, T> work)
        {
            lock (RunLock)
            {
                using var c = new OpenRgbClient();
                return work(c);
            }
        }
        static void With(Action<OpenRgbClient> work) => With<bool>(c => { work(c); return true; });

        // 조명을 끄고 켤 때 이 PC에만 있는 추가 동작 (예전 rgb_tool.py가 하던 것). 없으면 아무것도 안 함
        static void AfterChange(OpenRgbClient c)
        {
            try
            {
                var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
                var hook = Path.Combine(home, "dn_lcd.py");
                if (!File.Exists(hook) || Python == null) return;
                try { c.Refresh(); } catch { }
                var flag = Path.Combine(home, ".lights_off");
                bool lit = c.AnyLit;
                if (lit == !File.Exists(flag)) return;
                if (lit) File.Delete(flag); else File.WriteAllText(flag, "");
                var psi = new ProcessStartInfo(Python) { UseShellExecute = false, CreateNoWindow = true };
                psi.ArgumentList.Add(hook); psi.ArgumentList.Add(lit ? "on" : "off");
                using var p = Process.Start(psi);
                p?.WaitForExit(10000);
            }
            catch (Exception e) { Log.Write("조명 추가 동작 실패: " + e.Message); }
        }
        static string Python
        {
            get
            {
                try
                {
                    var root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", "Python");
                    if (!Directory.Exists(root)) return null;
                    return Directory.GetDirectories(root, "Python3*")
                        .OrderByDescending(d => int.TryParse(Regex.Match(Path.GetFileName(d), @"\d+").Value, out var n) ? n : 0)
                        .Select(d => Path.Combine(d, "python.exe")).FirstOrDefault(File.Exists);
                }
                catch { return null; }
            }
        }

        const string LastName = "claude_last";   // 끄기 전 모습을 기억해 두는 프로필 이름 (예전과 같은 이름이라 그대로 이어짐)

        /// 프로필 이름 찾기 (대소문자·띄어쓰기 무시, '_Dark'/'dark' 붙임 처리)
        static string Resolve(List<string> names, string want, out bool dark)
        {
            want = Regex.Replace((want ?? "").Trim(), @"\s+", "");
            dark = Regex.IsMatch(want, @"_?dark$", RegexOptions.IgnoreCase);
            var bas = Regex.Replace(want, @"_?(dark|light)$", "", RegexOptions.IgnoreCase);
            var full = dark ? bas + "_Dark" : bas;
            return names.FirstOrDefault(n => n.Equals(full, StringComparison.OrdinalIgnoreCase))
                ?? names.FirstOrDefault(n => n.Replace(" ", "").Equals(full, StringComparison.OrdinalIgnoreCase)) ?? full;
        }

        static void LoadProfile(OpenRgbClient c, string name)
        {
            var names = c.Profiles();
            var real = Resolve(names, name, out _);
            if (Regex.Replace(real, @"_?(dark|light)$", "", RegexOptions.IgnoreCase).Equals("off", StringComparison.OrdinalIgnoreCase))
            {
                if (c.AnyLit) c.Save(LastName);
                c.SetAll(0);
                return;
            }
            if (!names.Any(n => n.Equals(real, StringComparison.OrdinalIgnoreCase))) throw new Exception($"OpenRGB에 '{real}' 프로필 없음");
            c.Load(real);
            System.Threading.Thread.Sleep(150);
            c.FixDram();
        }

        /// 다음·이전 순서: OpenRGB에 저장된 프로필 순서 그대로 ('_Dark'는 같은 프로필의 어두운 판)
        static List<string> Order(List<string> names) => names
            .Where(n => !n.EndsWith("_Dark", StringComparison.OrdinalIgnoreCase) && !n.Equals(LastName, StringComparison.OrdinalIgnoreCase))
            .ToList();

        static string Step(OpenRgbClient c, string cmd)
        {
            var names = c.Profiles();
            var order = Order(names);
            if (order.Count == 0) throw new Exception("OpenRGB에 저장된 프로필 없음");
            var d = Data();
            // 예전 rgb_tool.py를 쓰던 PC: 그 순서와 위치를 한 번 가져와 그대로 이어감
            if (d["order"] == null)
            {
                try
                {
                    var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
                    var py = Paths.UserScript("rgb-monitor", "rgb_tool.py");
                    var m = File.Exists(py) ? Regex.Match(File.ReadAllText(py), @"ORDER\s*=\s*\[([^\]]*)\]") : Match.Empty;
                    var old = m.Success ? Regex.Matches(m.Groups[1].Value, @"'([^']+)'|""([^""]+)""").Select(q => q.Groups[1].Success ? q.Groups[1].Value : q.Groups[2].Value).ToList() : new List<string>();
                    Put("order", new JsonArray(old.Select(x => (JsonNode)x).ToArray()));
                    var st = Path.Combine(home, ".rgb_state.json");
                    if (old.Count > 0 && d["cycle"] == null && File.Exists(st) && JsonNode.Parse(File.ReadAllText(st)) is JsonObject so)
                        Put("cycle", new JsonObject { ["i"] = so.Int("i", -1), ["dark"] = so.Bool("dark") });
                }
                catch { Put("order", new JsonArray()); }
                d = Data();
            }
            // 정해 둔 순서가 있으면 그 순서 (OpenRGB에 없는 이름은 빼고, 새 프로필은 뒤에)
            if (d["order"] is JsonArray oa && oa.Count > 0)
            {
                var want = oa.Select(x => x?.ToString() ?? "").Select(x => order.FirstOrDefault(o => o.Equals(x, StringComparison.OrdinalIgnoreCase))).Where(x => x != null).Distinct().ToList();
                order = want.Concat(order.Where(o => !want.Contains(o))).ToList();
            }
            int i = d["cycle"]?["i"]?.GetValue<int>() ?? -1;
            bool dark = d["cycle"]?["dark"]?.GetValue<bool>() ?? false;
            if (cmd == "next") i = (i + 1) % order.Count;
            else if (cmd == "prev") i = ((i - 1) % order.Count + order.Count) % order.Count;
            else if (cmd == "dark") { dark = !dark; i = Math.Max(i, 0); }
            i = Math.Clamp(i, 0, order.Count - 1);
            var name = order[i];
            var target = dark && names.Any(n => n.Equals(name + "_Dark", StringComparison.OrdinalIgnoreCase)) ? name + "_Dark" : name;
            c.Load(target);
            System.Threading.Thread.Sleep(150);
            c.FixDram();
            Put("cycle", new JsonObject { ["i"] = i, ["dark"] = dark });
            return name + (target != name ? " (어둡게)" : "");
        }

        static void Put(string key, JsonNode v)
        {
            lock (DataLock)
            {
                JsonObject d;
                try { d = File.Exists(DataFile) ? JsonNode.Parse(File.ReadAllText(DataFile)) as JsonObject : null; } catch { d = null; }
                d ??= new JsonObject();
                d[key] = v;
                try { File.WriteAllText(DataFile, d.ToJsonString()); } catch { }
            }
        }

        /// 기상·취침: 끄기 전 모습을 기억했다가 되돌림
        public static string Sleep() => With(c =>
        {
            if (c.AnyLit) c.Save(LastName);
            c.SetAll(0);
            System.Threading.Thread.Sleep(800);
            c.SetAll(0);
            AfterChange(c);
            SetNow("꺼짐");
            return "조명 끔";
        });
        public static string Wake() => With(c =>
        {
            var names = c.Profiles();
            if (!names.Any(n => n.Equals(LastName, StringComparison.OrdinalIgnoreCase))) return "되돌릴 조명 없음";
            c.Load(LastName);
            System.Threading.Thread.Sleep(150);
            c.FixDram();
            AfterChange(c);
            SetNow("");
            return "조명 되돌림";
        });

        /// 프로필 목록 (5분 동안 기억). 실패하면 빈 목록
        public static List<string> Profiles(bool refresh = false)
        {
            lock (DataLock) if (!refresh && _profiles != null && DateTime.Now - _profilesAt < TimeSpan.FromMinutes(5)) return _profiles.ToList();
            var list = new List<string>();
            try
            {
                list = With(c => c.Profiles()).Where(n => n != "" && !n.Equals(LastName, StringComparison.OrdinalIgnoreCase)).ToList();
            }
            catch (Exception e) { Log.Write("조명 프로필 목록 실패: " + e.Message); return _profiles?.ToList() ?? list; }
            lock (DataLock) { _profiles = list; _profilesAt = DateTime.Now; }
            return list.ToList();
        }

        /// 기다리지 않고 지금 아는 목록 (오래됐으면 뒤에서 새로 읽고, 다 읽으면 화면을 다시 그림). 프로필 폴더 자동 채우기용
        static int _refreshing;
        public static List<string> ProfilesCached()
        {
            bool stale;
            List<string> cur;
            lock (DataLock) { cur = _profiles?.ToList() ?? new List<string>(); stale = _profiles == null || DateTime.Now - _profilesAt > TimeSpan.FromMinutes(5); }
            if (stale && Available && Interlocked.Exchange(ref _refreshing, 1) == 0)
                ThreadPool.QueueUserWorkItem(_ => { try { Profiles(true); } finally { _refreshing = 0; State.Poke(); } });
            return cur;
        }

        // ---------- 최근 색 (색 고르기 창에 보여 줌) ----------
        public static JsonObject Data()
        {
            lock (DataLock)
            {
                try { if (File.Exists(DataFile)) return JsonNode.Parse(File.ReadAllText(DataFile)) as JsonObject ?? new JsonObject(); }
                catch { }
                return new JsonObject();
            }
        }

        static void Remember(string hex)
        {
            lock (DataLock)
            {
                JsonObject d;
                try { d = File.Exists(DataFile) ? JsonNode.Parse(File.ReadAllText(DataFile)) as JsonObject : null; } catch { d = null; }
                d ??= new JsonObject();
                var recent = new List<string>();
                if (d["recent"] is JsonArray arr)
                    foreach (var x in arr) if (x is JsonValue v && v.TryGetValue(out string s) && HexRe.IsMatch(s)) recent.Add(s);
                recent.RemoveAll(x => string.Equals(x, hex, StringComparison.OrdinalIgnoreCase));
                recent.Insert(0, hex);
                d["last"] = hex;
                d["recent"] = new JsonArray(recent.Take(8).Select(x => (JsonNode)x).ToArray());
                try { File.WriteAllText(DataFile, d.ToJsonString()); } catch { }
            }
        }

        public static string SetColor(string hex)
        {
            hex = NormHex(hex);
            With(c => { c.SetAll(Convert.ToInt32(hex.TrimStart('#'), 16)); AfterChange(c); });
            Remember(hex);
            return "조명 " + hex;
        }

        // 지금 적용 중인 것 (이 프로그램으로 바꾼 것 기준. rgb.json의 "now"에 기억)
        static string _now;
        public static string Now
        {
            get
            {
                lock (DataLock)
                {
                    if (_now != null) return _now;
                    try { _now = (File.Exists(DataFile) ? JsonNode.Parse(File.ReadAllText(DataFile)) : null)?["now"]?.GetValue<string>() ?? ""; } catch { _now = ""; }
                    return _now;
                }
            }
        }
        static void SetNow(string v)
        {
            v = (v ?? "").Trim();
            lock (DataLock)
            {
                _now = v;
                JsonObject d;
                try { d = File.Exists(DataFile) ? JsonNode.Parse(File.ReadAllText(DataFile)) as JsonObject : null; } catch { d = null; }
                d ??= new JsonObject();
                d["now"] = v;
                try { File.WriteAllText(DataFile, d.ToJsonString()); } catch { }
            }
            State.Poke();
        }

        /// 버튼 동작 {type:'rgb', mode, color, profile, dark}
        public static string Action(JsonNode a)
        {
            switch (a.Str("mode", "color"))
            {
                case "color": { var r = SetColor(a.Str("color")); SetNow(NormHex(a.Str("color")).ToUpperInvariant()); return r; }
                case "profile":
                    var name = a.Str("profile").Trim();
                    if (!NameRe.IsMatch(name)) throw new Exception("프로필 미지정");
                    var full = name + (a.Bool("dark") && !name.EndsWith("_Dark", StringComparison.OrdinalIgnoreCase) ? "_Dark" : "");
                    With(c => { LoadProfile(c, full); AfterChange(c); });
                    SetNow(full.Replace("_Dark", " (어둡게)"));
                    return "조명 프로필 " + full.Replace("_Dark", " (어둡게)");
                case "next": case "prev": case "dark":
                    { var cmd = a.Str("mode"); var r = With(c => { var x = Step(c, cmd); AfterChange(c); return x; }); SetNow(r); return "조명 " + r; }
                case "off": With(c => { if (c.AnyLit) c.Save(LastName); c.SetAll(0); AfterChange(c); }); SetNow("꺼짐"); return "조명 끔";
                case "sleep": return Sleep();
                case "wake": return Wake();
                case "now": return Now != "" ? "조명: " + Now : "변경한 조명 기록 없음";
                case "pick": throw new Exception("색 고르기: 버튼판·폰 화면에서만 가능");
            }
            throw new Exception("모르는 조명 동작");
        }
    }
}
