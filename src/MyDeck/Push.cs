using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using System.Threading.Tasks;

namespace MyDeck
{
    /// 웹 푸시 (폰 홈 화면 앱이 닫혀 있어도 알림). 따로 설치 없음: 표준 웹 푸시(VAPID + aes128gcm)를 직접 보냄.
    /// 열쇠·받는 기기 목록은 data\push.json
    static class Push
    {
        static readonly string FilePath = Path.Combine(Paths.Data, "push.json");
        static readonly object L = new();
        static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(15) };
        static JsonObject _d;

        static JsonObject Data()
        {
            if (_d != null) return _d;
            try { if (File.Exists(FilePath)) _d = JsonNode.Parse(File.ReadAllText(FilePath)) as JsonObject; } catch (Exception e) { Log.Write("푸시 설정 읽기 실패: " + e.Message); }
            _d ??= new JsonObject();
            if (_d.Str("pub") == "" || _d.Str("priv") == "")
            {
                using var k = ECDsa.Create(ECCurve.NamedCurves.nistP256);
                var p = k.ExportParameters(true);
                _d["pub"] = B64(Point(p.Q));
                _d["priv"] = B64(p.D);
                Save();
            }
            if (_d["subs"] is not JsonArray) _d["subs"] = new JsonArray();
            return _d;
        }
        static void Save()
        {
            try { File.WriteAllText(FilePath, _d.ToJsonString()); } catch (Exception e) { Log.Write("푸시 설정 저장 실패: " + e.Message); }
        }

        /// 폰이 구독할 때 쓰는 공개 열쇠
        public static string PublicKey { get { lock (L) return Data().Str("pub"); } }
        public static int Count { get { lock (L) return (Data()["subs"] as JsonArray).Count; } }

        public static void Subscribe(JsonNode body, string who)
        {
            var ep = body.Str("endpoint");
            var p256 = body["keys"].Str("p256dh"); var auth = body["keys"].Str("auth");
            if (!Uri.TryCreate(ep, UriKind.Absolute, out var u) || u.Scheme != "https" || p256 == "" || auth == "") throw new Exception("잘못된 구독");
            lock (L)
            {
                var subs = (JsonArray)Data()["subs"];
                foreach (var s in subs.ToList()) if (s.Str("endpoint") == ep) subs.Remove(s);
                subs.Add(new JsonObject { ["endpoint"] = ep, ["p256dh"] = p256, ["auth"] = auth, ["who"] = who, ["at"] = DateTime.Now.ToString("yyyy-MM-dd HH:mm") });
                while (subs.Count > 20) subs.RemoveAt(0);
                Save();
            }
            Log.Write($"알림 받을 기기 추가 ({who}, 모두 {Count})");
        }
        public static void Unsubscribe(string ep)
        {
            lock (L)
            {
                var subs = (JsonArray)Data()["subs"];
                foreach (var s in subs.ToList()) if (s.Str("endpoint") == ep) subs.Remove(s);
                Save();
            }
        }

        /// 등록된 기기 모두에 알림 (뒤에서 보냄)
        public static void Send(string title, string body, string tag = "mydeck")
        {
            List<JsonNode> subs; string pub, priv;
            lock (L) { var d = Data(); subs = ((JsonArray)d["subs"]).Select(x => x.DeepClone()).ToList(); pub = d.Str("pub"); priv = d.Str("priv"); }
            if (subs.Count == 0) return;
            var payload = Encoding.UTF8.GetBytes(new JsonObject { ["title"] = title, ["body"] = body, ["tag"] = tag }.ToJsonString());
            Task.Run(async () =>
            {
                foreach (var s in subs)
                {
                    try
                    {
                        int code = await SendOne(s, payload, pub, priv);
                        if (code == 404 || code == 410) { Unsubscribe(s.Str("endpoint")); Log.Write("알림: 없어진 구독 지움"); }
                        else if (code >= 300) Log.Write($"알림 보내기 실패 {code} ({new Uri(s.Str("endpoint")).Host})");
                    }
                    catch (Exception e) { Log.Write("알림 보내기 오류: " + e.Message); }
                }
            });
        }

