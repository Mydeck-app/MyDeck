using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;

namespace MyDeck
{
    /// 올린 그림(data\icons) 중 아무 데도 안 쓰는 것 지우기.
    /// 지금 설정 · 되돌리기 기록 · data 안의 모든 설정 사본(백업 · 깨진 파일 등) · 기본 배치 어디에도 이름이 없고, 30일 넘게 지난 것만
    /// (방금 올렸지만 아직 저장 안 된 그림, 백업을 되살렸을 때 필요한 그림은 남김). 켠 뒤 5분 뒤 한 번, 그 뒤 하루마다
    static class IconSweep
    {
        static Timer _t;
        static readonly Regex Name = new(@"[0-9a-f]{32}\.(?:png|jpg|gif|webp|svg|ico)", RegexOptions.Compiled);
        public static readonly TimeSpan KeepNew = TimeSpan.FromDays(30);

        public static void Start() => _t = new Timer(_ => { try { Run(); } catch (Exception e) { Log.Write("그림 정리 실패: " + e.Message); } }, null, TimeSpan.FromMinutes(5), TimeSpan.FromDays(1));

        /// 지운 개수
        public static int Run() => Run(Paths.Icons, Referenced(), DateTime.Now);

        /// 쓰이는 그림 이름들
        static HashSet<string> Referenced()
        {
            var texts = new List<string>(Store.I.AllJson());
            foreach (var f in Directory.EnumerateFiles(Paths.Data, "*", SearchOption.AllDirectories))
            {
                if (f.StartsWith(Paths.Icons, StringComparison.OrdinalIgnoreCase) || f.StartsWith(Paths.WebView, StringComparison.OrdinalIgnoreCase)) continue;
                if (!f.Contains(".json", StringComparison.OrdinalIgnoreCase)) continue;   // config.json, config.json.broken, backups\config-*.json …
                try { texts.Add(File.ReadAllText(f)); } catch { }
            }
            var layout = Path.Combine(Paths.Web, "default-layout.json");
            if (File.Exists(layout)) try { texts.Add(File.ReadAllText(layout)); } catch { }
            return Names(texts);
        }

        public static HashSet<string> Names(IEnumerable<string> texts)
        {
            var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var t in texts) foreach (Match m in Name.Matches(t)) set.Add(m.Value);
            return set;
        }

        /// dir 안에서 refs에 없고 KeepNew보다 오래된 그림을 지움 (이름 형식이 다른 파일은 건드리지 않음)
        public static int Run(string dir, HashSet<string> refs, DateTime now)
        {
            if (!Directory.Exists(dir)) return 0;
            int n = 0; long bytes = 0;
            foreach (var fi in new DirectoryInfo(dir).GetFiles())
            {
                if (!Name.IsMatch(fi.Name) || Name.Match(fi.Name).Value != fi.Name) continue;
                if (refs.Contains(fi.Name) || now - fi.LastWriteTime < KeepNew) continue;
                try { bytes += fi.Length; fi.Delete(); n++; } catch { }
            }
            if (n > 0) Log.Write($"안 쓰는 그림 {n}개 정리 ({bytes >> 20}MB)");
            return n;
        }
    }
}
