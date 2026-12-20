using System;
using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text;
using System.Threading;
using Microsoft.Win32;

namespace MyDeckHelper
{
    /// 관리자 권한 도우미. MyDeck이 '켜기'(UAC 한 번)를 누르면 Program Files\MyDeck Helper 에 복사하고 작업 스케줄러에 등록함.
    /// 일반 권한 프로그램은 이 파일을 바꿀 수 없으므로, 관리자 권한으로 도는 건 이 파일뿐 (MyDeck 폴더의 파일은 관리자로 안 돎)
    ///  --input --client "MyDeck.exe 경로" : 관리자 권한 창에도 마우스 · 키 입력 (파이프로 받은 INPUT을 SendInput)
    ///  --cpu-temp : CPU 온도 · 전력 (PawnIO). 파이프에 연결하면 8바이트(온도, 전력)를 돌려줌
    /// MyDeck이 꺼지면 같이 꺼짐
    static class Program
    {
        /// MyDeck과 맞춰야 하는 번호. 도우미 동작이 바뀌면 올림 → MyDeck이 다시 설치를 물어봄
        public const int Protocol = 3;   // 3 = 화면 배율을 아는 채로 커서 자리 정하기

        static string Sid => WindowsIdentity.GetCurrent().User!.Value;

        static int Main(string[] args)
        {
            // 꼭 처음에: 배율을 모르는 프로그램의 SetCursorPos는 윈도우가 좌표를 배율만큼 늘림 (150% 모니터에서 커서가 1.5배 먼 곳으로 감)
            SetProcessDpiAwarenessContext(-4);   // PerMonitorV2 (MyDeck과 같게)
            try
            {
                if (Array.IndexOf(args, "--input") >= 0) return Input(Arg(args, "--client"));
                if (Array.IndexOf(args, "--cpu-temp") >= 0) return Cpu();
            }
            catch { return 1; }
            return 2;
        }

        static string Arg(string[] a, string name) { int i = Array.IndexOf(a, name); return i >= 0 && i + 1 < a.Length ? a[i + 1] : null; }

        /// MyDeck이 꺼지면 이 프로세스도 끝냄
        static void WatchDeck()
        {
            new Thread(() =>
            {
                while (Mutex.TryOpenExisting("MyDeck.SingleInstance", out var m)) { m.Dispose(); Thread.Sleep(2000); }
                Environment.Exit(0);
            }) { IsBackground = true }.Start();
        }

        /// 이 사용자만 열 수 있고, 일반 권한(무결성 '보통')에서도 열리는 파이프
        static NamedPipeServerStream Pipe(string name, PipeDirection dir, int max)
        {
            var sec = new PipeSecurity();
            sec.AddAccessRule(new PipeAccessRule(WindowsIdentity.GetCurrent().User!, PipeAccessRights.ReadWrite | PipeAccessRights.CreateNewInstance, AccessControlType.Allow));
            var srv = NamedPipeServerStreamAcl.Create(name, dir, max, PipeTransmissionMode.Byte, PipeOptions.None, 0, 0, sec);
            SetMediumLabel(srv.SafePipeHandle.DangerousGetHandle());
            return srv;
        }

        // ---------- 입력 ----------
        static int Input(string client)
        {
            if (string.IsNullOrEmpty(client)) return 2;
            using var one = new Mutex(true, "MyDeck.InputHelper", out bool first);
            if (!first) return 0;
            WatchDeck();
            string name = "MyDeck.Input." + Sid;
            while (true)
            {
                using var srv = Pipe(name, PipeDirection.In, 1);
                try { srv.WaitForConnection(); } catch { Thread.Sleep(500); continue; }
                // 연결한 게 등록할 때 정한 MyDeck.exe 인지
                if (!GetNamedPipeClientProcessId(srv.SafePipeHandle.DangerousGetHandle(), out uint pid) || !SameExe(pid, client)) { try { srv.Disconnect(); } catch { } continue; }
                Serve(srv);
            }
        }

        static bool SameExe(uint pid, string exe)
        {
            try { using var p = Process.GetProcessById((int)pid); return string.Equals(p.MainModule?.FileName, exe, StringComparison.OrdinalIgnoreCase); }
            catch { return false; }
        }

