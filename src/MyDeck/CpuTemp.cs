using System;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using Microsoft.Win32;

namespace MyDeck
{
    /// CPU 온도: 윈도우는 그냥은 안 알려 줘서 PawnIO 드라이버로 CPU 온도 레지스터를 읽음.
    /// PawnIO는 관리자만 열 수 있어서, 관리자 권한의 작은 도우미(MyDeck.exe --cpu-temp)가 읽어 data\cputemp.txt에 적고
    /// MyDeck은 그 파일을 읽음. 도우미는 작업 스케줄러에 한 번 등록(--cpu-temp-setup, UAC 한 번)해 두고 MyDeck이 켤 때마다 실행.
    /// 도우미는 MyDeck이 꺼지면 바로 같이 꺼짐 (업데이트 때 파일이 잠기지 않게).
    static class CpuTempHelper
    {
        public const string TaskName = "MyDeck CPU 온도";
        public static string TempFile => Path.Combine(Paths.Data, "cputemp.txt");
        /// CPU 패키지 전력 (W): 도우미가 에너지 카운터 차이로 계산해 적음
        public static string PowerFile => Path.Combine(Paths.Data, "cpupower.txt");
        static string AskedFile => Path.Combine(Paths.Data, "cputemp.asked");
        static string PawnDir => Path.Combine(AppContext.BaseDirectory, "pawnio");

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
            try { var (code, _) = Run("schtasks.exe", $"/query /tn \"{TaskName}\""); return code == 0; } catch { return false; }
        }

        /// 지금 온도 값 (도우미가 최근 6초 안에 적은 것만). 없으면 -1
        public static int Read()
        {
            try
            {
                var f = new FileInfo(TempFile);
                if (!f.Exists || (DateTime.Now - f.LastWriteTime).TotalSeconds > 6) return -1;
                return int.TryParse(File.ReadAllText(f.FullName).Trim(), out var t) ? t : -1;
            }
            catch { return -1; }
        }

