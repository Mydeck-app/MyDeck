using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text.Json.Nodes;

namespace MyDeck
{
    /// 전원·시스템: 전원 모드, 절전, 다시 시작·종료 (예약·취소), 응답 없는 프로그램 끝내기
    static class Power
    {
        public static string Run(JsonNode a)
        {
            switch (a.Str("what", "plan"))
            {
                case "plan":
                    {
                        var p = a.Str("plan", "balanced");
                        var (scheme, name) = p switch { "saver" => ("SCHEME_MAX", "절전"), "high" => ("SCHEME_MIN", "고성능"), _ => ("SCHEME_BALANCED", "균형") };
                        Exec("powercfg.exe", "/setactive " + scheme);
                        return "전원 모드: " + name;
                    }
                case "sleep":
                    // 누르는 손이 마우스를 건드려 바로 깨지 않게 잠깐 뒤에
                    new System.Threading.Thread(() => { System.Threading.Thread.Sleep(600); SetSuspendState(false, false, false); }) { IsBackground = true }.Start();
                    return "절전";
                case "restart":
                case "shutdown":
                    {
                        bool re = a.Str("what") == "restart";
                        int min = Math.Clamp(a.Int("min", 0), 0, 24 * 60);
                        Exec("shutdown.exe", (re ? "/r" : "/s") + $" /t {min * 60}");
                        var w = re ? "다시 시작" : "종료";
                        return min > 0 ? $"{min}분 뒤 {w}" : w;
                    }
                case "cancel":
                    Exec("shutdown.exe", "/a", ignoreFail: true);
                    return "예약 취소";
                case "killHung": return KillHung();
            }
            throw new Exception("모르는 전원 동작");
        }

        static void Exec(string exe, string args, bool ignoreFail = false)
        {
            using var p = Process.Start(new ProcessStartInfo(exe, args) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardError = true, RedirectStandardOutput = true });
            if (p == null) throw new Exception(exe + " 실행 실패");
            var err = p.StandardError.ReadToEnd();
            p.WaitForExit(10000);
            if (!ignoreFail && p.ExitCode != 0) throw new Exception(err.Trim() != "" ? err.Trim() : $"{exe} 실패 ({p.ExitCode})");
        }

        /// 화면에 창이 있는데 '응답 없음'인 프로그램 끝내기
        static string KillHung()
        {
            var pids = new HashSet<uint>();
            EnumWindows((h, _) =>
            {
                if (IsWindowVisible(h) && IsHungAppWindow(h))
                {
                    GetWindowThreadProcessId(h, out var pid);
                    if (pid != 0 && pid != (uint)Environment.ProcessId) pids.Add(pid);
                }
                return true;
            }, IntPtr.Zero);
            var names = new List<string>();
            foreach (var pid in pids)
            {
                try
                {
                    using var p = Process.GetProcessById((int)pid);
                    var n = p.ProcessName;
                    p.Kill(true);
                    names.Add(n);
                }
                catch { }
            }
            Log.Write("응답 없는 프로그램 끝냄: " + (names.Count > 0 ? string.Join(", ", names) : "없음"));
            return names.Count > 0 ? "끝냄: " + string.Join(", ", names) : "응답 없는 프로그램 없음";
        }

        delegate bool EnumProc(IntPtr h, IntPtr l);
        [DllImport("user32.dll")] static extern bool EnumWindows(EnumProc f, IntPtr l);
        [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr h);
        [DllImport("user32.dll")] static extern bool IsHungAppWindow(IntPtr h);
        [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
        [DllImport("powrprof.dll")] static extern bool SetSuspendState(bool hibernate, bool force, bool wakeupEventsDisabled);
    }
}
