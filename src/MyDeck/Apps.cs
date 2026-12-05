using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace MyDeck
{
    /// '버튼 만들기'용: 시작 메뉴에 있는 프로그램 목록과 그 아이콘(PNG)
    static class Apps
    {
        static readonly object _lock = new();
        static List<(string name, string path)> _list;
        static DateTime _at;
        static readonly Dictionary<string, byte[]> _icons = new();
        static readonly string[] Skip = { "uninstall", "제거", "readme", "help", "도움말", "documentation", "license", "release notes", "website", "웹 사이트", "웹사이트" };

        public static List<(string name, string path)> List()
        {
            lock (_lock)
            {
                if (_list != null && DateTime.Now - _at < TimeSpan.FromMinutes(5)) return _list;
                var dirs = new[] { Environment.GetFolderPath(Environment.SpecialFolder.CommonPrograms), Environment.GetFolderPath(Environment.SpecialFolder.Programs) };
                var opt = new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true };
                var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                var l = new List<(string, string)>();
                foreach (var d in dirs)
                {
                    if (string.IsNullOrEmpty(d) || !Directory.Exists(d)) continue;
                    foreach (var f in Directory.EnumerateFiles(d, "*.lnk", opt))
                    {
                        var name = Path.GetFileNameWithoutExtension(f);
                        var low = name.ToLowerInvariant();
                        if (Skip.Any(low.Contains) || !seen.Add(name)) continue;
                        l.Add((name, f));
                    }
                }
                _list = l.OrderBy(x => x.Item1, StringComparer.CurrentCulture).ToList();
                _at = DateTime.Now;
                return _list;
            }
        }

        /// 목록에 있는 바로가기거나 실제로 있는 파일만 (아무 경로나 읽지 않게)
        public static bool Allowed(string path) =>
            !string.IsNullOrEmpty(path) && (List().Any(x => string.Equals(x.path, path, StringComparison.OrdinalIgnoreCase)) || File.Exists(path) || Directory.Exists(path));

        /// 바로가기·exe의 아이콘을 size px PNG로 (못 구하면 null)
        public static byte[] Icon(string path, int size)
        {
            size = Math.Clamp(size, 16, 256);
            var key = size + "|" + path;
            lock (_icons) if (_icons.TryGetValue(key, out var hit)) return hit;
            byte[] png = null;
            try
            {
                var (file, index) = IconSource(path);
                System.Drawing.Icon ic = null;
                try { ic = System.Drawing.Icon.ExtractIcon(file, index, size); } catch { }
                if (ic == null) { try { ic = System.Drawing.Icon.ExtractIcon(file, 0, size); } catch { } }
                ic ??= System.Drawing.Icon.ExtractAssociatedIcon(File.Exists(file) ? file : path);
                if (ic != null)
                {
                    using (ic)
                    using (var bmp = ic.ToBitmap())
                    using (var ms = new MemoryStream())
                    {
                        bmp.Save(ms, System.Drawing.Imaging.ImageFormat.Png);
                        png = ms.ToArray();
                    }
                }
            }
            catch { }
            lock (_icons) _icons[key] = png;
            return png;
        }

        /// 바로가기면 아이콘 위치(없으면 대상 파일), 아니면 그 파일
        static (string file, int index) IconSource(string path)
        {
            if (!path.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase)) return (path, 0);
            try
            {
                var t = Type.GetTypeFromProgID("WScript.Shell");
                dynamic sh = Activator.CreateInstance(t);
                try
                {
                    dynamic lnk = sh.CreateShortcut(path);
                    string loc = lnk.IconLocation ?? "", target = lnk.TargetPath ?? "";
                    int idx = 0;
                    var comma = loc.LastIndexOf(',');
                    if (comma > 0) { int.TryParse(loc[(comma + 1)..], out idx); loc = loc[..comma]; }
                    loc = Environment.ExpandEnvironmentVariables(loc.Trim());
                    target = Environment.ExpandEnvironmentVariables(target.Trim());
                    if (loc != "" && File.Exists(loc)) return (loc, idx);
                    if (target != "" && File.Exists(target)) return (target, 0);
                }
                finally { System.Runtime.InteropServices.Marshal.FinalReleaseComObject(sh); }
            }
            catch { }
            return (path, 0);
        }
    }
}
