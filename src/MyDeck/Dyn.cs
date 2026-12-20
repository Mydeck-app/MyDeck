using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Nodes;

namespace MyDeck
{
    /// 자동으로 채워지는 폴더 (페이지의 "auto")
    ///  - "mv": 멀티뷰에 지금 열린 방송을 멀티뷰 화면 배치 그대로 버튼으로 (누르면 크게 보기)
    ///  - "rgbProfiles": OpenRGB에 저장된 조명 프로필을 이름·순서 그대로 버튼으로
    /// 만들어진 버튼 id는 "__"로 시작. 그 폴더에 직접 넣은 버튼은 만들어진 버튼 다음 줄부터 놓임.
    static class Dyn
    {
        /// 상태(State.Current["dyn"])에 넣을 내용: { 폴더키id: { cols, rows, items:[버튼 + r, c] } }
        public static JsonObject Compute(JsonObject cfg)
        {
            var res = new JsonObject();
            JsonObject mv = null, rgb = null;
            foreach (var (k, _) in Model.AllKeys(cfg))
            {
                var auto = k.Str("auto");
                if (auto == "mv") res[k.Str("id")] = (mv ??= MvItems()).DeepClone();
                else if (auto == "rgbProfiles") res[k.Str("id")] = (rgb ??= RgbItems()).DeepClone();
            }
            return res;
        }

        static JsonObject Item(string id, string label, string icon, string color, JsonObject action, JsonObject state = null, int r = -1, int c = -1)
        {
            var b = new JsonObject { ["id"] = id, ["label"] = label, ["icon"] = icon, ["image"] = "", ["color"] = color, ["action"] = action, ["r"] = r, ["c"] = c };
            if (state != null) b["state"] = state;
            return b;
        }

        static JsonObject MvItems()
        {
            var s = Mv.Current();
            var items = new JsonArray();
            if (s == null)
            {
                items.Add(Item("__mvoff", "멀티뷰 꺼짐", "monitor-off", "#1c1c1c", new JsonObject { ["type"] = "none" }));
                return new JsonObject { ["cols"] = 0, ["rows"] = 0, ["items"] = items };
            }
            foreach (var t in s.Objs("tiles"))
            {
                int slot = t.Int("slot");
                var name = t.Str("name").Trim();
                bool off = t.Str("live") == "CLOSE";
                var it = Item("__mv" + slot, name != "" ? name : $"{slot}번 칸", off ? "moon" : "", off ? "#1c1c1c" : Defaults.KeyColor,
                    new JsonObject { ["type"] = "mv", ["cmd"] = "focus", ["slot"] = slot },
                    new JsonObject { ["source"] = "mvFocus", ["color"] = "#2f6b4f", ["icon"] = "", ["label"] = "" },
                    t.Bool("parked") ? -1 : t.Int("r", -1), t.Bool("parked") ? -1 : t.Int("c", -1));
                // 켜진 방송: 누르면 크게 보기, 위아래로 끌면 그 방송 볼륨
                if (!off && !t.Bool("parked") && t.Int("vol", -1) >= 0) it["drag"] = new JsonObject { ["type"] = "slider", ["target"] = "mvTile", ["slot"] = slot };
                // 뒤에 스트리머 그림. 꺼진 방송은 흐리게 깔고 달 모양을 위에
                if (MvPic.Get(t.Str("img")) is { Length: > 0 } pic) { it["image"] = pic; it["imageFit"] = "cover"; it["over"] = off; }
                items.Add(it);
            }
            return new JsonObject { ["cols"] = s.Int("cols"), ["rows"] = s.Int("rows"), ["items"] = items };
        }

        static JsonObject RgbItems()
        {
            var items = new JsonArray();
            foreach (var n in Rgb.ProfilesCached())
                items.Add(Item("__rgb_" + n, n, "", Defaults.KeyColor,
                    new JsonObject { ["type"] = "rgb", ["mode"] = "profile", ["profile"] = n, ["dark"] = false }));
            return new JsonObject { ["cols"] = 0, ["rows"] = 0, ["items"] = items };
        }

        /// 만들어진 버튼 찾기 (누를 때)
        public static JsonObject Find(string folderId, string id)
        {
            if (string.IsNullOrEmpty(id) || !id.StartsWith("__")) return null;
            var dyn = State.Current["dyn"] as JsonObject;
            if (dyn == null) return null;
            var lists = !string.IsNullOrEmpty(folderId) && dyn[folderId] != null ? new[] { dyn[folderId] } : dyn.Select(kv => kv.Value).ToArray();
            foreach (var l in lists)
            {
                var b = (l?["items"] as JsonArray)?.OfType<JsonObject>().FirstOrDefault(x => x.Str("id") == id);
                if (b != null) return (JsonObject)b.DeepClone();
            }
            return null;
        }

        /// 자동 폴더 화면에 놓을 버튼 목록 (pos 매김). cols: 그 화면 한 줄의 칸 수. 0번 칸은 '뒤로'.
        /// 멀티뷰 배치가 한 줄에 들어가면 같은 모양으로(1번 칸부터), 아니면 차례로. 직접 넣은 키는 다음 줄부터.
        public static List<JsonObject> Place(JsonObject folderKey, JsonNode dyn, int cols)
        {
            cols = Math.Max(1, cols);
            var res = new List<JsonObject>();
            var used = new HashSet<int> { 0 };
            var items = (dyn?["items"] as JsonArray)?.OfType<JsonObject>().Select(x => (JsonObject)x.DeepClone()).ToList() ?? new List<JsonObject>();
            // 폴더에 입혀 둔 꾸미기(효과·투명도 등)를 자동 버튼에도
            if (folderKey["decor"] is JsonObject decor)
                foreach (var it in items)
                    foreach (var kv in decor) it[kv.Key] = kv.Value?.DeepClone();
            var own = Model.Keys(folderKey).Select(x => (JsonObject)x.key.DeepClone()).ToList();
            // 옮겨 둔 버튼은 기억한 자리(place)에 먼저
            if (folderKey["place"] is JsonObject fixedAt)
                foreach (var b in items.Concat(own))
                {
                    int fp = fixedAt.Int(b.Str("id"), -1);
                    if (fp >= 1 && used.Add(fp)) { b["pos"] = fp; res.Add(b); }
                }
            int gc = dyn.Int("cols", 0);
            int next = 1;
            bool grid = gc > 0 && gc <= cols - 1 && items.Any(x => x.Int("r", -1) >= 0 && !res.Contains(x));
            if (grid)
            {
                int maxRow = -1;
                foreach (var b in items.Where(x => x.Int("r", -1) >= 0 && !res.Contains(x)).ToList())
                {
                    int pos = b.Int("r") * cols + 1 + b.Int("c");
                    if (!used.Add(pos)) continue;
                    b["pos"] = pos; res.Add(b);
                    maxRow = Math.Max(maxRow, b.Int("r"));
                }
                next = (maxRow + 1) * cols + 1;
            }
            int Take() { while (used.Contains(next)) next++; used.Add(next); return next++; }
            foreach (var b in items.Where(x => !res.Contains(x))) { b["pos"] = Take(); res.Add(b); }
            // 직접 넣은 버튼: 새 줄(1번째 칸)부터
            if (res.Count > 0 && cols > 1) { int row = (next - 1) / cols + ((next - 1) % cols == 0 ? 0 : 1); next = Math.Max(next, row * cols + 1); }
            foreach (var c in own)
            {
                if (res.Contains(c)) continue;
                c["pos"] = Take(); res.Add(c);
            }
            foreach (var b in res) { b.Remove("r"); b.Remove("c"); }
            return res;
        }
    }
}
