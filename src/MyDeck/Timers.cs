using System;
using System.Collections.Concurrent;
using System.IO;
using System.Text.Json.Nodes;

namespace MyDeck
{
    /// 타이머 버튼: 누르면 시작(시간 고르기 창 또는 정해 둔 시간) → 다시 누르면 멈춤/이어서 → 길게 누르면 취소.
    /// 끝나면 버튼이 깜빡이고 소리·윈도우 알림 → 누르면 확인. 남은 시간은 버튼에 (State "timer")
    static class Timers
    {
        sealed class T
        {
            public double Total, Left; public DateTime End; public bool Run; public DateTime DoneAt = DateTime.MinValue;
            public JsonNode Act; public string Label = ""; public int Rings; public DateTime NextRing;
        }
        static readonly ConcurrentDictionary<string, T> All = new();
        const double DoneKeep = 3600;   // 확인 안 해도 1시간 지나면 정리
        const double RingFor = 300;     // 확인할 때까지 알람 반복 (최대 5분)
        const double RingGap = 2.4;     // 알람 한 번(삐삐삐삐) 사이 초

        // 키마다 마지막으로 고른 시간 (다음에 창을 열면 기본값)
        static readonly string LastFile = Path.Combine(Paths.Data, "timers.json");
        static JsonObject _last;
        static readonly object LastLock = new();

        public static int Seconds(JsonNode a) => Math.Clamp(a.Int("min", 5) * 60 + a.Int("sec", 0), 1, 24 * 3600);
        /// 누르면 시간 고르기 창을 띄우는지 (없으면 고르기)
        public static bool Pick(JsonNode a) => a.Str("start", "pick") == "pick";
        /// 시작할 때 쓸 시간: 고르기면 지난번 고른 시간, 아니면 정해 둔 시간
        public static int Default(string id, JsonNode a)
        {
            if (!Pick(a)) return Seconds(a);
            lock (LastLock) { LoadLast(); return _last.Int(id, -1) is var v && v > 0 ? v : Seconds(a); }
        }
        static void LoadLast()
        {
            if (_last != null) return;
            try { _last = File.Exists(LastFile) ? JsonNode.Parse(File.ReadAllText(LastFile)) as JsonObject : null; } catch { }
            _last ??= new JsonObject();
        }
        static void SaveLast(string id, int secs)
        {
            lock (LastLock)
            {
                LoadLast();
                _last[id] = secs;
                try { Directory.CreateDirectory(Paths.Data); File.WriteAllText(LastFile, _last.ToJsonString()); } catch (Exception e) { Log.Write("타이머 시간 저장 실패: " + e.Message); }
            }
        }
        /// 버튼판·폰이 시간 고르기 창 기본값으로 씀 { 키id: 초 }
        public static JsonObject LastAll() { lock (LastLock) { LoadLast(); return _last.DeepClone().AsObject(); } }

        public static string Fmt(double s)
        {
            var t = TimeSpan.FromSeconds(Math.Max(0, Math.Ceiling(s)));
            return t.TotalHours >= 1 ? $"{(int)t.TotalHours}:{t.Minutes:00}:{t.Seconds:00}" : $"{t.Minutes}:{t.Seconds:00}";
        }

        public static bool IsDone(string id) => All.TryGetValue(id, out var t) && t.DoneAt != DateTime.MinValue;
        /// 멈춰 있어서 누르면 새로 시작하는 상태인지 (끝나서 확인 기다리는 중은 아님)
        public static bool IsIdle(string id) => !All.TryGetValue(id, out var t) || (!t.Run && t.Left <= 0 && t.DoneAt == DateTime.MinValue);

        /// secs > 0: 시간 고르기 창에서 고른 시간으로 시작
        public static string Press(string id, JsonNode a, string label = "", int secs = 0)
        {
            var now = DateTime.Now;
            All.TryGetValue(id, out var t);
            if (t != null && t.DoneAt != DateTime.MinValue) { All.TryRemove(id, out _); State.Poke(); return "타이머 확인"; }
            if (t == null || (!t.Run && t.Left <= 0))
            {
                double total = secs > 0 ? Math.Clamp(secs, 1, 24 * 3600) : Default(id, a);
                if (secs > 0) SaveLast(id, (int)total);
                All[id] = new T { Total = total, Left = total, End = now.AddSeconds(total), Run = true, Act = a.DeepClone(), Label = label ?? "" };
                State.Poke();
                return "타이머 시작 " + Fmt(total);
            }
            if (t.Run)
            {
                if (a.Str("again", "pause") == "reset") { All.TryRemove(id, out _); State.Poke(); return "타이머 취소"; }
                t.Left = (t.End - now).TotalSeconds; t.Run = false;
                State.Poke();
                return "타이머 멈춤 " + Fmt(t.Left);
            }
            t.End = now.AddSeconds(t.Left); t.Run = true;
            State.Poke();
            return "타이머 이어서 " + Fmt(t.Left);
        }

