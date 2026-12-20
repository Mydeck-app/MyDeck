using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Text.RegularExpressions;
using System.Threading.Tasks;

namespace MyDeck
{
    /// 사이트 주소 버튼: 그 사이트의 아이콘을 PC가 직접 받아 버튼 그림으로 저장 (다른 아이콘 서비스에 주소를 보내지 않음)
    /// 큰 아이콘 먼저 (apple-touch-icon, sizes 큰 것) → /apple-touch-icon.png → /favicon.ico
    static class SiteIcon
    {
        static readonly HttpClient Http = MakeClient();
        /// 공개 주소로만 나가는 HttpClient (집 안 기기 · 이 PC로는 연결 안 함: 다시 연결하는 주소 · 넘겨주기까지 매번 확인)
        public static HttpClient PublicClient(TimeSpan timeout)
        {
            var h = new SocketsHttpHandler { AllowAutoRedirect = true, MaxAutomaticRedirections = 5, ConnectCallback = PublicOnly };
            var c = new HttpClient(h) { Timeout = timeout };
            c.DefaultRequestHeaders.UserAgent.ParseAdd("Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/130.0 Safari/537.36");
            return c;
        }
        static async System.Threading.Tasks.ValueTask<Stream> PublicOnly(SocketsHttpConnectionContext ctx, System.Threading.CancellationToken ct)
        {
            var addrs = await Dns.GetHostAddressesAsync(ctx.DnsEndPoint.Host, ct);
            var ip = addrs.FirstOrDefault(a => !IsPrivate(a)) ?? throw new HttpRequestException("내부 주소");
            var s = new Socket(ip.AddressFamily, SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
            try { await s.ConnectAsync(new IPEndPoint(ip, ctx.DnsEndPoint.Port), ct); return new NetworkStream(s, true); }
            catch { s.Dispose(); throw; }
        }
        static HttpClient MakeClient()
        {
            var h = new SocketsHttpHandler
            {
                AllowAutoRedirect = true, MaxAutomaticRedirections = 5, AutomaticDecompression = DecompressionMethods.All,
                // 집 안 기기(공유기·NAS 등)로는 요청하지 않음: 공개 주소만
                ConnectCallback = async (ctx, ct) =>
                {
                    var addrs = await Dns.GetHostAddressesAsync(ctx.DnsEndPoint.Host, ct);
                    var ip = addrs.FirstOrDefault(a => !IsPrivate(a)) ?? throw new HttpRequestException("내부 주소");
                    var s = new Socket(ip.AddressFamily, SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
                    try { await s.ConnectAsync(new IPEndPoint(ip, ctx.DnsEndPoint.Port), ct); return new NetworkStream(s, true); }
                    catch { s.Dispose(); throw; }
                },
            };
            var c = new HttpClient(h) { Timeout = TimeSpan.FromSeconds(6) };
            c.DefaultRequestHeaders.UserAgent.ParseAdd("Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/130.0 Safari/537.36");
            c.DefaultRequestHeaders.AcceptLanguage.ParseAdd("ko-KR,ko;q=0.9,en;q=0.8");
            return c;
        }
        internal static bool IsPrivate(IPAddress a)
        {
            if (a.IsIPv4MappedToIPv6) a = a.MapToIPv4();
            if (IPAddress.IsLoopback(a) || a.IsIPv6LinkLocal || a.IsIPv6SiteLocal || a.IsIPv6UniqueLocal || a.IsIPv6Multicast || a.Equals(IPAddress.IPv6Any)) return true;
            if (a.AddressFamily != AddressFamily.InterNetwork) return false;
            var b = a.GetAddressBytes();
            return b[0] == 10 || b[0] == 127 || b[0] == 0 || (b[0] == 172 && b[1] >= 16 && b[1] <= 31) || (b[0] == 192 && b[1] == 168)
                || (b[0] == 169 && b[1] == 254) || (b[0] == 100 && b[1] >= 64 && b[1] <= 127) || b[0] >= 224;
        }

        static readonly Dictionary<string, string> Cache = new();

        /// 저장한 그림 주소 (/images/…), 못 찾으면 ""
        public static async Task<string> Get(string url)
        {
            if (!Uri.TryCreate(url?.Trim(), UriKind.Absolute, out var u) || (u.Scheme != "http" && u.Scheme != "https")) return "";
            lock (Cache) if (Cache.TryGetValue(u.Host, out var c)) return c;
            var cands = new List<(Uri, int)>();
            try
            {
                using var resp = await Http.GetAsync(u, HttpCompletionOption.ResponseHeadersRead);
                var final = resp.RequestMessage?.RequestUri ?? u;
                if (resp.IsSuccessStatusCode && (resp.Content.Headers.ContentType?.MediaType ?? "").Contains("html"))
                {
                    var html = await ReadMax(resp, 1 << 20);
                    var head = html.Length > 300000 ? html[..300000] : html;
                    foreach (Match m in Regex.Matches(head, @"<link\b[^>]*>", RegexOptions.IgnoreCase))
                    {
                        string tag = m.Value, rel = Attr(tag, "rel").ToLowerInvariant(), href = WebUtility.HtmlDecode(Attr(tag, "href"));
                        if (href == "" || !rel.Contains("icon")) continue;
                        if (!Uri.TryCreate(final, href, out var iu)) continue;
                        if (Attr(tag, "type").Contains("svg") || iu.AbsolutePath.EndsWith(".svg", StringComparison.OrdinalIgnoreCase)) continue;
                        int size = Regex.Matches(Attr(tag, "sizes"), @"(\d+)x\d+").Select(x => int.Parse(x.Groups[1].Value)).DefaultIfEmpty(rel.Contains("apple") ? 180 : 32).Max();
                        if (rel.Contains("apple")) size += 1;   // 같은 크기면 apple-touch-icon (배경이 꽉 찬 큰 그림)
                        cands.Add((iu, size));
                    }
                    u = final;
                }
            }
            catch { }
            var root = new Uri(u.GetLeftPart(UriPartial.Authority) + "/");
            cands.Add((new Uri(root, "apple-touch-icon.png"), 170));
            cands.Add((new Uri(root, "favicon.ico"), 16));
            foreach (var (iu, _) in cands.OrderByDescending(x => x.Item2).DistinctBy(x => x.Item1.AbsoluteUri))
            {
                var png = await Fetch(iu);
                if (png == null) continue;
                var saved = Icons.Save(png, "png");
                lock (Cache) Cache[u.Host] = saved;
                return saved;
            }
            return "";
        }

        /// 그림 받아서 PNG로 (ICO도). 너무 작거나 안 읽히면 null
        static async Task<byte[]> Fetch(Uri u)
        {
            try
            {
                using var resp = await Http.GetAsync(u, HttpCompletionOption.ResponseHeadersRead);
                if (!resp.IsSuccessStatusCode) return null;
                var bytes = await ReadBytesMax(resp, 2 << 20);
                if (bytes == null || bytes.Length < 64) return null;
                using var ms = new MemoryStream(bytes);
                System.Drawing.Bitmap bmp;
                if (bytes[0] == 0 && bytes[1] == 0 && bytes[2] == 1 && bytes[3] == 0)
                {
                    // ICO: 가장 큰 그림
                    using var ico = new System.Drawing.Icon(ms, new System.Drawing.Size(256, 256));
                    bmp = ico.ToBitmap();
                }
                else bmp = new System.Drawing.Bitmap(ms);
                using (bmp)
                {
                    if (bmp.Width < 16 || bmp.Height < 16) return null;
                    using var o = new MemoryStream();
                    bmp.Save(o, System.Drawing.Imaging.ImageFormat.Png);
                    return o.ToArray();
                }
            }
            catch { return null; }
        }

        static string Attr(string tag, string name)
        {
            var m = Regex.Match(tag, $@"\b{name}\s*=\s*(?:""([^""]*)""|'([^']*)'|([^\s>]+))", RegexOptions.IgnoreCase);
            return m.Success ? (m.Groups[1].Success ? m.Groups[1].Value : m.Groups[2].Success ? m.Groups[2].Value : m.Groups[3].Value) : "";
        }
        static async Task<string> ReadMax(HttpResponseMessage r, int max)
        {
            var b = await ReadBytesMax(r, max);
            return b == null ? "" : System.Text.Encoding.UTF8.GetString(b);
        }
        static async Task<byte[]> ReadBytesMax(HttpResponseMessage r, int max)
        {
            using var s = await r.Content.ReadAsStreamAsync();
            using var ms = new MemoryStream();
            var buf = new byte[16384]; int n;
            while ((n = await s.ReadAsync(buf)) > 0) { ms.Write(buf, 0, n); if (ms.Length > max) break; }
            return ms.ToArray();
        }
    }
}
