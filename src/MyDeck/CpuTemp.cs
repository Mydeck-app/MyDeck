using System;
using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Threading;
using Microsoft.Win32;

namespace MyDeck
{
    /// CPU 온도: 윈도우는 그냥은 안 알려 줘서 PawnIO 드라이버로 CPU 온도 레지스터를 읽음.
    /// PawnIO는 관리자만 열 수 있어서, 관리자 권한의 작은 도우미(Program Files의 MyDeckHelper.exe --cpu-temp, AdminHelper 참고)가 읽고
    /// MyDeck은 파이프로 물어봄. 도우미는 작업 스케줄러에 한 번 등록(--cpu-temp-setup, UAC 한 번)해 두고 MyDeck이 켤 때마다 실행.
    /// 도우미는 MyDeck이 꺼지면 바로 같이 꺼짐
    static class CpuTempHelper
    {
        public const string TaskName = "MyDeck CPU 온도";
        static string AskedFile => Path.Combine(Paths.Data, "cputemp.asked");
        static string PawnDir => Path.Combine(AppContext.BaseDirectory, "pawnio");
        static string PipeName => "MyDeck.CpuTemp." + System.Security.Principal.WindowsIdentity.GetCurrent().User!.Value;

        /// PawnIO 설치 폴더 (없으면 null)
        public static string PawnIOInstallDir()
        {
            foreach (var view in new[] { RegistryView.Registry64, RegistryView.Registry32 })
            {
                try
                {
                    using var b = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, view);
                    using var k = b.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\PawnIO");
                    if (k?.GetValue("InstallLocation") is string p && File.Exists(Path.Combine(p, "PawnIOLib.dll"))) return p;
                }
                catch { }
            }
            var def = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "PawnIO");
            return File.Exists(Path.Combine(def, "PawnIOLib.dll")) ? def : null;
        }

        /// 도우미가 등록돼 있는지 (작업 스케줄러)
        public static bool TaskExists()
        {
            try { return AdminHelper.Check(TaskName).exists; } catch { return false; }
        }

        // 도우미에게 물어본 값 (1초 동안 다시 씀: 여러 곳에서 자주 부름)
        static readonly object _lk = new();
        static long _askedAt = -10000, _failAt = -10000;
        static int _temp = -1, _power = -1;
        static void Ask()
        {
            lock (_lk)
            {
                long now = Environment.TickCount64;
                if (now - _askedAt < 1000) return;
                _askedAt = now;
                if (now - _failAt < 3000) { _temp = _power = -1; return; }   // 도우미가 없으면 3초에 한 번만 찾아봄
                try
                {
                    using var c = new NamedPipeClientStream(".", PipeName, PipeDirection.In);
                    c.Connect(50);
                    var b = new byte[8]; int got = 0;
                    while (got < 8) { int r = c.Read(b, got, 8 - got); if (r <= 0) break; got += r; }
                    if (got < 8) throw new IOException();
                    _temp = BitConverter.ToInt32(b, 0); _power = BitConverter.ToInt32(b, 4);
                }
                catch { _temp = _power = -1; _failAt = now; }
            }
        }

        /// 지금 온도 값. 없으면 -1
        public static int Read() { Ask(); return _temp; }

        /// 지금 CPU 전력 (W). 없으면 -1
        public static int ReadPower() { Ask(); return _power; }

        static DateTime _startAt, _taskAt; static bool _hasTask;
        /// 등록된 도우미를 켬 (관리자 권한 없이 됨: 등록할 때 '가장 높은 권한'으로 해 둠). 1분에 한 번까지만
        public static void EnsureRunning()
        {
            if ((DateTime.Now - _startAt).TotalSeconds < 60) return;
            _startAt = DateTime.Now;
            System.Threading.Tasks.Task.Run(() =>
            {
                try
                {
                    // 등록 안 돼 있으면 10분에 한 번만 다시 확인 (켜기 버튼을 누르면 바로)
                    if (!_hasTask && (DateTime.Now - _taskAt).TotalMinutes < 10) return;
                    _taskAt = DateTime.Now;
                    var (exists, ok) = AdminHelper.Check(TaskName);
                    _hasTask = exists;
                    if (ok) { AdminHelper.Run("schtasks.exe", $"/run /tn \"{TaskName}\""); return; }
                    // 처음이거나 예전 방식(MyDeck 폴더의 파일을 관리자로 실행) · 옛 도우미면 한 번만 물어봄. '아니요'면 온도 버튼을 눌러 켤 수 있음
                    string mark = "p" + AdminHelper.Protocol;
                    string asked = File.Exists(AskedFile) ? File.ReadAllText(AskedFile).Trim() : null;
                    if (exists ? asked == mark : asked != null) return;
                    lock (AdminHelper.Asking)
                    {
                        if (AdminHelper.Check(TaskName).ok) { AdminHelper.Run("schtasks.exe", $"/run /tn \"{TaskName}\""); return; }
                        File.WriteAllText(AskedFile, mark);
                        Log.Write(exists ? "CPU 온도: 새 도우미로 바꾸려고 다시 물어봄" : "CPU 온도: 처음이라 켜기 물어봄");
                        if (!StartSetup(true)) Log.Write("CPU 온도: 취소됨");
                    }
                }
                catch { }
            });
        }

        /// '켜기' 버튼: 관리자 권한으로 이 프로그램을 --cpu-temp-setup으로 실행 (UAC 창이 뜸)
        public static bool StartSetup(bool wait = false)
        {
            try
            {
                var p = Process.Start(new ProcessStartInfo(Environment.ProcessPath!, "--cpu-temp-setup") { UseShellExecute = true, Verb = "runas" });
                if (p == null) return false;
                var done = System.Threading.Tasks.Task.Run(() => { p.WaitForExit(); Log.Write($"CPU 온도 설정 끝 ({p.ExitCode})"); _startAt = default; _taskAt = default; _failAt = -10000; EnsureRunning(); });
                if (wait) done.Wait(120000);
                return true;
            }
            catch (System.ComponentModel.Win32Exception) { return false; }   // UAC에서 '아니요'
        }

        /// (관리자) PawnIO가 없으면 같이 들어 있는 설치 파일로 설치하고, 도우미를 Program Files에 복사해 작업 스케줄러에 등록
        public static int Setup()
        {
            try
            {
                if (PawnIOInstallDir() == null)
                {
                    var setup = Path.Combine(PawnDir, "PawnIO_setup.exe");
                    if (!File.Exists(setup)) return 2;
                    var (code, _) = AdminHelper.Run(setup, "-install -silent", 120000);
                    if (code != 0 && code != 3010) return 3;   // 3010 = 다시 시작 필요 (그래도 대개 바로 됨)
                }
                var err = AdminHelper.Install();
                if (err != null) { Log.Write("CPU 온도 도우미 설치 실패: " + err); return 5; }
                return AdminHelper.Register(TaskName, AdminHelper.TaskXml("MyDeck: CPU 온도 읽기 (PawnIO)", "--cpu-temp", 7));
            }
            catch (Exception e) { Log.Write("CPU 온도 도우미 설치 실패: " + e.Message); return 1; }
        }
    }
}