        static async Task<int> SendOne(JsonNode sub, byte[] payload, string pub, string priv)
        {
            var ep = new Uri(sub.Str("endpoint"));
            var body = Encrypt(payload, UnB64(sub.Str("p256dh")), UnB64(sub.Str("auth")));
            using var req = new HttpRequestMessage(HttpMethod.Post, ep) { Content = new ByteArrayContent(body) };
            req.Content.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue("application/octet-stream");
            req.Content.Headers.ContentEncoding.Add("aes128gcm");
            req.Headers.TryAddWithoutValidation("TTL", "3600");
            req.Headers.TryAddWithoutValidation("Urgency", "high");
            req.Headers.TryAddWithoutValidation("Authorization", $"vapid t={Jwt(ep.GetLeftPart(UriPartial.Authority), pub, priv)}, k={pub}");
            using var resp = await Http.SendAsync(req);
            return (int)resp.StatusCode;
        }

        // ---------- VAPID (ES256 JWT) ----------
        static string Jwt(string aud, string pub, string priv)
        {
            string h = B64(Encoding.UTF8.GetBytes("{\"typ\":\"JWT\",\"alg\":\"ES256\"}"));
            long exp = DateTimeOffset.UtcNow.AddHours(12).ToUnixTimeSeconds();
            string c = B64(Encoding.UTF8.GetBytes(new JsonObject { ["aud"] = aud, ["exp"] = exp, ["sub"] = "https://github.com/Mydeck-app/MyDeck" }.ToJsonString()));
            var q = UnB64(pub);
            using var k = ECDsa.Create(new ECParameters { Curve = ECCurve.NamedCurves.nistP256, D = UnB64(priv), Q = new ECPoint { X = q[1..33], Y = q[33..65] } });
            var sig = k.SignData(Encoding.ASCII.GetBytes(h + "." + c), HashAlgorithmName.SHA256, DSASignatureFormat.IeeeP1363FixedFieldConcatenation);
            return h + "." + c + "." + B64(sig);
        }

        // ---------- 내용 암호화 (RFC 8291, aes128gcm) ----------
        internal static byte[] Encrypt(byte[] plain, byte[] uaPub, byte[] authSecret)
        {
            using var asKey = ECDiffieHellman.Create(ECCurve.NamedCurves.nistP256);
            var asPub = Point(asKey.ExportParameters(false).Q);
            using var ua = ECDiffieHellman.Create(new ECParameters { Curve = ECCurve.NamedCurves.nistP256, Q = new ECPoint { X = uaPub[1..33], Y = uaPub[33..65] } });
            var ecdh = asKey.DeriveRawSecretAgreement(ua.PublicKey);

            var keyInfo = Concat(Encoding.ASCII.GetBytes("WebPush: info\0"), uaPub, asPub);
            var ikm = HKDF.DeriveKey(HashAlgorithmName.SHA256, ecdh, 32, authSecret, keyInfo);
            var salt = RandomNumberGenerator.GetBytes(16);
            var cek = HKDF.DeriveKey(HashAlgorithmName.SHA256, ikm, 16, salt, Encoding.ASCII.GetBytes("Content-Encoding: aes128gcm\0"));
            var nonce = HKDF.DeriveKey(HashAlgorithmName.SHA256, ikm, 12, salt, Encoding.ASCII.GetBytes("Content-Encoding: nonce\0"));

            var padded = Concat(plain, new byte[] { 2 });   // 마지막 기록 표시
            var ct = new byte[padded.Length]; var tag = new byte[16];
            using (var gcm = new AesGcm(cek, 16)) gcm.Encrypt(nonce, padded, ct, tag);

            var rs = new byte[] { 0, 0, 0x10, 0 };   // 4096
            return Concat(salt, rs, new byte[] { (byte)asPub.Length }, asPub, ct, tag);
        }

        static byte[] Point(ECPoint q) => Concat(new byte[] { 4 }, q.X, q.Y);
        static byte[] Concat(params byte[][] a) { var r = new byte[a.Sum(x => x.Length)]; int o = 0; foreach (var x in a) { Buffer.BlockCopy(x, 0, r, o, x.Length); o += x.Length; } return r; }
        static string B64(byte[] b) => Convert.ToBase64String(b).TrimEnd('=').Replace('+', '-').Replace('/', '_');
        static byte[] UnB64(string s) { s = s.Replace('-', '+').Replace('_', '/'); return Convert.FromBase64String(s.PadRight(s.Length + (4 - s.Length % 4) % 4, '=')); }
    }
}
