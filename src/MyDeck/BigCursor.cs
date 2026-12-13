using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using Microsoft.Win32;

namespace MyDeck
{
    /// 폰 트랙패드를 만지는 동안만 PC 마우스 커서를 크게. 손을 떼고 2.5초 지나면 원래대로
    /// 윈도우 설정(레지스트리)은 안 바꿈: 지금 커서 그림만 큰 것으로 바꿔 끼우고, 돌릴 땐 윈도우에 '커서 다시 읽기'(SPI_SETCURSORS)
    /// MyDeck이 갑자기 꺼져도 다음에 켤 때 표시 파일을 보고 되돌림
    static class BigCursor
    {
        static readonly object L = new();
        static bool _big; static DateTime _last; static Timer _t;
        static string Flag => Path.Combine(Path.GetDirectoryName(Paths.Log) ?? ".", "bigcursor.flag");

        // 바꿀 커서: 화살표 · 글자 · 손 · 기다림 · 배경 작업 · 크기 조절 · 이동 · 금지 · 십자
        static readonly (uint id, string reg)[] Ids = {
            (32512, "Arrow"), (32513, "IBeam"), (32649, "Hand"), (32514, "Wait"), (32650, "AppStarting"),
            (32642, "SizeNWSE"), (32643, "SizeNESW"), (32644, "SizeWE"), (32645, "SizeNS"), (32646, "SizeAll"), (32648, "No"), (32515, "Crosshair") };

        /// 켤 때 한 번: 지난번에 큰 채로 꺼졌으면 되돌림
        public static void Startup()
        {
            try { if (File.Exists(Flag)) { Reload(); File.Delete(Flag); Log.Write("큰 커서 되돌림 (지난번에 큰 채로 꺼짐)"); } } catch { }
            AppDomain.CurrentDomain.ProcessExit += (_, _) => Restore();
        }

        /// 트랙패드를 만지는 중 (자주 불러도 됨)
        public static void Touch()
        {
            lock (L)
            {
                _last = DateTime.Now;
                if (!_big)
                {
                    try { File.WriteAllText(Flag, "1"); } catch { }
                    int size = Math.Clamp(GetSystemMetrics(13) * 5 / 2, 64, 256);   // SM_CXCURSOR × 2.5
                    foreach (var (id, reg) in Ids)
                    {
                        var h = Load(id, reg, size);
                        if (h != IntPtr.Zero) SetSystemCursor(h, id);   // 윈도우가 h를 가져감
                    }
                    _big = true;
                }
                _t ??= new Timer(_ => { lock (L) if (_big && (DateTime.Now - _last).TotalSeconds > 2.5) RestoreLocked(); }, null, 500, 500);
            }
        }

        public static void Restore() { lock (L) RestoreLocked(); }
        static void RestoreLocked()
        {
            if (!_big) return;
            Reload();
            _big = false;
            try { File.Delete(Flag); } catch { }
        }

        static void Reload() => SystemParametersInfo(0x0057, 0, IntPtr.Zero, 0);   // SPI_SETCURSORS: 설정대로 다시 읽음

        /// 사용자가 고른 커서 파일이 있으면 그걸 크게, 없으면 윈도우 기본 커서를 크게
        static IntPtr Load(uint id, string reg, int size)
        {
            try
            {
                var p = Registry.CurrentUser.OpenSubKey(@"Control Panel\Cursors")?.GetValue(reg) as string;
                if (!string.IsNullOrWhiteSpace(p))
                {
                    p = Environment.ExpandEnvironmentVariables(p);
                    if (File.Exists(p)) { var h = LoadImageW(IntPtr.Zero, p, 2, size, size, 0x10); if (h != IntPtr.Zero) return h; }   // LR_LOADFROMFILE
                }
            }
            catch { }
            return LoadImageW(IntPtr.Zero, (IntPtr)id, 2, size, size, 0);   // 기본(OEM) 커서
        }

        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr LoadImageW(IntPtr h, string name, uint type, int cx, int cy, uint flags);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr LoadImageW(IntPtr h, IntPtr name, uint type, int cx, int cy, uint flags);
        [DllImport("user32.dll")] static extern bool SetSystemCursor(IntPtr h, uint id);
        [DllImport("user32.dll")] static extern bool SystemParametersInfo(uint a, uint b, IntPtr c, uint d);
        [DllImport("user32.dll")] static extern int GetSystemMetrics(int i);
    }
}
