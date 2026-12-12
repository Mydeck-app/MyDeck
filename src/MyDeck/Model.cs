using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Nodes;

namespace MyDeck
{
    /// 정품식 구조: 기기 → 프로필 → 페이지(최대 10) → 키.  폴더는 키 안에 keys를 품음.
    ///  devices:  [{ id, name, kind: virtual|phone|tablet, cols, rows, profile, vsd:{...} }]
    ///  profiles: [{ id, name, device, apps:[], pages:[{ id, keys:{"칸":키}, background }], pinned:{"칸":키} }]
    /// 키의 칸 번호는 그 기기 격자 안의 위치(0부터). 폴더 안 0번 칸은 '뒤로' 자리.
    static class Model
    {
        public const int MaxPages = 10;

        public static IEnumerable<JsonObject> Devices(JsonObject cfg) => cfg.Objs("devices");
        public static JsonObject Device(JsonObject cfg, string id) => Devices(cfg).FirstOrDefault(d => d.Str("id") == id);
        public static IEnumerable<JsonObject> Profiles(JsonObject cfg, string device = null) =>
            cfg.Objs("profiles").Where(p => device == null || p.Str("device") == device);
        public static JsonObject Profile(JsonObject cfg, string id) => cfg.Objs("profiles").FirstOrDefault(p => p.Str("id") == id);
        public static int Capacity(JsonObject dev) => Math.Max(1, dev.Int("cols", 5) * dev.Int("rows", 3));

        /// 키 맵(keys: {"3": 키})에서 칸 번호 순서로
        public static IEnumerable<(int pos, JsonObject key)> Keys(JsonNode container)
        {
            if (container?["keys"] is not JsonObject m) yield break;
            foreach (var kv in m.OrderBy(kv => int.TryParse(kv.Key, out var n) ? n : 9999))
                if (int.TryParse(kv.Key, out var p) && kv.Value is JsonObject k) yield return (p, k);
        }

        /// 모든 키 (폴더 안까지): (키, 그 키가 들어 있는 프로필)
        public static IEnumerable<(JsonObject key, JsonObject profile)> AllKeys(JsonObject cfg)
        {
            foreach (var prof in cfg.Objs("profiles"))
            {
                foreach (var page in prof.Objs("pages"))
                    foreach (var k in Walk(page)) yield return (k, prof);
                if (prof["pinned"] is JsonObject pinned)
                    foreach (var kv in pinned)
                        if (kv.Value is JsonObject pk) { yield return (pk, prof); foreach (var k in Walk(pk)) yield return (k, prof); }
            }
        }

        static IEnumerable<JsonObject> Walk(JsonNode container)
        {
            foreach (var (_, k) in Keys(container))
            {
                yield return k;
                foreach (var sub in Walk(k)) yield return sub;
            }
        }

        public static JsonObject FindKey(JsonObject cfg, string id) =>
            string.IsNullOrEmpty(id) ? null : AllKeys(cfg).Select(x => x.key).FirstOrDefault(k => k.Str("id") == id);

        public static bool IsFolderKey(JsonNode k) => k?["action"].Str("type") == "folder";

        /// 예전엔 그림을 넣으면 그 버튼에 불투명도 40%가 따로 박혀서, 버튼판 '그림 불투명도'를 100으로 해도 흐렸음.
        /// 한 번만: 자동으로 들어간 40% 를 100% 로 (흐리기는 버튼판 설정 하나로)
        static bool ImgOpacity100(JsonObject cfg)
        {
            if (cfg["settings"] is not JsonObject s) cfg["settings"] = s = new JsonObject();
            if (s.Bool("imgOp100")) return false;
            void Walk(JsonNode n)
            {
                if (n is JsonObject o)
                {
                    if (o.Str("image") != "" && o["imageOpacity"] is JsonValue v && v.TryGetValue<int>(out var x) && x == 40) o["imageOpacity"] = 100;
                    foreach (var kv in o.ToList()) if (kv.Value != null) Walk(kv.Value);
                }
                else if (n is JsonArray a) foreach (var c in a.ToList()) if (c != null) Walk(c);
            }
            Walk(cfg);
            if (s["imageOpacity"] is JsonValue sv && sv.TryGetValue<int>(out var y) && y == 40) s["imageOpacity"] = 100;
            s["imgOp100"] = true;
            return true;
        }