        static void Serve(Stream s)
        {
            var head = new byte[9];
            var data = new byte[64 * 1024];
            try
            {
                while (true)
                {
                    if (!ReadAll(s, head, 9)) return;
                    if (head[0] == 1)
                    {
                        int n = BitConverter.ToInt32(head, 1), size = BitConverter.ToInt32(head, 5);
                        if (n <= 0 || n > 256 || size < 24 || size > 64) return;
                        if (!ReadAll(s, data, n * size)) return;
                        unsafe { fixed (byte* p = data) SendInput((uint)n, (IntPtr)p, size); }
                    }
                    else if (head[0] == 2) SetCursorPos(BitConverter.ToInt32(head, 1), BitConverter.ToInt32(head, 5));
                    else if (head[0] == 0) { }   // 살아 있는지
                    else return;
                }
            }
            catch { }
        }

        static bool ReadAll(Stream s, byte[] b, int n)
        {
            int got = 0;
            while (got < n) { int r = s.Read(b, got, n - got); if (r <= 0) return false; got += r; }
            return true;
        }

        // ---------- CPU 온도 · 전력 ----------
        static volatile int _temp = -1, _power = -1;

        static unsafe int Cpu()
        {
            using var one = new Mutex(true, "MyDeck.CpuTemp", out bool first);
            if (!first) return 0;
            string dir = PawnIODir();
            if (dir == null) return 2;
            if (!NativeLibrary.TryLoad(Path.Combine(dir, "PawnIOLib.dll"), out var lib)) return 2;
            var open = (delegate* unmanaged[Stdcall]<IntPtr*, int>)NativeLibrary.GetExport(lib, "pawnio_open");
            var load = (delegate* unmanaged[Stdcall]<IntPtr, byte*, UIntPtr, int>)NativeLibrary.GetExport(lib, "pawnio_load");
            var exec = (delegate* unmanaged[Stdcall]<IntPtr, byte*, ulong*, UIntPtr, ulong*, UIntPtr, UIntPtr*, int>)NativeLibrary.GetExport(lib, "pawnio_execute");
            var close = (delegate* unmanaged[Stdcall]<IntPtr, int>)NativeLibrary.GetExport(lib, "pawnio_close");
            bool amd = IsAmd();
            // 모듈 파일은 이 도우미 옆(관리자만 바꿀 수 있는 곳)에 같이 복사돼 있음
            var blob = File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, amd ? "AMDFamily17.bin" : "IntelMSR.bin"));
            IntPtr hp;
            if (open(&hp) != 0) return 3;
            IntPtr h = hp;
            try
            {
                fixed (byte* bp = blob) if (load(h, bp, (UIntPtr)blob.Length) != 0) return 4;
                WatchDeck();
                new Thread(CpuPipe) { IsBackground = true }.Start();
                // PCI 설정 공간을 쓰는 다른 프로그램(하드웨어 모니터 등)과 겹치지 않게 (PawnIO 모듈 설명대로)
                using var pci = new Mutex(false, @"Global\Access_PCI");
                byte[] msr = Encoding.ASCII.GetBytes("ioctl_read_msr\0"), smn = Encoding.ASCII.GetBytes("ioctl_read_smn\0");
                ulong outp;
                bool Read(byte[] fn, ulong reg, out ulong v)
                {
                    ulong i = reg, o = 0; UIntPtr r; int code;
                    fixed (byte* f = fn) code = exec(h, f, &i, (UIntPtr)1, &o, (UIntPtr)1, &r);
                    v = o; return code == 0;
                }
                // 전력: 에너지 카운터(AMD 0xC001029B · 인텔 0x611)를 2초 간격으로 읽어 차이 ÷ 시간. 단위는 AMD 0xC0010299 · 인텔 0x606 [12:8]
                double eUnit = 0; uint lastE = 0; long lastT = 0;
                if (Read(msr, amd ? 0xC0010299u : 0x606u, out outp)) eUnit = 1.0 / (1L << (int)((outp >> 8) & 0x1F));
                while (true)
                {
                    int t = -1;
                    if (amd)
                    {
                        // Tctl: SMN 0x59800, [31:21] × 0.125 °C, 범위 선택 비트면 -49
                        bool got = false;
                        try { got = pci.WaitOne(50); } catch (AbandonedMutexException) { got = true; }
                        try { if (Read(smn, 0x59800, out outp)) { uint v = (uint)outp; double c = (v >> 21) * 0.125; if ((v & 0x80000) != 0 || (v & 0x30000) == 0x30000) c -= 49; t = (int)Math.Round(c); } }
                        finally { if (got) pci.ReleaseMutex(); }
                    }
                    else if (Read(msr, 0x1A2, out outp))
                    {
                        // 인텔: 패키지 온도 = TjMax(0x1A2 [23:16]) - 읽은 값(0x1B1 [22:16])
                        int tj = (int)((outp >> 16) & 0xFF); if (tj == 0) tj = 100;
                        if (Read(msr, 0x1B1, out outp)) t = tj - (int)((outp >> 16) & 0x7F);
                    }
                    _temp = t > 0 && t < 130 ? t : -1;
                    if (eUnit > 0 && Read(msr, amd ? 0xC001029Bu : 0x611u, out outp))
                    {
                        uint e = (uint)outp; long now = Environment.TickCount64;
                        if (lastT > 0 && now > lastT)
                        {
                            double w = unchecked(e - lastE) * eUnit / ((now - lastT) / 1000.0);
                            _power = w >= 0 && w < 1000 ? (int)Math.Round(w) : -1;
                        }
                        lastE = e; lastT = now;
                    }
                    Thread.Sleep(2000);
                }
            }
            finally { close(h); }
        }

        /// 연결하면 온도 · 전력(각 4바이트)을 보내고 끊음. 파일을 쓰지 않음 (일반 권한 폴더에 관리자가 쓰지 않게)
        static void CpuPipe()
        {
            string name = "MyDeck.CpuTemp." + Sid;
            while (true)
            {
                try
                {
                    using var srv = Pipe(name, PipeDirection.Out, 4);
                    srv.WaitForConnection();
                    var b = new byte[8];
                    BitConverter.TryWriteBytes(b.AsSpan(0), _temp);
                    BitConverter.TryWriteBytes(b.AsSpan(4), _power);
                    srv.Write(b, 0, 8); srv.Flush();
                    try { srv.WaitForPipeDrain(); } catch { }
                }
                catch { Thread.Sleep(200); }
            }
        }

        static string PawnIODir()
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

        static bool IsAmd()
        {
            try { using var k = Registry.LocalMachine.OpenSubKey(@"HARDWARE\DESCRIPTION\System\CentralProcessor\0"); return (k?.GetValue("VendorIdentifier") as string)?.Contains("AMD") == true; }
            catch { return false; }
        }

        // 파이프에 '보통' 무결성 표시 (관리자가 만든 것도 일반 권한이 열 수 있게)
        static void SetMediumLabel(IntPtr h)
        {
            if (!ConvertStringSecurityDescriptorToSecurityDescriptorW("S:(ML;;NW;;;ME)", 1, out var sd, out _)) return;
            try
            {
                if (GetSecurityDescriptorSacl(sd, out bool present, out var sacl, out _) && present)
                    SetSecurityInfo(h, 1, 0x10, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, sacl);
            }
            finally { LocalFree(sd); }
        }

        [DllImport("user32.dll")] static extern uint SendInput(uint n, IntPtr inputs, int size);
        [DllImport("user32.dll")] static extern bool SetCursorPos(int x, int y);
        [DllImport("user32.dll")] static extern bool SetProcessDpiAwarenessContext(nint ctx);
        [DllImport("kernel32.dll")] static extern bool GetNamedPipeClientProcessId(IntPtr pipe, out uint pid);
        [DllImport("advapi32.dll", CharSet = CharSet.Unicode)] static extern bool ConvertStringSecurityDescriptorToSecurityDescriptorW(string s, uint rev, out IntPtr sd, out uint size);
        [DllImport("advapi32.dll")] static extern bool GetSecurityDescriptorSacl(IntPtr sd, out bool present, out IntPtr sacl, out bool defaulted);
        [DllImport("advapi32.dll")] static extern uint SetSecurityInfo(IntPtr h, int type, uint info, IntPtr owner, IntPtr group, IntPtr dacl, IntPtr sacl);
        [DllImport("kernel32.dll")] static extern IntPtr LocalFree(IntPtr p);
    }
}
