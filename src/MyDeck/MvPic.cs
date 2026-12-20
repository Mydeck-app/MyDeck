using System;
using System.Collections.Concurrent;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Media.Imaging;

namespace MyDeck
{
    /// 멀티뷰 방송 버튼 뒤에 까는 스트리머 그림. 멀티뷰 확장이 준 주소에서 PC가 한 번 받아 data\icons\mv-….png 로 둠 (폰은 PC에서 받음)
    /// 이름에 달이 들어가서 한 달에 한 번 새로 받음 (스트리머가 그림을 바꾼 것 반영)
    static class MvPic
    {
        const int Side = 256, MaxBytes = 8 << 20;
        static readonly HttpClient Http = SiteIcon.PublicClient(TimeSpan.FromSeconds(10));
        static readonly ConcurrentDictionary<string, DateTime> Tried = new();   // 받는 중이거나 실패한 것: 10분 뒤 다시
        static bool _cleaned;

        internal static string NameOf(string url, DateTime now) =>
            "mv-" + Convert.ToHexString(MD5.HashData(Encoding.UTF8.GetBytes(url + now.ToString("|yyyy-MM")))).ToLowerInvariant() + ".png";

        /// 받아 둔 그림 주소. 아직 없으면 ""를 주고 뒤에서 받음 (다 받으면 버튼판이 저절로 바뀜)
        public static string Get(string url)
        {
            if (!Uri.TryCreate(url, UriKind.Absolute, out var u) || u.Scheme != "https") return "";
            var name = NameOf(url, DateTime.Now);
            var file = Path.Combine(Paths.Icons, name);
            if (File.Exists(file)) return "/icons/" + name;
            var now = DateTime.UtcNow;
            if (Tried.TryGetValue(name, out var at) && now - at < TimeSpan.FromMinutes(10)) return "";
            Tried[name] = now;
            _ = Task.Run(() => Load(u, file));
            return "";
        }

        static async Task Load(Uri u, string file)
        {
            try
            {
                using var r = await Http.GetAsync(u, HttpCompletionOption.ResponseHeadersRead);
                r.EnsureSuccessStatusCode();
                using var s = await r.Content.ReadAsStreamAsync();
                using var ms = new MemoryStream();
                var buf = new byte[16384]; int n;
                while ((n = await s.ReadAsync(buf)) > 0) { ms.Write(buf, 0, n); if (ms.Length > MaxBytes) throw new Exception("그림이 너무 큼"); }
                var tmp = file + "." + Guid.NewGuid().ToString("N") + ".tmp";
                File.WriteAllBytes(tmp, Small(ms.ToArray()));
                File.Move(tmp, file, true);
                Clean();
                State.Poke();
            }
            catch (Exception e) { Log.Quiet("mvpic", "스트리머 그림 못 받음: " + e.Message); }
        }

        /// 긴 변 256px 이하 PNG로
        internal static byte[] Small(byte[] bytes)
        {
            int w, h;
            using (var ms = new MemoryStream(bytes))
            {
                var f = BitmapDecoder.Create(ms, BitmapCreateOptions.DelayCreation | BitmapCreateOptions.IgnoreColorProfile, BitmapCacheOption.None).Frames[0];
                w = f.PixelWidth; h = f.PixelHeight;
            }
            var bi = new BitmapImage();
            bi.BeginInit();
            bi.CacheOption = BitmapCacheOption.OnLoad;
            bi.CreateOptions = BitmapCreateOptions.IgnoreColorProfile;
            bi.StreamSource = new MemoryStream(bytes);
            if (w >= h) bi.DecodePixelWidth = Math.Min(w, Side); else bi.DecodePixelHeight = Math.Min(h, Side);
            bi.EndInit();
            bi.Freeze();
            var enc = new PngBitmapEncoder();
            enc.Frames.Add(BitmapFrame.Create(bi));
            using var o = new MemoryStream();
            enc.Save(o);
            return o.ToArray();
        }

        /// 두 달 지난 것 지우기 (켠 뒤 한 번)
        static void Clean()
        {
            if (_cleaned) return;
            _cleaned = true;
            foreach (var f in new DirectoryInfo(Paths.Icons).GetFiles("mv-*.png").Where(f => DateTime.Now - f.LastWriteTime > TimeSpan.FromDays(62)))
                try { f.Delete(); } catch { }
        }
    }
}
