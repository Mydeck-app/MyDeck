using System;
using System.Collections.Concurrent;
using System.Linq;
using System.Text.Json.Nodes;

namespace MyDeck
{
    /// 멀티뷰(크롬 확장 My MultiView) 연동.
    /// 확장의 멀티뷰 화면이 /api/mv/events 로 연결해 명령을 받고, 칸 상태가 바뀌면 /api/mv/state 로 알려 줌.
    /// 상태 모양: { tiles:[{slot,name,live,muted,chat}], focus:칸번호|0, solo:칸번호|0, allMuted, chatOpen }
    static class Mv
    {
        static readonly ConcurrentDictionary<Guid, BlockingCollection<string>> Subs = new();
        static JsonObject _snap;
        static readonly object L = new();

        public static bool Connected => !Subs.IsEmpty;

        public static Guid Subscribe(BlockingCollection<string> q)
        {
            var id = Guid.NewGuid();
            Subs[id] = q;
            Log.Quiet("mv", "멀티뷰 연결됨");
            State.Poke();
            return id;
        }

        public static void Unsubscribe(Guid id)
        {
            if (!Subs.TryRemove(id, out _)) return;   // 이미 Drop으로 빠짐
            if (Subs.IsEmpty) { lock (L) _snap = null; Log.Write("멀티뷰 연결 끊김"); }
            State.Poke();
        }

        /// 멀티뷰가 스스로 끊을 때 (연동 끔, 탭 닫기) 바로 연결 목록에서 뺌. 그 연결의 대기 줄을 닫으면 SSE 응답도 끝남
        public static void Drop(string id)
        {
            if (!Guid.TryParse(id, out var g) || !Subs.TryRemove(g, out var q)) return;
            try { q.CompleteAdding(); } catch { }
            if (Subs.IsEmpty) { lock (L) _snap = null; Log.Write("멀티뷰 연결 끊김 (멀티뷰가 끊음)"); }
            State.Poke();
        }

        public static void SetState(JsonObject s)
        {
            lock (L) _snap = s;
            State.Poke();
        }

        /// 연결돼 있을 때만 최근 상태 (복사본)
        public static JsonObject Current() { lock (L) return Connected && _snap != null ? (JsonObject)_snap.DeepClone() : null; }

        static readonly string[] SlotCmds = { "focus", "solo", "mute", "chat", "ff", "reload", "vol" };
        static readonly string[] AllCmds = { "focus", "solo", "mute", "chat", "ff", "reload", "vol", "volAll", "muteAll", "chatPanel", "sync", "unfocus", "full", "chats", "undo" };

        /// 칸 볼륨 (0~100, 모르면 -1)
        public static int VolOf(int slot) => Tile(slot)?.Int("vol", -1) ?? -1;

