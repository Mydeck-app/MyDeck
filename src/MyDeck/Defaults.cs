using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace MyDeck
{
    /// 처음 실행할 때의 기본 버튼. 이 PC에 있는 것만 넣음 (pc.ps1, 출력 장치).
    static class Defaults
    {
        public const int Port = 8787;
        public const string Title = "My Deck";
        public const string KeyColor = "#262626";
        public const string Red = "#9b2c2c";
        public const string Blue = "#2c4f7c";

        public static string NewId() => Convert.ToHexString(RandomNumberGenerator.GetBytes(5)).ToLowerInvariant();

        static JsonObject Btn(int pos, string label, string icon, JsonObject action, JsonObject state = null, bool repeat = false)
        {
            var b = new JsonObject
            {
                ["id"] = NewId(), ["pos"] = pos, ["label"] = label, ["icon"] = icon, ["image"] = "", ["color"] = KeyColor, ["action"] = action,
            };
            if (state != null) b["state"] = state;
            if (repeat) b["repeat"] = true;
            return b;
        }

        static JsonObject A(string type, params (string k, JsonNode v)[] kv)
        {
            var o = new JsonObject { ["type"] = type };
            foreach (var (k, v) in kv) o[k] = v;
            return o;
        }

        /// "스피커(2- Razer BlackShark V2 Pro)" -> "Razer BlackShark V2 Pro"
        static string ShortName(string name)
        {
            var m = Regex.Match(name, @"\((?:\d+-\s*)?(.+)\)\s*$");
            var s = m.Success ? m.Groups[1].Value : name;
            return s.Length > 18 ? s.Substring(0, 18) : s;
        }

        public static readonly (string name, string hex)[] LightColors =
            { ("흰색", "#ffffff"), ("빨강", "#ff0000"), ("주황", "#ff6a00"), ("파랑", "#0040ff"), ("보라", "#8000ff") };

        static JsonObject Light(string mode, params (string k, JsonNode v)[] kv)
        {
            var a = A("rgb", kv);
            a["mode"] = mode;
            return a;
        }

        /// '조명' 폴더(id lights)와 그 안의 '프로필' 폴더(id lightprofiles)
        public static void AddLights(JsonArray pages)
        {
            var lb = new JsonArray();
            lb.Add(Btn(1, "색 고르기", "rgb", Light("pick")));
            lb.Add(Btn(2, "끄기", "power", Light("off")));
            lb.Add(Btn(3, "이전 프로필", "prev", Light("prev")));
            lb.Add(Btn(4, "다음 프로필", "next", Light("next")));
            lb.Add(Btn(5, "어둡게", "moon", Light("dark")));
            lb.Add(Btn(6, "프로필", "folder", A("folder", ("page", "lightprofiles"))));
            int q = 7;
            foreach (var (name, hex) in LightColors)
            {
                var b = Btn(q++, name, "bulb", Light("color", ("color", hex)));
                b["color"] = hex;
                lb.Add(b);
            }
            pages.Add(new JsonObject { ["id"] = "lights", ["name"] = "조명", ["folder"] = true, ["parent"] = "main", ["buttons"] = lb });

            // 프로필 폴더는 OpenRGB에 저장된 프로필로 자동으로 채워짐 (이름·순서 그대로)
            pages.Add(new JsonObject { ["id"] = "lightprofiles", ["name"] = "프로필", ["folder"] = true, ["parent"] = "lights", ["auto"] = "rgbProfiles", ["buttons"] = new JsonArray() });
        }

        /// '멀티뷰' 폴더(id multiview): 칸 1~6(누르면 크게 보기, 이름은 그 칸 방송인), 전체 음소거, 채팅 패널, 전체 싱크
        public static void AddMultiview(JsonArray pages)
        {
            // 방송 칸 버튼은 멀티뷰 화면 배치 그대로 자동으로 채워지고(누르면 크게 보기), 아래 버튼들은 그 다음 줄에 놓임
            var mb = new JsonArray();
            mb.Add(Btn(7, "전체 음소거", "volume", A("mv", ("cmd", "muteAll")),
                new JsonObject { ["source"] = "mvAllMuted", ["color"] = Red, ["icon"] = "volume-off", ["label"] = "" }));
            mb.Add(Btn(8, "채팅 패널", "chat", A("mv", ("cmd", "chatPanel")),
                new JsonObject { ["source"] = "mvChat", ["color"] = Blue, ["icon"] = "", ["label"] = "" }));
            mb.Add(Btn(9, "전체 싱크", "refresh", A("mv", ("cmd", "sync"))));
            pages.Add(new JsonObject { ["id"] = "multiview", ["name"] = "멀티뷰", ["folder"] = true, ["parent"] = "main", ["auto"] = "mv", ["buttons"] = mb });
        }

        public static JsonObject Config()
        {
            bool hasPc = Paths.HasPcScript;
            var main = new JsonArray();
            int p = 0;
            if (hasPc)
            {
                main.Add(Btn(p++, "기상", "sun", A("command", ("command", "\"%MYDECK%\\pc.cmd\" wake"), ("wait", true))));
                main.Add(Btn(p++, "취침", "moon", A("command", ("command", "\"%MYDECK%\\pc.cmd\" sleep"), ("wait", true))));
            }
            else
            {
                // 다른 PC: 프로그램 기능으로 기상·취침 (모니터 밝기 + 조명 끄기·되돌리기). 둘 다 없으면 안 만듦
                bool mons = false, rgb = false;
                try { mons = Display.List().Count > 0; } catch { }
                try { rgb = Rgb.Available; } catch { }
                if (mons || rgb)
                {
                    JsonObject Macro(int bright, string rgbMode)
                    {
                        var steps = new JsonArray();
                        if (mons) steps.Add(A("display", ("what", "brightness"), ("monitor", "all"), ("mode", "set"), ("amount", bright)));
                        if (rgb) steps.Add(A("rgb", ("mode", rgbMode)));
                        return A("macro", ("steps", steps));
                    }
                    main.Add(Btn(p++, "기상", "sun", Macro(100, "wake")));
                    main.Add(Btn(p++, "취침", "moon", Macro(0, "sleep")));
                }
            }
            main.Add(Btn(p++, "잠금", "lock", A("system", ("what", "lock"))));
            main.Add(Btn(p++, "모니터 끄기", "monitor-off", A("system", ("what", "monitorOff"))));
            main.Add(Btn(p++, "마이크", "mic", A("mic", ("mode", "toggle")),
                new JsonObject { ["source"] = "micMuted", ["icon"] = "mic-off", ["color"] = Red, ["label"] = "마이크 꺼짐" }));
            main.Add(Btn(p++, "", "volume", A("slider", ("target", "output"), ("step", 2)),
                new JsonObject { ["source"] = "outputMuted", ["icon"] = "volume-off", ["color"] = Red, ["label"] = "음소거" }));
            main.Add(Btn(p++, "볼륨 -", "volume-down", A("volume", ("mode", "down"), ("amount", 2)), repeat: true));
            main.Add(Btn(p++, "볼륨 +", "volume-up", A("volume", ("mode", "up"), ("amount", 2)), repeat: true));
            if (!hasPc)
            {
                main.Add(Btn(p++, "재생", "play", A("hotkey", ("keys", "playpause"))));
                main.Add(Btn(p++, "다음 곡", "next", A("hotkey", ("keys", "nexttrack"))));
            }

            var pages = new JsonArray { new JsonObject { ["id"] = "main", ["name"] = "메인", ["buttons"] = main } };

            // 출력 장치 폴더: 지금 연결된 장치들로
            try
            {
                var devs = Audio.List(false).Where(d => !d.Name.Contains("Virtual", StringComparison.OrdinalIgnoreCase)).Take(10).ToList();
                if (devs.Count > 1)
                {
                    var outs = new JsonArray();
                    int q = 1;
                    foreach (var d in devs)
                    {
                        var lower = d.Name.ToLowerInvariant();
                        var icon = lower.Contains("headset") || lower.Contains("headphone") || lower.Contains("헤드") || lower.Contains("blackshark") ? "headphones"
                                 : lower.Contains("nvidia") || lower.Contains("hdmi") ? "monitor" : "speaker";
                        outs.Add(Btn(q++, ShortName(d.Name), icon, A("audioOut", ("device", d.Name)),
                            new JsonObject { ["source"] = "outputDevice", ["device"] = d.Name, ["color"] = Blue, ["icon"] = "", ["label"] = "" }));
                    }
                    pages.Add(new JsonObject { ["id"] = "audio", ["name"] = "출력 장치", ["folder"] = true, ["parent"] = "main", ["buttons"] = outs });
                    main.Add(Btn(p++, "출력 장치", "headphones", A("folder", ("page", "audio"))));
                }
            }
            catch (Exception e) { Log.Write("기본 출력 장치 목록 실패: " + e.Message); }

            // 모니터 폴더: DDC/CI로 밝기·명암을 바꿀 수 있는 모니터마다 [이름][밝기][명암]
            try
            {
                var mons = Display.List();
                if (mons.Count > 0)
                {
                    var mb = new JsonArray();
                    int q = 1;
                    foreach (var m in mons)
                    {
                        var name = Btn(q++, m.Name, "monitor", A("none"));
                        mb.Add(name);
                        mb.Add(Btn(q++, "밝기", "sun", A("slider", ("target", "brightness"), ("monitor", m.Key), ("step", 5))));
                        mb.Add(Btn(q++, "명암", "contrast", A("slider", ("target", "contrast"), ("monitor", m.Key), ("step", 5))));
                        q = (q + 3) / 4 * 4 + 1;   // 다음 모니터는 다음 줄 근처에서 시작
                    }
                    pages.Add(new JsonObject { ["id"] = "monitors", ["name"] = "모니터", ["folder"] = true, ["parent"] = "main", ["buttons"] = mb });
                    main.Add(Btn(p++, "모니터", "monitor", A("folder", ("page", "monitors"))));
                }
            }
            catch (Exception e) { Log.Write("기본 모니터 목록 실패: " + e.Message); }

            // 조명 폴더: 이 PC에 OpenRGB가 있을 때만 (SDK 서버로 직접 연결)
            try { if (Rgb.Available) { AddLights(pages); main.Add(Btn(p++, "조명", "rgb", A("folder", ("page", "lights")))); } }
            catch (Exception e) { Log.Write("기본 조명 폴더 실패: " + e.Message); }

            // 멀티뷰 폴더: 크롬 확장 My MultiView의 칸 1~6, 전체 음소거, 채팅 패널, 전체 싱크
            AddMultiview(pages);
            main.Add(Btn(p++, "멀티뷰", "grid", A("folder", ("page", "multiview"))));

            return new JsonObject
            {
                ["version"] = 1,
                ["settings"] = new JsonObject
                {
                    ["title"] = Title,
                    ["pin"] = RandomNumberGenerator.GetInt32(0, 1000000).ToString("D6"),   // 공개 주소(밖에서 쓰기)는 6자리 이상이어야 켜짐
                    ["port"] = Port,
                    ["columns"] = 5,
                    ["rows"] = 2,
                    ["keySize"] = 76,
                    ["columnsPhone"] = 3,
                    ["showLabels"] = true,
                    ["popupHotkey"] = "ctrl+alt+d",
                },
                ["pages"] = pages,
            };
        }

        /// 처음 설치: 기본 배치(web\default-layout.json, 기기 종류별 칸 수·배치·효과·불투명도)로 PC·태블릿·폰 버튼판을 채움.
        /// 이 PC에 없는 것은 맞춤: 모니터는 순서대로 이 PC 모니터로, 없는 출력 장치·pc.cmd 버튼은 뺌
        public static bool ApplyLayout(JsonObject cfg)
        {
            try
            {
                var file = System.IO.Path.Combine(Paths.Web, "default-layout.json");
                if (!System.IO.File.Exists(file) || JsonNode.Parse(System.IO.File.ReadAllText(file)) is not JsonObject T) return false;
                var mons = new List<string>(); try { mons = Display.List().Select(m => m.Key).ToList(); } catch { }
                var outs = new List<string>(); try { outs = Audio.List(false).Select(d => d.Name).ToList(); } catch { }
                var monMap = new Dictionary<string, string>();
                bool Keep(JsonObject k)
                {
                    var a = k["action"] as JsonObject;
                    string ty = a.Str("type");
                    if (ty == "command" && a.Str("command").Contains("pc.cmd") && !Paths.HasPcScript) return false;
                    if (ty == "audioOut" && !outs.Any(o => o.Contains(a.Str("device"), StringComparison.OrdinalIgnoreCase))) return false;
                    if (a?["monitor"] is JsonValue mv && mv.TryGetValue(out string m) && m != "all")
                    {
                        if (!monMap.TryGetValue(m, out var to)) monMap[m] = to = monMap.Count < mons.Count ? mons[monMap.Count] : "";
                        if (to == "") return false;
                        a["monitor"] = to;
                    }
                    if (k["keys"] is JsonObject sub) Prune(sub);
                    return true;
                }
                void Prune(JsonObject keys) { foreach (var kv in keys.ToList()) if (kv.Value is not JsonObject kk || !Keep(kk)) keys.Remove(kv.Key); }
                bool any = false;
                foreach (var d in Model.Devices(cfg).GroupBy(d => d.Str("kind")).Select(g => g.First()))
                {
                    if (T[d.Str("kind")] is not JsonObject t || t["profile"] is not JsonObject tp) continue;
                    var p = Model.Profile(cfg, d.Str("profile"));
                    if (p == null) continue;
                    d["cols"] = t.Int("cols", d.Int("cols", 5)); d["rows"] = t.Int("rows", d.Int("rows", 3));
                    if (t["op"] is JsonObject op && op.Count > 0) d["op"] = op.DeepClone();
                    if (tp["decor"] is JsonObject dc) p["decor"] = dc.DeepClone();
                    var pages = (JsonArray)tp["pages"].DeepClone();
                    foreach (var pg in pages.OfType<JsonObject>()) if (pg["keys"] is JsonObject ks) Prune(ks);
                    p["pages"] = pages;
                    if (tp["pinned"] is JsonObject pin) { var pc = (JsonObject)pin.DeepClone(); Prune(pc); p["pinned"] = pc; }
                    any = true;
                }
                if (any) Log.Write("기본 배치로 채움");
                return any;
            }
            catch (Exception e) { Log.Write("기본 배치 실패: " + e.Message); return false; }
        }
    }
}
