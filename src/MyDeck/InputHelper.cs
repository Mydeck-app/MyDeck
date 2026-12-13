using System;
using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Threading;

namespace MyDeck
{
    /// 관리자 권한 입력 도우미: 작업 관리자처럼 관리자 권한으로 뜬 창이 앞에 있으면, 일반 권한 MyDeck의 마우스 · 키 입력(SendInput)을 윈도우가 막음.
    /// 그래서 관리자 권한의 작은 도우미(MyDeck.exe --input-helper)가 MyDeck 대신 입력을 넣음. 작업 스케줄러에 한 번 등록(--input-helper-setup, UAC 한 번)
    /// MyDeck만 쓰게: 연결한 프로그램이 이 MyDeck.exe 인지 확인. MyDeck이 꺼지면 같이 꺼짐. UAC 확인 화면(보안 데스크톱)은 여전히 안 됨
    static class InputHelper
    {
        public const string TaskName = "MyDeck 입력 도우미";
        static string AskedFile => Path.Combine(Paths.Data, "inputhelper.asked");
        static string PipeName => "MyDeck.Input." + WindowsIdentity.GetCurrent().User!.Value;

        // ---------- MyDeck 쪽 ----------
        static NamedPipeClientStream _pipe;
        static readonly object _lk = new();
        static long _retryAt;
        static bool _hasTask, _logged;
        static DateTime _taskAt;

        /// 도우미가 켜져 연결돼 있는지
        public static bool Connected { get { lock (_lk) return _pipe?.IsConnected == true; } }
        /// 등록돼 있는지 (켜기 버튼 표시용, 10초마다만 다시 확인)
        public static bool Registered
        {
            get
            {
                if ((DateTime.Now - _taskAt).TotalSeconds > 10) { _taskAt = DateTime.Now; try { _hasTask = Run("schtasks.exe", $"/query /tn \"{TaskName}\"") == 0; } catch { _hasTask = false; } }
                return _hasTask;
            }
        }

        /// MyDeck이 켜질 때: 등록돼 있으면 도우미를 켬 (관리자 확인 없이: 등록할 때 '가장 높은 권한'으로 해 둠)
        public static void Start()
        {
            System.Threading.Tasks.Task.Run(() =>
            {
                try
                {
                    if (Registered) Run("schtasks.exe", $"/run /tn \"{TaskName}\"");
                    else if (!File.Exists(AskedFile))
                    {
                        // 처음 한 번만 알아서 물어봄 (윈도우 확인 창, 켜진 뒤 조금 있다가). '아니요'면 다시 안 묻고 설정 › 앱에서 켤 수 있음
                        Thread.Sleep(8000);
                        File.WriteAllText(AskedFile, DateTime.Now.ToString("s"));
                        Log.Write("입력 도우미: 처음이라 켜기 물어봄");
                        if (!StartSetup()) Log.Write("입력 도우미: 취소됨");
                    }
                }
                catch { }
            });
        }

        /// 입력 넣기 (INPUT 배열 그대로). 도우미가 없으면 false → 부르는 쪽이 직접 SendInput
        public static bool TrySend<T>(T[] inputs) where T : unmanaged
        {
            var bytes = MemoryMarshal.AsBytes(inputs.AsSpan());
            var buf = new byte[9 + bytes.Length];
            buf[0] = 1;
            BitConverter.TryWriteBytes(buf.AsSpan(1), inputs.Length);
            BitConverter.TryWriteBytes(buf.AsSpan(5), Marshal.SizeOf<T>());
            bytes.CopyTo(buf.AsSpan(9));
            return Write(buf);
        }
        /// 도우미가 켜져 있는지 (연결해 봄)
        public static bool Ping() => Write(new byte[9]);
        public static bool TrySetCursor(int x, int y)
        {
            var buf = new byte[9]; buf[0] = 2;
            BitConverter.TryWriteBytes(buf.AsSpan(1), x); BitConverter.TryWriteBytes(buf.AsSpan(5), y);
            return Write(buf);
        }