        // ---------------- 정리 ----------------
        /// 빠진 값 채우기: 기기 3개(PC, 태블릿, 휴대폰), 기기마다 프로필 1개 이상, 프로필마다 페이지 1개 이상, 키 id
        public static bool Normalize(JsonObject cfg)
        {
            bool changed = false;
            if (cfg["pages"] is JsonArray) { Migrate1(cfg); changed = true; }
            if (ImgOpacity100(cfg)) changed = true;
            if (cfg["devices"] is not JsonArray) { cfg["devices"] = new JsonArray(); changed = true; }
            if (cfg["profiles"] is not JsonArray) { cfg["profiles"] = new JsonArray(); changed = true; }
            var devs = (JsonArray)cfg["devices"];
            if (!devs.OfType<JsonObject>().Any(d => d.Str("kind") == "virtual")) { devs.Add(NewDevice("pc", "PC", "virtual", 5, 3)); changed = true; }
            if (!devs.OfType<JsonObject>().Any(d => d.Str("kind") == "tablet")) { devs.Add(NewDevice("tablet", "태블릿", "tablet", 5, 3)); changed = true; }
            if (!devs.OfType<JsonObject>().Any(d => d.Str("kind") == "phone")) { devs.Add(NewDevice("phone", "휴대폰", "phone", 3, 5)); changed = true; }
            var profs = (JsonArray)cfg["profiles"];
            foreach (var d in devs.OfType<JsonObject>())
            {
                d["cols"] = Math.Clamp(d.Int("cols", 5), 1, 12);
                d["rows"] = Math.Clamp(d.Int("rows", 3), 1, 12);
                if (d.Str("kind") == "virtual" && d["vsd"] is not JsonObject) { d["vsd"] = DefaultVsd(); changed = true; }
                var mine = profs.OfType<JsonObject>().Where(p => p.Str("device") == d.Str("id")).ToList();
                if (mine.Count == 0)
                {
                    var p = NewProfile(d.Str("id"), "기본");
                    profs.Add(p); mine.Add(p); changed = true;
                }
                if (Profile(cfg, d.Str("profile")) == null || Profile(cfg, d.Str("profile")).Str("device") != d.Str("id"))
                { d["profile"] = mine[0].Str("id"); changed = true; }
            }
            if (Sets(cfg, profs, devs.OfType<JsonObject>().ToList())) changed = true;
            var ids = new HashSet<string>();
            foreach (var p in profs.OfType<JsonObject>())
            {
                if (p["pages"] is not JsonArray pages || pages.Count == 0) { p["pages"] = new JsonArray { NewPage() }; changed = true; }
                if (p["pinned"] is not JsonObject) { p["pinned"] = new JsonObject(); changed = true; }
                if (p["apps"] is not JsonArray) { p["apps"] = new JsonArray(); changed = true; }
                foreach (var pg in p.Objs("pages"))
                {
                    if (string.IsNullOrEmpty(pg.Str("id"))) { pg["id"] = "pg" + Defaults.NewId(); changed = true; }
                    if (pg["keys"] is not JsonObject) { pg["keys"] = new JsonObject(); changed = true; }
                }
            }
            foreach (var (k, _) in AllKeys(cfg))
            {
                var id = k.Str("id");
                if (string.IsNullOrEmpty(id) || !ids.Add(id)) { k["id"] = Defaults.NewId(); ids.Add(k.Str("id")); changed = true; }
                if (IsFolderKey(k) && k["keys"] is not JsonObject) { k["keys"] = new JsonObject(); changed = true; }
            }
            // 이름 속 {volume}% 같은 표시는 이제 자동이라 지움 (다른 {…}가 같이 있으면 그대로 둠)
            foreach (var k in AllKeys(cfg).Select(x => x.key).Concat(DrawerAll(cfg)))
                if (StripAuto(k)) changed = true;
            // PIN은 6자리 고정 (예전 7~8자리·잘못된 값은 새 6자리로)
            if (cfg["settings"] is not JsonObject stObj) { cfg["settings"] = stObj = new JsonObject(); changed = true; }
            var curPin = stObj.Str("pin");
            if (!System.Text.RegularExpressions.Regex.IsMatch(curPin, @"^\d{6}$"))
            {
                stObj["pin"] = System.Security.Cryptography.RandomNumberGenerator.GetInt32(0, 1000000).ToString("D6");
                changed = true;
            }
            // 기능 없는 빈 이미지 버튼 정리 (action=none, logic 없음, 숨겨진 라벨 또는 빈 라벨)
            bool HasAnyAction(JsonObject k) => k["action"].Str("type", "none") != "none"
                || k["logic"]?["double"].Str("type", "none") != "none"
                || k["logic"]?["hold"].Str("type", "none") != "none";
            foreach (var p in profs.OfType<JsonObject>())
            {
                void CleanEmpty(JsonNode container)
                {
                    if (container?["keys"] is not JsonObject km) return;
                    foreach (var kv in km.ToList())
                    {
                        if (kv.Value is not JsonObject ko) continue;
                        if (!HasAnyAction(ko) && ko.Str("image") != "" && (ko.Bool("hideLabel") || ko.Str("label") == ""))
                        {
                            km.Remove(kv.Key);
                            changed = true;
                        }
                        else if (IsFolderKey(ko)) CleanEmpty(ko);
                    }
                }
                foreach (var pg in p.Objs("pages")) CleanEmpty(pg);
                if (p["pinned"] is JsonObject pinMap)
                {
                    foreach (var kv in pinMap.ToList())
                    {
                        if (kv.Value is JsonObject ko && !HasAnyAction(ko) && ko.Str("image") != "" && (ko.Bool("hideLabel") || ko.Str("label") == ""))
                        {
                            pinMap.Remove(kv.Key);
                            changed = true;
                        }
                    }
                }
            }
            cfg["schema"] = 2;
            return changed;
        }