        public static string Reset(string id)
        {
            bool done = IsDone(id);
            All.TryRemove(id, out _); State.Poke();
            return done ? "타이머 확인" : "타이머 취소";
        }

        /// 상태 계산(0.4초마다)에서 부름: 끝난 타이머 처리 + { id: { left, total, run, done, blink, label } }
        public static JsonObject Snapshot()
        {
            if (All.IsEmpty) return null;
            var now = DateTime.Now;
            var o = new JsonObject();
            foreach (var (id, t) in All)
            {
                if (t.Run)
                {
                    t.Left = (t.End - now).TotalSeconds;
                    if (t.Left <= 0) { t.Left = 0; t.Run = false; t.DoneAt = now; t.NextRing = now; Finish(t); }
                }
                bool done = t.DoneAt != DateTime.MinValue;
                if (done)
                {
                    double ago = (now - t.DoneAt).TotalSeconds;
                    if (ago > DoneKeep) { All.TryRemove(id, out _); continue; }
                    if (ago < RingFor && now >= t.NextRing) { t.Rings++; t.NextRing = now.AddSeconds(RingGap); Ring(t); }
                }
                var e = new JsonObject { ["left"] = (int)Math.Ceiling(t.Left), ["total"] = (int)t.Total, ["run"] = t.Run, ["done"] = done };
                if (done)
                {
                    e["blink"] = (int)((now - t.DoneAt).TotalSeconds / 0.8) % 2 == 0;
                    e["at"] = new DateTimeOffset(t.DoneAt).ToUnixTimeMilliseconds();   // 폰: 같은 알림을 두 번 띄우지 않게
                    e["label"] = t.Label;
                }
                o[id] = e;
            }
            return o.Count > 0 ? o : null;
        }

        static void Finish(T t)
        {
            Log.Write("타이머 끝 " + Fmt(t.Total));
            var name = t.Label != "" ? t.Label : "타이머";
            try { System.Windows.Application.Current?.Dispatcher.BeginInvoke(new Action(() => App.Notify($"{name} 끝 · {Fmt(t.Total)}"))); }
            catch (Exception e) { Log.Write("타이머 알림 실패: " + e.Message); }
            try { Push.Send($"{name} 끝", Fmt(t.Total), "timer"); } catch (Exception e) { Log.Write("타이머 폰 알림 실패: " + e.Message); }
        }

        static void Ring(T t)
        {
            try
            {
                var f = t.Act.Str("sound");
                if (f != "") Sound.Play(new JsonObject { ["file"] = f, ["volume"] = 100 });
                else { _alarm ??= new System.Media.SoundPlayer(new System.IO.MemoryStream(AlarmWav())); _alarm.Play(); }
            }
            catch (Exception e) { Log.Write("타이머 소리 실패: " + e.Message); }
        }

        /// 알람 소리 (파일 없이 직접 만듦): 삐삐삐삐 네 번, 끝이 부드럽게
        static System.Media.SoundPlayer _alarm;
        static byte[] AlarmWav()
        {
            const int rate = 22050;
            double beep = 0.085, gap = 0.065;
            int n = (int)(rate * (4 * (beep + gap) + 0.1));
            var pcm = new short[n];
            for (int b = 0; b < 4; b++)
            {
                int s0 = (int)(rate * b * (beep + gap)), len = (int)(rate * beep);
                for (int i = 0; i < len; i++)
                {
                    double tt = (double)i / rate;
                    double env = Math.Min(1, Math.Min(i, len - i) / (rate * 0.006));   // 딸깍 소리 없게
                    double v = Math.Sin(2 * Math.PI * 2093 * tt) * 0.75 + Math.Sin(2 * Math.PI * 4186 * tt) * 0.18;
                    pcm[s0 + i] = (short)(v * env * 0.55 * short.MaxValue);
                }
            }
            using var ms = new System.IO.MemoryStream();
            using var w = new System.IO.BinaryWriter(ms);
            int data = n * 2;
            w.Write(System.Text.Encoding.ASCII.GetBytes("RIFF")); w.Write(36 + data); w.Write(System.Text.Encoding.ASCII.GetBytes("WAVEfmt "));
            w.Write(16); w.Write((short)1); w.Write((short)1); w.Write(rate); w.Write(rate * 2); w.Write((short)2); w.Write((short)16);
            w.Write(System.Text.Encoding.ASCII.GetBytes("data")); w.Write(data);
            foreach (var s in pcm) w.Write(s);
            w.Flush();
            return ms.ToArray();
        }
    }
}