        static bool Write(byte[] buf)
        {
            lock (_lk)
            {
                if (_pipe == null || !_pipe.IsConnected)
                {
                    if (Environment.TickCount64 < _retryAt) return false;
                    _retryAt = Environment.TickCount64 + 3000;   // 없으면 3초에 한 번만 찾아봄
                    try { _pipe?.Dispose(); } catch { }
                    _pipe = null;
                    try
                    {
                        var p = new NamedPipeClientStream(".", PipeName, PipeDirection.Out);
                        p.Connect(20);
                        _pipe = p;
                        if (!_logged) { _logged = true; Log.Write("입력 도우미 연결됨 (관리자 창에도 입력)"); }
                    }
                    catch { return false; }
                }
                try { _pipe.Write(buf, 0, buf.Length); _pipe.Flush(); return true; }
                catch { try { _pipe.Dispose(); } catch { } _pipe = null; return false; }
            }
        }

        /// '켜기': 관리자 권한으로 --input-helper-setup (UAC 창)
        public static bool StartSetup()
        {
            try
            {
                var p = Process.Start(new ProcessStartInfo(Environment.ProcessPath!, "--input-helper-setup") { UseShellExecute = true, Verb = "runas" });
                if (p == null) return false;
                System.Threading.Tasks.Task.Run(() => { p.WaitForExit(); Log.Write($"입력 도우미 설정 끝 ({p.ExitCode})"); _taskAt = default; _retryAt = 0; });
                return true;
            }
            catch (System.ComponentModel.Win32Exception) { return false; }   // UAC에서 '아니요'
        }

        // ---------- 관리자 쪽 ----------
        /// (관리자) 작업 스케줄러에 등록하고 바로 켬
        public static int Setup()
        {
            try
            {
                var xml = Path.Combine(Path.GetTempPath(), "mydeck-input.xml");
                File.WriteAllText(xml, TaskXml(), System.Text.Encoding.Unicode);
                int c = Run("schtasks.exe", $"/create /tn \"{TaskName}\" /xml \"{xml}\" /f");
                try { File.Delete(xml); } catch { }
                if (c != 0) return 4;
                Run("schtasks.exe", $"/run /tn \"{TaskName}\"");
                return 0;
            }
            catch { return 1; }
        }

        static string TaskXml()
        {
            string user = WindowsIdentity.GetCurrent().Name;
            string esc(string s) => System.Security.SecurityElement.Escape(s);
            return $@"<?xml version=""1.0"" encoding=""UTF-16""?>
<Task version=""1.2"" xmlns=""http://schemas.microsoft.com/windows/2004/02/mit/task"">
  <RegistrationInfo><Description>MyDeck: 관리자 권한 창에도 마우스 · 키 입력</Description></RegistrationInfo>
  <Principals><Principal id=""Author""><UserId>{esc(user)}</UserId><LogonType>InteractiveToken</LogonType><RunLevel>HighestAvailable</RunLevel></Principal></Principals>
  <Settings>
    <MultipleInstancesPolicy>IgnoreNew</MultipleInstancesPolicy>
    <DisallowStartIfOnBatteries>false</DisallowStartIfOnBatteries>
    <StopIfGoingOnBatteries>false</StopIfGoingOnBatteries>
    <ExecutionTimeLimit>PT0S</ExecutionTimeLimit>
    <AllowHardTerminate>true</AllowHardTerminate>
    <StartWhenAvailable>false</StartWhenAvailable>
    <IdleSettings><StopOnIdleEnd>false</StopOnIdleEnd><RestartOnIdle>false</RestartOnIdle></IdleSettings>
    <Priority>4</Priority>
  </Settings>
  <Actions Context=""Author""><Exec><Command>{esc(Environment.ProcessPath!)}</Command><Arguments>--input-helper</Arguments></Exec></Actions>
</Task>";
        }

