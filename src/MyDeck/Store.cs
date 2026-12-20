using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace MyDeck
{
    static class Paths
    {
        public static readonly string AppDir = AppContext.BaseDirectory;
        public static readonly string Web = Path.Combine(AppDir, "web");
        // 설정은 프로그램 옆 data 폴더에 둠. (AppData는 실행한 방식에 따라 다른 곳으로 바뀌어 보일 수 있어서 쓰지 않음)
        // 폴더째 다른 PC로 복사하면 설정도 같이 감.
        public static readonly string Data = Path.Combine(AppContext.BaseDirectory, "data");
        public static readonly string Icons = Path.Combine(Data, "icons");
        public static readonly string Config = Path.Combine(Data, "config.json");
        public static readonly string Tokens = Path.Combine(Data, "tokens.json");
        public static readonly string Window = Path.Combine(Data, "window.json");
        public static readonly string Log = Path.Combine(Data, "deck.log");
        public static readonly string WebView = Path.Combine(Data, "webview2");

        /// 이 PC에만 있는 스크립트: Claude-Scripts 폴더에 먼저, 없으면 예전 자리(홈)
        public static string UserScript(string sub, string name)
        {
            var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            var p = Path.Combine(home, "Claude-Scripts", sub, name);
            return File.Exists(p) ? p : Path.Combine(home, name);
        }
        public static bool HasPcScript => File.Exists(UserScript("pc-control", "pc.ps1"));

        static Paths()
        {
            bool fresh = !File.Exists(Path.Combine(Data, "config.json"));
            Directory.CreateDirectory(Icons);
            if (fresh) MigrateOld();
        }

        /// 예전 위치(AppData\Roaming\MyDeck, 패키지 앱이 바꿔 놓은 LocalCache 사본)에서 가장 최근 설정을 가져옴
        static void MigrateOld()
        {
            try
            {
                var cands = new List<string> { Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "MyDeck") };
                var pk = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Packages");
                if (Directory.Exists(pk))
                    foreach (var d in Directory.GetDirectories(pk))
                    {
                        var c = Path.Combine(d, "LocalCache", "Roaming", "MyDeck");
                        if (Directory.Exists(c)) cands.Add(c);
                    }
                var found = cands.Where(c => File.Exists(Path.Combine(c, "config.json")))
                                 .OrderByDescending(c => File.GetLastWriteTime(Path.Combine(c, "config.json"))).ToList();
                if (found.Count == 0) return;
                var best = found[0];
                foreach (var f in new[] { "config.json", "tokens.json", "window.json", "editor.json" })
                {
                    var src = Path.Combine(best, f);
                    if (File.Exists(src)) File.Copy(src, Path.Combine(Data, f), true);
                }
                foreach (var c in found)   // 올렸던 이미지는 모든 사본에서 모음
                {
                    var ic = Path.Combine(c, "icons");
                    if (!Directory.Exists(ic)) continue;
                    foreach (var f in Directory.GetFiles(ic))
                    {
                        var dst = Path.Combine(Icons, Path.GetFileName(f));
                        if (!File.Exists(dst)) File.Copy(f, dst);
                    }
                }
                File.AppendAllText(Path.Combine(Data, "deck.log"), $"{DateTime.Now:MM-dd HH:mm:ss} 예전 설정을 가져옴: {best}\n", Encoding.UTF8);
            }
            catch { }
        }

        /// "/icons/abc.png" -> 실제 파일 경로 (없으면 null)
        public static string IconFile(string url)
        {
            if (string.IsNullOrEmpty(url) || !url.StartsWith("/icons/")) return null;
            var name = url.Substring(7);
            if (name.Contains('/') || name.Contains('\\') || name.Contains("..")) return null;
            var p = Path.Combine(Icons, name);
            return File.Exists(p) ? p : null;
        }
    }

    static class Log
    {
        static readonly object L = new object();
        static readonly Dictionary<string, (DateTime at, int skipped)> _quiet = new();
        /// 자주 되풀이되는 기록 (확장 다시 연결 등): 같은 key는 10분에 한 번만, 그 사이 몇 번 더 있었는지 붙여서
        public static void Quiet(string key, string msg)
        {
            lock (_quiet)
            {
                if (_quiet.TryGetValue(key, out var q) && DateTime.Now - q.at < TimeSpan.FromMinutes(10)) { _quiet[key] = (q.at, q.skipped + 1); return; }
                _quiet[key] = (DateTime.Now, 0);
                if (q.skipped > 0) msg += $" (그 사이 {q.skipped}번 더)";
            }
            Write(msg);
        }
        public static void Write(string msg)
        {
            try
            {
                lock (L)
                {
                    var fi = new FileInfo(Paths.Log);
                    if (fi.Exists && fi.Length > 512 * 1024) File.Move(Paths.Log, Paths.Log + ".old", true);
                    File.AppendAllText(Paths.Log, $"{DateTime.Now:MM-dd HH:mm:ss} {msg}\n", Encoding.UTF8);
                }
            }
            catch { }
        }
    }

    static class J
    {
        public static readonly JsonSerializerOptions Pretty = new JsonSerializerOptions
        {
            WriteIndented = true,
            Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping
        };
        public static readonly JsonSerializerOptions Compact = new JsonSerializerOptions
        {
            Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping
        };

        public static string Str(this JsonNode n, string key, string def = "")
        {
            try
            {
                var v = n?[key];
                if (v == null) return def;
                if (v is JsonValue jv && jv.TryGetValue(out string s)) return s;
                return v.ToJsonString();
            }
            catch { return def; }
        }

        public static int Int(this JsonNode n, string key, int def = 0)
        {
            try
            {
                var v = n?[key];
                if (v is JsonValue jv)
                {
                    if (jv.TryGetValue(out int i)) return i;
                    if (jv.TryGetValue(out double d)) return (int)d;
                    if (jv.TryGetValue(out string s) && int.TryParse(s, out var p)) return p;
                }
            }
            catch { }
            return def;
        }

        public static double Num(this JsonNode n, string key, double def = 0)
        {
            try
            {
                if (n?[key] is JsonValue jv)
                {
                    if (jv.TryGetValue(out double d)) return d;
                    if (jv.TryGetValue(out int i)) return i;
                    if (jv.TryGetValue(out string s) && double.TryParse(s, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var p)) return p;
                }
            }
            catch { }
            return def;
        }

        public static bool Bool(this JsonNode n, string key, bool def = false)
        {
            try
            {
                var v = n?[key];
                if (v is JsonValue jv && jv.TryGetValue(out bool b)) return b;
            }
            catch { }
            return def;
        }

        public static IEnumerable<JsonObject> Objs(this JsonNode n, string key)
        {
            if (n?[key] is JsonArray a)
                foreach (var x in a) if (x is JsonObject o) yield return o;
        }
    }


    /// 설정(config.json)을 들고 있고, 바뀌면 알려줌. PC 창 / 웹 서버가 같이 씀.
    class Store
    {
        public static Store I;
        readonly object _lock = new object();
        JsonObject _cfg;
        Dictionary<string, JsonObject> _tokens;

        public event Action<int> Changed;      // 새 버전
        public event Action TokensCleared;

        public Store()
        {
            I = this;
            if (File.Exists(Paths.Config))
            {
                try { _cfg = JsonNode.Parse(File.ReadAllText(Paths.Config, Encoding.UTF8)) as JsonObject; }
                catch (Exception e) { Log.Write("config 읽기 실패: " + e.Message); }
                if (_cfg?["settings"] is not JsonObject)
                {
                    // 깨진 설정(정전 · 강제 종료 등): 깨진 건 따로 두고, 가장 최근에 제대로 읽히는 백업으로 되살림 (없을 때만 기본 설정)
                    try { File.Copy(Paths.Config, Paths.Config + ".broken", true); } catch { }
                    _cfg = Recover();
                }
                if (_cfg?["pages"] is JsonArray) Backup("before-schema2");
                if (_cfg?["settings"] is JsonObject s0 && !s0.Bool("sets1") && _cfg["profiles"] is JsonArray) Backup("before-sets");   // 프로필 묶음으로 옮기기 전 원본 보관   // 예전 구조 → 새 구조로 옮기기 전 원본 보관
            }
            if (_cfg == null)
            {
                _cfg = Defaults.Config();
                Model.Normalize(_cfg);
                if (Defaults.ApplyLayout(_cfg)) Model.Normalize(_cfg);   // 기본 배치(web\default-layout.json)가 있으면 그 배치·효과로
                Write(Paths.Config, _cfg);
                Log.Write("기본 설정 생성");
            }
            else if (Model.Normalize(_cfg)) Write(Paths.Config, _cfg);
            foreach (var f in new[] { Paths.Tokens, Paths.Tokens + ".tmp" })
            {
                try { _tokens = JsonSerializer.Deserialize<Dictionary<string, JsonObject>>(File.ReadAllText(f)); if (_tokens != null) break; } catch { }
            }
            _tokens ??= new Dictionary<string, JsonObject>();
        }

        /// data\backups 에 지금 설정 사본 (최근 30개만 남김)
        static void Backup(string tag)
        {
            try
            {
                var dir = Path.Combine(Paths.Data, "backups");
                Directory.CreateDirectory(dir);
                if (File.Exists(Paths.Config)) File.Copy(Paths.Config, Path.Combine(dir, $"config-{DateTime.Now:yyyyMMdd-HHmmss}-{tag}.json"), true);
                foreach (var old in new DirectoryInfo(dir).GetFiles("config-*.json").OrderByDescending(f => f.LastWriteTime).Skip(30)) old.Delete();
            }
            catch { }
        }

        /// 깨진 설정 대신 쓸 것: 저장 중이던 .tmp(다 써졌으면), 아니면 data\backups 의 최근 것부터. 다 안 되면 null(기본 설정)
        static JsonObject Recover()
        {
            var cands = new List<string> { Paths.Config + ".tmp" };
            try
            {
                var dir = Path.Combine(Paths.Data, "backups");
                if (Directory.Exists(dir)) cands.AddRange(new DirectoryInfo(dir).GetFiles("config-*.json").OrderByDescending(f => f.LastWriteTime).Select(f => f.FullName));
            }
            catch { }
            foreach (var f in cands)
            {
                try
                {
                    if (!File.Exists(f)) continue;
                    if (JsonNode.Parse(File.ReadAllText(f, Encoding.UTF8)) is JsonObject o && o["settings"] is JsonObject)
                    {
                        Log.Write("설정 파일이 깨져서 되살림: " + Path.GetFileName(f));
                        Write(Paths.Config, o);
                        return o;
                    }
                }
                catch { }
            }
            Log.Write("설정 파일이 깨졌고 되살릴 백업이 없어 기본 설정으로 (깨진 파일: config.json.broken)");
            return null;
        }

        DateTime _lastBackup = DateTime.MinValue;

        static void Write(string path, JsonNode node) => WriteText(path, node.ToJsonString(J.Pretty));

        /// 끝까지 디스크에 쓴 뒤 바꿔치기 (도중에 꺼져도 옛 파일이나 새 파일 중 하나는 온전히 남음)
        public static void WriteText(string path, string text)
        {
            var tmp = path + ".tmp";
            var bytes = new UTF8Encoding(false).GetBytes(text);
            using (var fs = new FileStream(tmp, FileMode.Create, FileAccess.Write, FileShare.None, 4096, FileOptions.WriteThrough))
            {
                fs.Write(bytes, 0, bytes.Length);
                fs.Flush(true);
            }
            File.Move(tmp, path, true);
        }

        /// 복사본을 돌려줌 (마음대로 읽어도 됨)
        public JsonObject Get() { lock (_lock) return (JsonObject)_cfg.DeepClone(); }
        public int Version { get { lock (_lock) return _cfg.Int("version"); } }
        public JsonObject Settings { get { lock (_lock) return (JsonObject)_cfg["settings"].DeepClone(); } }
        public string Pin { get { lock (_lock) return _cfg["settings"].Str("pin"); } }

        public JsonObject FindKey(string keyId)
        {
            lock (_lock) return (JsonObject)Model.FindKey(_cfg, keyId)?.DeepClone();
        }

        public static string Validate(JsonObject c)
        {
            if (c == null) return "설정 없음";
            if (c["settings"] is not JsonObject) return "settings 없음";
            if (c["devices"] is not JsonArray devs || devs.Count == 0) return "기기 없음";
            if (c["profiles"] is not JsonArray profs || profs.Count == 0) return "프로필 없음";
            var ids = new HashSet<string>();
            foreach (var p in profs)
            {
                if (p is not JsonObject po || string.IsNullOrEmpty(po.Str("id"))) return "프로필 형식 오류";
                if (!ids.Add(po.Str("id"))) return "프로필 id 중복";
                if (po["pages"] is not JsonArray pages || pages.Count == 0 || pages.Count > Model.MaxPages) return "페이지 수: 1~10개";
                foreach (var pg in pages)
                    if (pg is not JsonObject pgo || pgo["keys"] is not JsonObject) return "페이지 형식 오류";
            }
            return null;
        }

        /// 저장. 다른 곳에서 먼저 바뀌었으면 (false, 현재버전)
        public (bool ok, int version, string error) Save(JsonObject next, int baseVersion, string newPin = null)
        {
            var err = Validate(next);
            if (err != null) return (false, Version, err);
            int ver; bool pinChanged = false;
            lock (_lock)
            {
                var cur = _cfg.Int("version");
                if (baseVersion != cur) return (false, cur, "conflict");
                var settings = (JsonObject)next["settings"];
                var oldPin = _cfg["settings"].Str("pin");
                settings["pin"] = string.IsNullOrEmpty(newPin) ? oldPin : newPin;
                pinChanged = settings.Str("pin") != oldPin;
                next["version"] = cur + 1;
                Model.Normalize(next);
                if (DateTime.Now - _lastBackup > TimeSpan.FromMinutes(10)) { Backup("auto"); _lastBackup = DateTime.Now; }   // 자동 백업
                // 되돌리기(Ctrl+Z) 기록: 바뀌기 전 설정을 쌓아 둠. 새로 바꾸면 다시하기 기록은 버림
                _undo.Add(_cfg);
                if (_undo.Count > MaxUndo) _undo.RemoveAt(0);
                _redo.Clear();
                _cfg = next;
                Write(Paths.Config, _cfg);
                ver = cur + 1;
            }
            if (pinChanged) ClearTokens();
            Changed?.Invoke(ver);
            return (true, ver, null);
        }

        const int MaxUndo = 50;
        readonly List<JsonObject> _undo = new(), _redo = new();

        /// 한 단계 되돌리기(back=true) / 다시하기. PIN은 지금 것을 그대로 둠. 기록이 없으면 false
        public (bool ok, int version) Step(bool back)
        {
            int ver;
            lock (_lock)
            {
                var from = back ? _undo : _redo;
                var to = back ? _redo : _undo;
                if (from.Count == 0) return (false, _cfg.Int("version"));
                var prev = from[^1];
                from.RemoveAt(from.Count - 1);
                to.Add(_cfg);
                var next = (JsonObject)prev.DeepClone();
                ver = _cfg.Int("version") + 1;
                next["version"] = ver;
                ((JsonObject)next["settings"])["pin"] = _cfg["settings"].Str("pin");
                _cfg = next;
                Write(Paths.Config, _cfg);
            }
            Changed?.Invoke(ver);
            return (true, ver);
        }
        public (int undo, int redo) History { get { lock (_lock) return (_undo.Count, _redo.Count); } }
        /// 지금 설정과 되돌리기 · 다시하기 기록 (안 쓰는 그림 찾기용)
        public List<string> AllJson() { lock (_lock) return _undo.Concat(_redo).Append(_cfg).Select(c => c.ToJsonString()).ToList(); }

        /// PC 창에서 바꾸는 작은 수정용
        public void Mutate(Action<JsonObject> f)
        {
            // 그 사이 폰 등에서 먼저 저장했으면(충돌) 새 설정에 같은 수정을 다시 적용 (조용히 버려지지 않게)
            for (int i = 0; i < 5; i++)
            {
                var c = Get();
                f(c);
                var (ok, _, err) = Save(c, c.Int("version"));
                if (ok) return;
                if (err != "conflict") { Log.Write("설정 저장 실패: " + err); return; }
            }
            Log.Write("설정 저장 실패: 계속 충돌");
        }

        public bool TokenValid(string t) { if (string.IsNullOrEmpty(t)) return false; lock (_lock) return _tokens.ContainsKey(t); }

        public string AddToken(string ip, string ua)
        {
            var t = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)).Replace('+', '-').Replace('/', '_').TrimEnd('=');
            lock (_lock)
            {
                _tokens[t] = new JsonObject { ["created"] = DateTimeOffset.Now.ToUnixTimeSeconds(), ["ip"] = ip, ["ua"] = ua?.Length > 120 ? ua.Substring(0, 120) : ua };
                SaveTokens();
            }
            return t;
        }

        // ---------- 로그인한 기기 목록 (설정 › 연결) ----------
        DateTime _tokSavedAt;
        static string TokId(string t) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(t)))[..10].ToLowerInvariant();
        void SaveTokens() { _tokSavedAt = DateTime.Now; WriteText(Paths.Tokens, JsonSerializer.Serialize(_tokens, J.Pretty)); }
        /// 요청이 올 때마다 마지막 접속 시각 (파일은 5분에 한 번만 씀)
        public void TouchToken(string t, string ip)
        {
            if (string.IsNullOrEmpty(t)) return;
            lock (_lock)
            {
                if (!_tokens.TryGetValue(t, out var o)) return;
                long now = DateTimeOffset.Now.ToUnixTimeSeconds();
                if (now - (o["seen"]?.GetValue<long>() ?? 0) < 20) return;
                o["seen"] = now; o["ip"] = ip;
                if ((DateTime.Now - _tokSavedAt).TotalMinutes >= 5) try { SaveTokens(); } catch { }
            }
        }
        public void SetTokenPush(string t, bool on)
        {
            if (string.IsNullOrEmpty(t)) return;
            lock (_lock) { if (_tokens.TryGetValue(t, out var o)) { o["push"] = on; try { SaveTokens(); } catch { } } }
        }
        /// [{id, name, seen, push, me}] 최근에 쓴 순서
        public JsonArray Devices(string myToken)
        {
            lock (_lock)
            {
                var list = _tokens.Select(kv => new JsonObject
                {
                    ["id"] = TokId(kv.Key), ["name"] = UaName(kv.Value["ua"]?.ToString()),
                    ["seen"] = kv.Value["seen"]?.GetValue<long>() ?? kv.Value["created"]?.GetValue<long>() ?? 0,
                    ["push"] = kv.Value["push"]?.GetValue<bool>() ?? false, ["me"] = kv.Key == myToken,
                }).OrderByDescending(o => o["seen"].GetValue<long>()).ToArray();
                return new JsonArray(list);
            }
        }
        public bool RemoveToken(string id)
        {
            lock (_lock)
            {
                var k = _tokens.Keys.FirstOrDefault(t => TokId(t) == id);
                if (k == null) return false;
                _tokens.Remove(k); SaveTokens(); return true;
            }
        }
        /// 브라우저 정보에서 알아보기 쉬운 이름
        static string UaName(string ua)
        {
            ua ??= "";
            string dev = ua.Contains("iPhone") ? "아이폰" : ua.Contains("iPad") || (ua.Contains("Macintosh") && ua.Contains("Mobile")) ? "아이패드"
                : ua.Contains("Android") ? (ua.Contains("Mobile") ? "안드로이드 폰" : "안드로이드 태블릿") : ua.Contains("Windows") ? "윈도우 PC" : ua.Contains("Mac OS") ? "아이패드/맥" : "기기";
            string br = ua.Contains("SamsungBrowser") ? "삼성 인터넷" : ua.Contains("Edg/") ? "엣지" : ua.Contains("CriOS") || ua.Contains("Chrome/") ? "크롬" : ua.Contains("Firefox") || ua.Contains("FxiOS") ? "파이어폭스" : ua.Contains("Safari") ? "사파리" : "";
            return br == "" ? dev : $"{dev} · {br}";
        }

        public void ClearTokens()
        {
            lock (_lock)
            {
                _tokens.Clear();
                WriteText(Paths.Tokens, "{}");
            }
            TokensCleared?.Invoke();
        }
    }
}