        static IEnumerable<JsonObject> DrawerAll(JsonObject cfg)
        {
            foreach (var d in cfg.Objs("drawer")) { yield return d; foreach (var k in Walk(d)) yield return k; }
        }

        static bool StripAuto(JsonObject k)
        {
            var lb = k.Str("label");
            if (!lb.Contains('{')) return false;
            var a = k["action"];
            var type = a.Str("type");
            var toks = new List<string>();
            if (type == "slider")
            {
                var t = Labels.Tok(a.Str("target"));
                if (t == null) return false;
                toks.Add(t + "%"); toks.Add(t);
                if (a.Str("target") == "mvTile") toks.Add("{mvname}");
            }
            else if (type == "pageIndicator") toks.Add("{page}");
            else if (type == "mv" && Labels.MvSlotCmds.Contains(a.Str("cmd"))) toks.Add("{mvname}");
            else if (type == "rgb" && a.Str("mode") == "now") toks.Add("{rgbnow}");
            else return false;
            var s = lb;
            foreach (var t in toks) s = s.Replace(t, "");
            s = System.Text.RegularExpressions.Regex.Replace(s, @"\s+", " ").Trim();
            if (s.Contains('{') || s == lb) return false;
            k["label"] = s;
            return true;
        }

        /// 프로필 묶음: 버튼판(기기별 프로필)마다 set = 묶음 id. 같은 묶음 = 한 프로필(PC·태블릿·폰 버튼판).
        /// 프로필을 바꾸면 모든 기기가 같은 묶음의 버튼판으로 바뀜 (Profiles.Set)
        public static bool Sets(JsonObject cfg, JsonArray profs, List<JsonObject> devs)
        {
            bool changed = false;
            if (cfg["settings"] is not JsonObject s) cfg["settings"] = s = new JsonObject();
            var all = profs.OfType<JsonObject>().ToList();
            // 묶음 없는 버튼판: 같은 이름인데 이 기기 버튼판이 아직 없는 묶음에 넣음, 없으면 새 묶음
            foreach (var p in all.Where(p => p.Str("set") == ""))
            {
                var same = all.Where(x => x.Str("set") != "" && x.Str("name") == p.Str("name")).GroupBy(x => x.Str("set"))
                    .FirstOrDefault(g => !g.Any(x => x.Str("device") == p.Str("device")));
                p["set"] = same?.Key ?? "st" + Defaults.NewId();
                changed = true;
            }
            // 처음 한 번: 묶음마다 PC·태블릿·폰 버튼판이 다 있게 (없는 건 빈 기본 버튼판)
            if (!s.Bool("sets1"))
            {
                var bases = new[] { "virtual", "tablet", "phone" }.Select(k => devs.FirstOrDefault(d => d.Str("kind") == k)).Where(d => d != null).ToList();
                foreach (var g in all.GroupBy(p => p.Str("set")).ToList())
                    foreach (var d in bases)
                        if (!g.Any(p => p.Str("device") == d.Str("id")))
                        {
                            var np = NewProfile(d.Str("id"), g.First().Str("name"));
                            np["set"] = g.Key;
                            profs.Add(np);
                        }
                s["sets1"] = true;
                changed = true;
                Log.Write("프로필을 PC·태블릿·폰 묶음으로 옮김");
            }
            return changed;
        }