        /// (관리자) 도우미: 파이프로 받은 입력을 넣음. MyDeck이 꺼지면 끝
        public static int RunHelper()
        {
            using var one = new Mutex(true, "MyDeck.InputHelper", out bool first);
            if (!first) return 0;
            string me = Environment.ProcessPath!;
            var watch = new Thread(() =>
            {
                while (Mutex.TryOpenExisting("MyDeck.SingleInstance", out var m)) { m.Dispose(); Thread.Sleep(2000); }
                Environment.Exit(0);
            }) { IsBackground = true };
            watch.Start();
            while (true)
            {
                // 이 사용자만 열 수 있게 (일반 권한 MyDeck이 들어올 수 있도록 무결성 수준은 '보통'으로)
                var sec = new PipeSecurity();
                sec.AddAccessRule(new PipeAccessRule(WindowsIdentity.GetCurrent().User!, PipeAccessRights.ReadWrite | PipeAccessRights.CreateNewInstance, AccessControlType.Allow));
                using var srv = NamedPipeServerStreamAcl.Create(PipeName, PipeDirection.In, 1, PipeTransmissionMode.Byte, PipeOptions.None, 0, 0, sec);
                SetMediumLabel(srv.SafePipeHandle.DangerousGetHandle());
                try { srv.WaitForConnection(); } catch { Thread.Sleep(500); continue; }
                // 연결한 게 이 MyDeck.exe 인지
                if (!GetNamedPipeClientProcessId(srv.SafePipeHandle.DangerousGetHandle(), out uint pid) || !SameExe(pid, me)) { try { srv.Disconnect(); } catch { } continue; }
                Serve(srv);
            }
        }

        static bool SameExe(uint pid, string me)
        {
            try { using var p = Process.GetProcessById((int)pid); return string.Equals(p.MainModule?.FileName, me, StringComparison.OrdinalIgnoreCase); }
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
                        int len = n * size;
                        if (!ReadAll(s, data, len)) return;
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

        // 파이프에 '보통' 무결성 표시 (관리자가 만든 것도 일반 권한이 열 수 있게)
        static void SetMediumLabel(IntPtr h)
        {
            if (!ConvertStringSecurityDescriptorToSecurityDescriptorW("S:(ML;;NW;;;ME)", 1, out var sd, out _)) return;
            try
            {
                if (GetSecurityDescriptorSacl(sd, out bool present, out var sacl, out _) && present)
                    SetSecurityInfo(h, 1 /* SE_KERNEL_OBJECT */, 0x10 /* LABEL_SECURITY_INFORMATION */, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, sacl);
            }
            finally { LocalFree(sd); }
        }

        static int Run(string exe, string args)
        {
            using var p = Process.Start(new ProcessStartInfo(exe, args) { CreateNoWindow = true, UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true })!;
            p.StandardOutput.ReadToEnd(); p.StandardError.ReadToEnd();
            p.WaitForExit(15000);
            return p.ExitCode;
        }

        [DllImport("user32.dll")] static extern uint SendInput(uint n, IntPtr inputs, int size);
        [DllImport("user32.dll")] static extern bool SetCursorPos(int x, int y);
        [DllImport("kernel32.dll")] static extern bool GetNamedPipeClientProcessId(IntPtr pipe, out uint pid);
        [DllImport("advapi32.dll", CharSet = CharSet.Unicode)] static extern bool ConvertStringSecurityDescriptorToSecurityDescriptorW(string s, uint rev, out IntPtr sd, out uint size);
        [DllImport("advapi32.dll")] static extern bool GetSecurityDescriptorSacl(IntPtr sd, out bool present, out IntPtr sacl, out bool defaulted);
        [DllImport("advapi32.dll")] static extern uint SetSecurityInfo(IntPtr h, int type, uint info, IntPtr owner, IntPtr group, IntPtr dacl, IntPtr sacl);
        [DllImport("kernel32.dll")] static extern IntPtr LocalFree(IntPtr p);
    }
}
