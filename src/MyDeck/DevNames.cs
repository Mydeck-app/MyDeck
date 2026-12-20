using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace MyDeck
{
    /// 소리 장치의 짧은 이름. 회사 이름만 빼고("Razer BlackShark V2 Pro" → "BlackShark V2 Pro"), 메인보드 소리 칩은 "스피커"·"마이크",
    /// 같은 이름이 함께 연결돼 있으면 두 번째부터 "(2)". 웹은 여기서 만든 표(state.devNames)를 그대로 씀
    static class DevNames
    {
        static readonly Regex Full = new(@"^(.*?)\s*\((?:(\d+)-\s*)?(.+)\)\s*$");
        static readonly Dictionary<string, string> Kinds = new(StringComparer.OrdinalIgnoreCase)
        {
            ["스피커"] = "스피커", ["Speakers"] = "스피커", ["Speaker"] = "스피커", ["마이크"] = "마이크", ["Microphone"] = "마이크",
            ["헤드폰"] = "헤드폰", ["Headphones"] = "헤드폰", ["헤드셋"] = "헤드셋", ["Headset"] = "헤드셋", ["Headset Earphone"] = "헤드셋", ["Headset Microphone"] = "마이크",
            ["이어폰"] = "이어폰", ["Earphones"] = "이어폰", ["라인"] = "라인", ["Line"] = "라인", ["디지털 오디오"] = "디지털 오디오", ["Digital Audio"] = "디지털 오디오",
            ["마이크 배열"] = "마이크", ["Microphone Array"] = "마이크",
        };
        // 메인보드 · 노트북 소리 칩: 제품명이 아니라서 이름으로 뜻이 없음
        static readonly Regex Chip = new(@"^(Realtek|Conexant|Synaptics|SoundMAX|IDT |VIA |Cirrus Logic|High Definition Audio|Intel.{0,5} Smart Sound)", RegexOptions.IgnoreCase);
        static readonly Regex Maker = new(@"^(Razer|HyperX|Sony|Logitech G|Logitech|SteelSeries|Corsair|ASUS|Samsung|Bose|JBL|Sennheiser|Audio-Technica|FiiO|Creative|Apple|Beats|Jabra|Plantronics|Poly|EPOS|Turtle Beach|ASTRO|Shure|Focusrite|Elgato|RODE|RØDE|beyerdynamic|AKG|Marshall|Anker|Soundcore|MOONDROP|iFi|Topping|Edifier|Britz|QCY|Xiaomi|Cooler Master|MSI|ROCCAT|FIFINE|Audeze|Harman Kardon|Behringer|Yamaha|PreSonus)\s+(?=\S)", RegexOptions.IgnoreCase);
        // 회사 이름을 빼고 이런 말만 남으면 뜻이 없음 → 원래 이름
        static readonly HashSet<string> Plain = new(StringComparer.OrdinalIgnoreCase)
        {
            "USB", "Audio", "Device", "Headset", "Headsets", "Headphone", "Headphones", "Earphones", "Speaker", "Speakers", "Microphone", "Mic", "Wireless", "Gaming", "Stereo",
            "Sound", "Card", "DAC", "Digital", "Controller", "Receiver", "Adapter", "HD", "High", "Definition", "Hands-Free", "AG", "Bluetooth", "7.1", "2.0", "5.1",
        };

        /// 번호 없는 짧은 이름
        public static string Short(string name, bool capture)
        {
            name = (name ?? "").Trim();
            if (name == "") return "";
            var m = Full.Match(name);
            string head = m.Success ? m.Groups[1].Value.Trim() : "", product = m.Success ? m.Groups[3].Value.Trim() : name;
            bool plainHead = head == "" || Kinds.ContainsKey(head);
            if (!plainHead) return head;   // 윈도우에서 이름을 바꾼 장치 · "스테레오 믹스"처럼 이미 짧은 이름
            if (Chip.IsMatch(product)) return head != "" ? Kinds[head] : capture ? "마이크" : "스피커";
            var rest = Maker.Replace(product, "", 1);
            var words = rest.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            return rest == product || !rest.Any(char.IsLetter) || words.All(Plain.Contains) ? product : rest;
        }

        /// 연결된 장치마다 화면에 쓸 이름 (id → 이름). 같은 이름은 윈도우 번호 순서로 (2), (3)
        public static Dictionary<string, string> Table(IEnumerable<Audio.Device> list, bool capture)
        {
            var r = new Dictionary<string, string>();
            foreach (var g in list.GroupBy(d => Short(d.Name, capture), StringComparer.OrdinalIgnoreCase))
            {
                int i = 0;
                foreach (var d in g.OrderBy(d => Full.Match(d.Name) is { Success: true } m && int.TryParse(m.Groups[2].Value, out var n) ? n : 1))
                    r[d.Id] = ++i == 1 ? g.Key : $"{g.Key} ({i})";
            }
            return r;
        }

        /// 버튼에 적힌 장치(고유 번호 · 전체 이름 · 이름 일부)가 가리키는 연결된 장치. 누를 때와 표시할 때 같은 장치를 고르게 한곳에서
        public static Audio.Device Find(IEnumerable<Audio.Device> list, string key)
        {
            key = (key ?? "").Trim();
            if (key == "") return null;
            return list.FirstOrDefault(x => x.Id == key)
                ?? list.FirstOrDefault(x => x.Name.Equals(key, StringComparison.OrdinalIgnoreCase))
                ?? list.FirstOrDefault(x => x.Name.IndexOf(key, StringComparison.OrdinalIgnoreCase) >= 0);
        }

        /// 웹 · PC 버튼판이 쓰는 표: 연결된 장치 이름과 버튼에 적힌 장치 글자 → 짧은 이름
        public static JsonObject Map(List<Audio.Device> list, bool capture, IEnumerable<string> used)
        {
            var t = Table(list, capture);
            var o = new JsonObject();
            foreach (var d in list) { o[d.Id] = t[d.Id]; if (!o.ContainsKey(d.Name)) o[d.Name] = t[d.Id]; }
            foreach (var u in used.Where(x => !string.IsNullOrWhiteSpace(x)).Distinct())
                if (!o.ContainsKey(u)) o[u] = Find(list, u) is { } d ? t[d.Id] : Short(u, capture);
            return o;
        }

        /// 지금 화면에 쓸 이름
        public static string Of(string name, bool capture) =>
            string.IsNullOrEmpty(name) ? "" : State.Current["devNames"]?[capture ? "in" : "out"]?[name]?.GetValue<string>() ?? Short(name, capture);
        public static string Current(bool capture) => Of(State.Current.Str(capture ? "inputId" : "outputId") is var id && id != "" ? id : State.Current.Str(capture ? "input" : "output"), capture);

        /// 예전에 장치 버튼을 만들 때 붙이던 이름 (괄호 안, 18자까지)
        public static string Old(string name)
        {
            var m = Regex.Match(name ?? "", @"\((?:\d+-\s*)?(.+)\)\s*$");
            var s = m.Success ? m.Groups[1].Value : name ?? "";
            return s.Length > 18 ? s[..18] : s;
        }
        /// 장치 버튼 이름이 장치 이름 그대로면 짧게. 직접 적은 이름은 그대로
        public static string Label(string label, JsonNode a)
        {
            var dev = a.Str("device");
            if (label == "" || dev == "" || a.Str("type") is not ("audioOut" or "audioIn")) return label;
            return label == dev || label == Old(dev) ? Of(dev, a.Str("type") == "audioIn") : label;
        }
    }
}