        public static JsonObject DefaultVsd() => new JsonObject
        {
            ["mode"] = "docked", ["hotkey"] = "ctrl+alt+d", ["autoHide"] = false, ["hideEmpty"] = false,
            ["keySize"] = 76, ["opacity"] = 100, ["frame"] = "#2a2a2a",
        };

        public static JsonObject NewDevice(string id, string name, string kind, int cols, int rows)
        {
            var d = new JsonObject { ["id"] = id, ["name"] = name, ["kind"] = kind, ["cols"] = cols, ["rows"] = rows, ["profile"] = "" };
            if (kind == "virtual") d["vsd"] = DefaultVsd();
            return d;
        }

        public static JsonObject NewProfile(string device, string name) => new JsonObject
        {
            ["id"] = "pf" + Defaults.NewId(), ["name"] = name, ["device"] = device, ["apps"] = new JsonArray(),
            ["pages"] = new JsonArray { NewPage() }, ["pinned"] = new JsonObject(),
        };

        public static JsonObject NewPage() => new JsonObject { ["id"] = "pg" + Defaults.NewId(), ["keys"] = new JsonObject(), ["background"] = "" };

        // ---------------- 예전 구조(버튼 공유 + 기기별 칸 번호)에서 옮기기 ----------------
        static readonly string[] DropFields = { "pos", "posTab", "posPhone" };