        public static string Send(JsonNode a)
        {
            var cmd = a.Str("cmd");
            if (!AllCmds.Contains(cmd)) throw new Exception("모르는 멀티뷰 동작");
            if (!Connected) throw new Exception("멀티뷰 열려 있지 않음");
            int slot = a.Int("slot", 0);
            bool needSlot = SlotCmds.Contains(cmd);
            if (needSlot)
            {
                if (slot < 1) throw new Exception("칸 번호 미지정");
                var tiles = Current()?["tiles"] as JsonArray;
                if (tiles != null && slot > tiles.Count) throw new Exception($"멀티뷰 {slot}번 칸 없음");
            }
            // 전체화면: 칸 번호가 없으면 지금 크게 보는 칸 (크게 보는 칸이 없고 전체화면도 아니면 알려 줌)
            if (cmd == "full" && slot < 1 && Current().Int("focus") < 1 && !Current().Bool("full"))
                throw new Exception("크게 보기 중인 방송 없음");
            // 모든 칸 볼륨: 칸마다 지금 볼륨에서 같이 올리고 내림 (칸끼리 차이 유지), set이면 모두 같은 값
            if (cmd == "volAll")
            {
                var list = (Current()?["tiles"] as JsonArray)?.OfType<JsonObject>().Where(t => !t.Bool("parked")).ToList();
                if (list == null || list.Count == 0) throw new Exception("멀티뷰 칸 없음");
                string mode = a.Str("mode", "up"); int amt = a.Int("amount", 5);
                int first = -1;
                foreach (var t in list)
                {
                    int sl = t.Int("slot"), cur = Math.Max(0, t.Int("vol", 0));
                    int v = Math.Clamp(mode == "set" ? amt : mode == "down" ? cur - amt : cur + amt, 0, 100);
                    if (first < 0) first = v;
                    lock (L) { if ((_snap?["tiles"] as JsonArray)?.OfType<JsonObject>().FirstOrDefault(x => x.Int("slot") == sl) is JsonObject tt) tt["vol"] = v; }
                    var m = $"event: cmd\ndata: {new JsonObject { ["cmd"] = "vol", ["slot"] = sl, ["value"] = v }.ToJsonString()}\n\n";
                    foreach (var q in Subs.Values) q.Add(m);
                }
                State.Poke();
                return mode == "set" ? $"모든 칸 볼륨 {first}%" : $"모든 칸 볼륨 {(mode == "down" ? "-" : "+")}{amt}";
            }
            // 칸 볼륨: value(0~100) 또는 mode up/down + amount
            int vol = -1;
            if (cmd == "vol")
            {
                int cur = Math.Max(0, VolOf(slot));
                vol = a["value"] != null ? a.Int("value") : a.Str("mode") == "down" ? cur - a.Int("amount", 5) : a.Str("mode") == "set" ? a.Int("amount", 50) : cur + a.Int("amount", 5);
                vol = Math.Clamp(vol, 0, 100);
                lock (L) { if ((_snap?["tiles"] as JsonArray)?.OfType<JsonObject>().FirstOrDefault(x => x.Int("slot") == slot) is JsonObject tt) tt["vol"] = vol; }
            }
            var msg = $"event: cmd\ndata: {new JsonObject { ["cmd"] = cmd, ["slot"] = slot, ["value"] = vol }.ToJsonString()}\n\n";
            foreach (var q in Subs.Values) q.Add(msg);
            if (cmd == "vol") State.Poke();
            var name = needSlot ? NameOf(slot) : "";
            return cmd switch
            {
                "focus" => $"크게 보기 · {name}",
                "solo" => $"이 방송만 소리 · {name}",
                "mute" => $"음소거 전환 · {name}",
                "chat" => $"채팅 · {name}",
                "ff" => $"지연 줄이기 · {name}",
                "reload" => $"새로고침 · {name}",
                "vol" => $"볼륨 {vol}% · {name}",
                "chats" => "채팅 모아보기",
                "undo" => "닫은 방송 복구",
                "muteAll" => "전체 음소거 전환",
                "chatPanel" => "채팅 패널 전환",
                "sync" => "전체 싱크",
                "unfocus" => "크게 보기 해제",
                "full" => Current().Bool("full") ? "전체화면 해제" : "전체화면",
                _ => "멀티뷰",
            };
        }

        /// 재생/일시정지 미디어 키를 보내기 직전에 알림: 멀티뷰가 그 일시정지를 '사용자가 멈춘 것'으로 보고 다시 틀지 않게
        public static void MediaKeyHint()
        {
            if (!Connected) return;
            var msg = "event: cmd\ndata: {\"cmd\":\"mediaKey\"}\n\n";
            foreach (var q in Subs.Values) { try { q.Add(msg); } catch { } }
            System.Threading.Thread.Sleep(80);   // 알림이 키보다 먼저 닿게
        }

        public static JsonObject Tile(int slot) => (Current()?["tiles"] as JsonArray)?.OfType<JsonObject>().FirstOrDefault(t => t.Int("slot") == slot);

        public static string NameOf(int slot)
        {
            var n = Tile(slot).Str("name").Trim();
            return n != "" ? n : $"{slot}번 칸";
        }

        /// 버튼이 가리키는 칸 번호 (멀티뷰 동작의 칸, 없으면 상태 표시의 칸)
        public static int SlotOf(JsonNode btn)
        {
            var a = btn?["action"];
            if (a.Str("type") == "mv" && a.Int("slot", 0) > 0) return a.Int("slot", 0);
            return btn?["state"].Int("slot", 0) ?? 0;
        }

        /// 이름의 {mvname} 을 그 칸 방송인 이름으로
        public static string Fill(string label, JsonNode btn)
        {
            if (string.IsNullOrEmpty(label) || !label.Contains("{mvname}")) return label;
            int slot = SlotOf(btn);
            return label.Replace("{mvname}", slot > 0 ? NameOf(slot) : "-");
        }

        /// 상태 표시 조건 (State.Compute 에서)
        public static bool? On(string source, JsonNode btn)
        {
            var s = Current();
            switch (source)
            {
                case "mvFocus": return s != null && s.Int("focus") == SlotOf(btn) && SlotOf(btn) > 0;
                case "mvMuted": return s != null && Tile(SlotOf(btn)).Bool("muted");
                case "mvSolo": return s != null && s.Int("solo") == SlotOf(btn) && SlotOf(btn) > 0;
                case "mvAllMuted": return s != null && s.Bool("allMuted");
                case "mvChat": return s != null && s.Bool("chatOpen");
                case "mvOpen": return s != null;
                case "mvFull": return s != null && s.Bool("full");
            }
            return null;
        }
    }
}