        /// 지금 CPU 전력 (W, 최근 6초 안 값만). 없으면 -1
        public static int ReadPower()
        {
            try
            {
                var f = new FileInfo(PowerFile);
                if (!f.Exists || (DateTime.Now - f.LastWriteTime).TotalSeconds > 6) return -1;
                return int.TryParse(File.ReadAllText(f.FullName).Trim(), out var w) ? w : -1;
            }
            catch { return -1; }
        }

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
                    _hasTask = TaskExists();
                    if (_hasTask) Run("schtasks.exe", $"/run /tn \"{TaskName}\"");
                    else if (!File.Exists(AskedFile))
                    {
                        // 온도 버튼이 처음 보이면 한 번만 물어봄 (윈도우 확인 창). '아니요'면 다시 안 묻고 온도 버튼을 눌러 켤 수 있음
                        File.WriteAllText(AskedFile, DateTime.Now.ToString("s"));
                        Log.Write("CPU 온도: 처음이라 켜기 물어봄");
                        if (!StartSetup()) Log.Write("CPU 온도: 취소됨");
                    }
                }
                catch { }
            });
        }

        /// '켜기' 버튼: 관리자 권한으로 이 프로그램을 --cpu-temp-setup으로 실행 (UAC 창이 뜸)
        public static bool StartSetup()
        {
            try
            {
                var p = Process.Start(new ProcessStartInfo(Environment.ProcessPath!, "--cpu-temp-setup") { UseShellExecute = true, Verb = "runas" });
                if (p == null) return false;
                System.Threading.Tasks.Task.Run(() => { p.WaitForExit(); Log.Write($"CPU 온도 설정 끝 ({p.ExitCode})"); _startAt = default; _taskAt = default; EnsureRunning(); });
                return true;
            }
            catch (System.ComponentModel.Win32Exception) { return false; }   // UAC에서 '아니요'
        }

        /// (관리자) PawnIO가 없으면 같이 들어 있는 설치 파일로 설치하고, 도우미를 작업 스케줄러에 등록
        public static int Setup()
        {
            try
            {
                if (PawnIOInstallDir() == null)
                {
                    var setup = Path.Combine(PawnDir, "PawnIO_setup.exe");
                    if (!File.Exists(setup)) return 2;
                    var (code, _) = Run(setup, "-install -silent", 120000);
                    if (code != 0 && code != 3010) return 3;   // 3010 = 다시 시작 필요 (그래도 대개 바로 됨)
                }
                var xml = Path.Combine(Path.GetTempPath(), "mydeck-cputemp.xml");
                File.WriteAllText(xml, TaskXml(), System.Text.Encoding.Unicode);
                var (c2, _) = Run("schtasks.exe", $"/create /tn \"{TaskName}\" /xml \"{xml}\" /f");
                try { File.Delete(xml); } catch { }
                if (c2 != 0) return 4;
                Run("schtasks.exe", $"/run /tn \"{TaskName}\"");
                return 0;
            }
            catch { return 1; }
        }

        /// 작업: 지금 사용자로, 가장 높은 권한, 로그인 필요 없음 X(로그인한 동안만), 배터리여도 실행, 시간 제한 없음, 트리거 없음(MyDeck이 켤 때 실행)
        static string TaskXml()
        {
            string user = System.Security.Principal.WindowsIdentity.GetCurrent().Name;
            string esc(string s) => System.Security.SecurityElement.Escape(s);
            return $@"<?xml version=""1.0"" encoding=""UTF-16""?>
<Task version=""1.2"" xmlns=""http://schemas.microsoft.com/windows/2004/02/mit/task"">
  <RegistrationInfo><Description>MyDeck: CPU 온도 읽기 (PawnIO)</Description></RegistrationInfo>
  <Principals><Principal id=""Author""><UserId>{esc(user)}</UserId><LogonType>InteractiveToken</LogonType><RunLevel>HighestAvailable</RunLevel></Principal></Principals>
  <Settings>
    <MultipleInstancesPolicy>IgnoreNew</MultipleInstancesPolicy>
    <DisallowStartIfOnBatteries>false</DisallowStartIfOnBatteries>
    <StopIfGoingOnBatteries>false</StopIfGoingOnBatteries>
    <ExecutionTimeLimit>PT0S</ExecutionTimeLimit>
    <AllowHardTerminate>true</AllowHardTerminate>
    <StartWhenAvailable>false</StartWhenAvailable>
    <IdleSettings><StopOnIdleEnd>false</StopOnIdleEnd><RestartOnIdle>false</RestartOnIdle></IdleSettings>
    <Priority>7</Priority>
  </Settings>
  <Actions Context=""Author""><Exec><Command>{esc(Environment.ProcessPath!)}</Command><Arguments>--cpu-temp</Arguments></Exec></Actions>
</Task>";
        }

        /// (관리자) 도우미: 2초마다 온도를 파일에 적음. MyDeck이 꺼지면 같이 끝
        public static int RunHelper()
        {
            using var one = new Mutex(true, "MyDeck.CpuTemp", out bool first);
            if (!first) return 0;
            string dir = PawnIOInstallDir();
            if (dir == null) return 2;
            NativeLibrary.TryLoad(Path.Combine(dir, "PawnIOLib.dll"), out var lib);
            if (lib == IntPtr.Zero) return 2;
            var open = Marshal.GetDelegateForFunctionPointer<OpenFn>(NativeLibrary.GetExport(lib, "pawnio_open"));
            var load = Marshal.GetDelegateForFunctionPointer<LoadFn>(NativeLibrary.GetExport(lib, "pawnio_load"));
            var exec = Marshal.GetDelegateForFunctionPointer<ExecFn>(NativeLibrary.GetExport(lib, "pawnio_execute"));
            var close = Marshal.GetDelegateForFunctionPointer<CloseFn>(NativeLibrary.GetExport(lib, "pawnio_close"));
            bool amd = IsAmd();
            var blob = File.ReadAllBytes(Path.Combine(PawnDir, amd ? "AMDFamily17.bin" : "IntelMSR.bin"));
            if (open(out var h) != 0) return 3;
            try
            {
                if (load(h, blob, (UIntPtr)blob.Length) != 0) return 4;
                // PCI 설정 공간을 쓰는 다른 프로그램(하드웨어 모니터 등)과 겹치지 않게 (PawnIO 모듈 설명대로)
                using var pci = new Mutex(false, @"Global\Access_PCI");
                var inp = new ulong[1]; var outp = new ulong[1];
                long next = 0;
                // 전력: 에너지 카운터(AMD 0xC001029B · 인텔 0x611)를 2초 간격으로 읽어 차이 ÷ 시간. 단위는 AMD 0xC0010299 · 인텔 0x606 [12:8]
                double eUnit = 0; uint lastE = 0; long lastT = 0;
                inp[0] = amd ? 0xC0010299u : 0x606u;
                if (exec(h, "ioctl_read_msr", inp, (UIntPtr)1, outp, (UIntPtr)1, out _) == 0) eUnit = 1.0 / (1L << (int)((outp[0] >> 8) & 0x1F));
                while (Mutex.TryOpenExisting("MyDeck.SingleInstance", out var m))   // MyDeck이 켜져 있는 동안
                {
                    m.Dispose();
                    if (Environment.TickCount64 >= next)
                    {
                        next = Environment.TickCount64 + 2000;
                        int t = -1;
                        if (amd)
                        {
                            // Tctl: SMN 0x59800, [31:21] × 0.125 °C, 범위 선택 비트면 -49
                            bool got = false;
                            try { got = pci.WaitOne(50); } catch (AbandonedMutexException) { got = true; }
                            try { inp[0] = 0x59800; if (exec(h, "ioctl_read_smn", inp, (UIntPtr)1, outp, (UIntPtr)1, out _) == 0) { uint v = (uint)outp[0]; double c = (v >> 21) * 0.125; if ((v & 0x80000) != 0 || (v & 0x30000) == 0x30000) c -= 49; t = (int)Math.Round(c); } }
                            finally { if (got) pci.ReleaseMutex(); }
                        }
                        else
                        {
                            // 인텔: 패키지 온도 = TjMax(0x1A2 [23:16]) - 읽은 값(0x1B1 [22:16])
                            inp[0] = 0x1A2;
                            if (exec(h, "ioctl_read_msr", inp, (UIntPtr)1, outp, (UIntPtr)1, out _) == 0)
                            {
                                int tj = (int)((outp[0] >> 16) & 0xFF); if (tj == 0) tj = 100;
                                inp[0] = 0x1B1;
                                if (exec(h, "ioctl_read_msr", inp, (UIntPtr)1, outp, (UIntPtr)1, out _) == 0) t = tj - (int)((outp[0] >> 16) & 0x7F);
                            }
                        }
                        if (t > 0 && t < 130) { try { var tmp = TempFile + ".tmp"; File.WriteAllText(tmp, t.ToString()); File.Move(tmp, TempFile, true); } catch { } }
                        if (eUnit > 0)
                        {
                            inp[0] = amd ? 0xC001029Bu : 0x611u;
                            if (exec(h, "ioctl_read_msr", inp, (UIntPtr)1, outp, (UIntPtr)1, out _) == 0)
                            {
                                uint e = (uint)outp[0]; long now = Environment.TickCount64;
                                if (lastT > 0 && now > lastT)
                                {
                                    double w = unchecked(e - lastE) * eUnit / ((now - lastT) / 1000.0);
                                    if (w >= 0 && w < 1000) { try { var tmp = PowerFile + ".tmp"; File.WriteAllText(tmp, ((int)Math.Round(w)).ToString()); File.Move(tmp, PowerFile, true); } catch { } }
                                }
                                lastE = e; lastT = now;
                            }
                        }
                    }
                    Thread.Sleep(250);
                }
                return 0;
            }
            finally { close(h); }
        }

        static bool IsAmd()
        {
            try { using var k = Registry.LocalMachine.OpenSubKey(@"HARDWARE\DESCRIPTION\System\CentralProcessor\0"); return (k?.GetValue("VendorIdentifier") as string)?.Contains("AMD") == true; }
            catch { return false; }
        }

        static (int, string) Run(string exe, string args, int timeout = 15000)
        {
            using var p = Process.Start(new ProcessStartInfo(exe, args) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true })!;
            var o = p.StandardOutput.ReadToEndAsync();
            if (!p.WaitForExit(timeout)) { try { p.Kill(); } catch { } return (-1, ""); }
            return (p.ExitCode, o.Result);
        }

        [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int OpenFn(out IntPtr h);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int LoadFn(IntPtr h, byte[] blob, UIntPtr size);
        [UnmanagedFunctionPointer(CallingConvention.StdCall, CharSet = CharSet.Ansi)] delegate int ExecFn(IntPtr h, string name, ulong[] inp, UIntPtr inSize, [Out] ulong[] outp, UIntPtr outSize, out UIntPtr ret);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int CloseFn(IntPtr h);
    }
}
