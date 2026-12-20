using System;
using System.Collections.Concurrent;
using System.Linq;
using System.Net;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;

namespace MyDeck
{
    /// 사이트별 볼륨 (치지직·숲·유튜브). 멀티뷰 확장(my-multiview, sitevol/bg.js)이 웹소켓으로 연결 (예전 따로 확장도 됨).
    ///  확장 → 여기: {type:"state", sites:{chzzk:{vol,muted,tabs}, soop:{...}, youtube:{...}}}
    ///  여기 → 확장: {type:"cmd", site, mode:"set|up|down|mute", value}
    static class Site
    {
        public static readonly string[] Names = { "chzzk", "soop", "youtube" };
        public static string Label(string s) => s switch { "chzzk" => "치지직", "soop" => "숲", "youtube" => "유튜브", _ => "모든 사이트" };

        static readonly ConcurrentDictionary<Guid, WebSocket> Socks = new();
        static JsonObject _sites;
        static readonly object L = new();

        public static async Task Accept(HttpListenerContext ctx)
        {
            WebSocket ws;
            try { ws = (await ctx.AcceptWebSocketAsync(null)).WebSocket; }
            catch { ctx.Response.StatusCode = 500; ctx.Response.Close(); return; }
            var id = Guid.NewGuid();
            Socks[id] = ws;
            Log.Quiet("site", "사이트 볼륨 확장 연결됨");
            var buf = new byte[64 * 1024];
            try
            {
                while (ws.State == WebSocketState.Open)
                {
                    var sb = new StringBuilder();
                    WebSocketReceiveResult r;
                    do
                    {
                        r = await ws.ReceiveAsync(buf, CancellationToken.None);
                        if (r.MessageType == WebSocketMessageType.Close) break;
                        sb.Append(Encoding.UTF8.GetString(buf, 0, r.Count));
                    } while (!r.EndOfMessage);
                    if (r.MessageType == WebSocketMessageType.Close) break;
                    try
                    {
                        var msg = JsonNode.Parse(sb.ToString()) as JsonObject;
                        if (msg.Str("type") == "state" && msg["sites"] is JsonObject s)
                        {
                            lock (L) _sites = (JsonObject)s.DeepClone();
                            State.Poke();
                        }
                    }
                    catch { }
                }
            }
            catch { }
            finally
            {
                Socks.TryRemove(id, out _);
                if (Socks.IsEmpty) { lock (L) _sites = null; Log.Write("사이트 볼륨 확장 연결 끊김"); }
                State.Poke();
                try { ws.Dispose(); } catch { }
            }
        }

        /// 일반 탭만
        static JsonObject Tabs() { lock (L) return Socks.IsEmpty || _sites == null ? null : (JsonObject)_sites.DeepClone(); }

        /// 일반 탭 + 멀티뷰에 켜진 칸
        public static JsonObject Snapshot() => Merge(Tabs(), Mv.Current()?["tiles"] as JsonArray);

        /// 멀티뷰 칸이 그 사이트 방송인지. 칸에 platform이 없으면(예전 확장) 치지직 · 숲 어느 쪽인지 몰라 둘 다로 봄
        internal static bool IsTile(JsonObject t, string site)
        {
            if (t == null || t.Bool("parked") || t.Str("live") == "CLOSE" || t.Int("vol", -1) < 0) return false;
            if (site == "all" || site == "") return true;
            var p = t.Str("platform");
            return p != "" ? p == site : site != "youtube";
        }

        /// 일반 탭이 있으면 그 볼륨, 없으면 멀티뷰 칸 볼륨 (소리 나는 칸 먼저)
        internal static JsonObject Merge(JsonObject sites, JsonArray tiles)
        {
            if (tiles == null) return sites;
            foreach (var n in Names)
            {
                var mine = tiles.OfType<JsonObject>().Where(t => IsTile(t, n)).ToList();
                if (mine.Count == 0) continue;
                sites ??= new JsonObject();
                int tabs = sites[n].Int("tabs", 0);
                var pick = mine.FirstOrDefault(t => !t.Bool("muted")) ?? mine[0];
                if (tabs == 0) sites[n] = new JsonObject { ["tabs"] = mine.Count, ["vol"] = pick.Int("vol"), ["muted"] = pick.Bool("muted") };
                else sites[n]["tabs"] = tabs + mine.Count;
            }
            return sites;
        }

        /// 그 사이트 탭이 열려 있는지 (all: 하나라도)
        public static bool Has(string site)
        {
            var s = Snapshot();
            if (s == null) return false;
            if (site == "all" || site == "") return Names.Any(n => s[n].Int("tabs", 0) > 0);
            return s[site].Int("tabs", 0) > 0;
        }

        public static int Vol(string site)
        {
            var s = Snapshot();
            if (s == null) return -1;
            var n = site == "all" || site == "" ? Names.FirstOrDefault(x => s[x].Int("tabs", 0) > 0) : site;
            return n == null ? -1 : s[n].Int("vol", -1);
        }

        public static bool Muted(string site)
        {
            var s = Snapshot();
            if (s == null) return false;
            var n = site == "all" || site == "" ? Names.FirstOrDefault(x => s[x].Int("tabs", 0) > 0) : site;
            return n != null && s[n].Bool("muted");
        }

        /// mode: set(value) / up / down / mute(전환)
        public static string Command(string site, string mode, int amount, int value = -1)
        {
            if (Socks.IsEmpty && !Mv.Connected) throw new Exception("멀티뷰 확장 연결 안 됨 · 크롬 확장에서 새로고침");
            if (!Has(site)) throw new Exception($"{Label(site)} 방송 없음");
            bool muted = Muted(site);
            int cur = Math.Max(0, Vol(site));
            int v = mode switch
            {
                "set" => value >= 0 ? value : amount,
                "down" => cur - Math.Max(1, amount),
                "up" => cur + Math.Max(1, amount),
                _ => -1,
            };
            if (v >= 0) v = Math.Clamp(v, 0, 100);
            // 멀티뷰 칸
            foreach (var t in ((Mv.Current()?["tiles"] as JsonArray)?.OfType<JsonObject>().Where(t => IsTile(t, site)) ?? Enumerable.Empty<JsonObject>()).ToList())
            {
                if (v >= 0) Mv.Send(new JsonObject { ["cmd"] = "vol", ["slot"] = t.Int("slot"), ["value"] = v });
                else if (t.Bool("muted") == muted) Mv.Send(new JsonObject { ["cmd"] = "mute", ["slot"] = t.Int("slot") });
            }
            // 화면 표시가 바로 따라오도록 미리 반영
            lock (L)
            {
                if (_sites != null)
                    foreach (var n in site == "all" || site == "" ? Names : new[] { site })
                        if (_sites[n] is JsonObject o)
                        {
                            if (v >= 0) o["vol"] = v;
                            else o["muted"] = !o.Bool("muted");
                        }
            }
            State.Poke();
            var msg = Encoding.UTF8.GetBytes(new JsonObject { ["type"] = "cmd", ["site"] = site, ["mode"] = v >= 0 ? "set" : "mute", ["value"] = v }.ToJsonString());
            foreach (var ws in Socks.Values)
                try { ws.SendAsync(msg, WebSocketMessageType.Text, true, CancellationToken.None).Wait(1000); } catch { }
            return v >= 0 ? $"{Label(site)} 볼륨 {v}%" : $"{Label(site)} 음소거 전환";
        }
    }
}