        static void Migrate1(JsonObject cfg)
        {
            var s = cfg["settings"] as JsonObject ?? new JsonObject();
            var oldPages = cfg.Objs("pages").Select(p => (JsonObject)p.DeepClone()).ToList();
            JsonObject OldPage(string id) => oldPages.FirstOrDefault(p => p.Str("id") == id);

            var devs = new JsonArray();
            var pc = NewDevice("pc", "PC", "virtual", s.Int("pcCols", 5), s.Int("pcRows", 3));
            var vsd = (JsonObject)pc["vsd"];
            vsd["hotkey"] = s.Str("popupHotkey", "ctrl+alt+d");
            vsd["keySize"] = s.Int("keySize", 76);
            devs.Add(pc);
            devs.Add(NewDevice("tablet", "태블릿", "tablet", s.Int("tabCols", 5), s.Int("tabRows", 3)));
            devs.Add(NewDevice("phone", "휴대폰", "phone", s.Int("phoneCols", 3), s.Int("phoneRows", 5)));

            var profs = new JsonArray();
            foreach (var d in devs.OfType<JsonObject>())
            {
                string devId = d.Str("id"), field = devId == "pc" ? "pos" : devId == "tablet" ? "posTab" : "posPhone";
                string suffix = devId == "pc" ? "" : "_" + devId;
                int cap = Capacity(d);
                var prof = NewProfile(devId, "기본");
                var pages = new JsonArray();

                // 폴더 페이지 → 폴더 키 안의 keys
                JsonObject ConvertKey(JsonObject b, HashSet<string> seen)
                {
                    var k = (JsonObject)b.DeepClone();
                    foreach (var f in DropFields) k.Remove(f);
                    k["id"] = b.Str("id") + suffix;
                    var a = k["action"];
                    string target = a.Str("page");
                    var tp = target != "" ? OldPage(target) : null;
                    if ((a.Str("type") == "folder" || a.Str("type") == "page") && tp != null && tp.Bool("folder") && seen.Add(target))
                    {
                        k["action"] = new JsonObject { ["type"] = "folder" };
                        if (tp.Str("auto") != "") k["auto"] = tp.Str("auto");
                        var inner = new JsonObject();
                        int next = 1;
                        foreach (var fb in tp.Objs("buttons").OrderBy(x => x.Int(field, x.Int("pos", 0))))
                        {
                            int p = fb.Int(field, fb.Int("pos", -1));
                            if (p < 1 || inner.ContainsKey(p.ToString()) || p >= cap) { while (inner.ContainsKey(next.ToString())) next++; p = next; }
                            inner[p.ToString()] = ConvertKey(fb, seen);
                        }
                        k["keys"] = inner;
                    }
                    else if (a.Str("type") == "page" && tp != null)
                    {
                        int idx = oldPages.Where(p => !p.Bool("folder")).ToList().FindIndex(p => p.Str("id") == target);
                        k["action"] = new JsonObject { ["type"] = "nav", ["to"] = "page", ["page"] = Math.Max(0, idx) };
                    }
                    return k;
                }

                foreach (var op in oldPages.Where(p => !p.Bool("folder")))
                {
                    var list = op.Objs("buttons").Select(b => (pos: b.Int(field, b.Int("pos", 0)), b)).OrderBy(x => x.pos).ToList();
                    if (list.Count == 0 && pages.Count > 0) continue;   // 빈 페이지는 버림 (첫 페이지는 남김)
                    int max = list.Count == 0 ? -1 : list.Max(x => x.pos);
                    if (max < cap)
                    {
                        var pg = NewPage();
                        foreach (var (pos, b) in list) ((JsonObject)pg["keys"])[pos.ToString()] = ConvertKey(b, new HashSet<string>());
                        pages.Add(pg);
                    }
                    else
                    {
                        // 넘치면 여러 페이지로 나눔 (페이지는 넘기기·점으로 이동, 이전/다음 키는 안 만듦)
                        int per = Math.Max(1, cap);
                        int count = Math.Min(MaxPages, max / per + 1);
                        var made = Enumerable.Range(0, count).Select(_ => NewPage()).ToList();
                        foreach (var (pos, b) in list)
                        {
                            int pi = Math.Min(count - 1, pos / per), slot = pos % per;
                            var keys = (JsonObject)made[pi]["keys"];
                            while (keys.ContainsKey(slot.ToString()) && slot < per - 1) slot++;
                            keys[slot.ToString()] = ConvertKey(b, new HashSet<string>());
                        }
                        for (int i = 0; i < count; i++)
                        {
                            pages.Add(made[i]);
                        }
                    }
                }
                if (pages.Count == 0) pages.Add(NewPage());
                prof["pages"] = pages;
                profs.Add(prof);
                d["profile"] = prof.Str("id");
            }

            cfg["devices"] = devs;
            cfg["profiles"] = profs;
            cfg.Remove("pages");
            foreach (var k in new[] { "pcCols", "pcRows", "tabCols", "tabRows", "phoneCols", "phoneRows", "columns", "rows", "keySize", "columnsPhone", "popupHotkey" })
                s.Remove(k);
            Log.Write("설정을 정품식 구조(기기별 프로필)로 옮김");
        }
    }
}
