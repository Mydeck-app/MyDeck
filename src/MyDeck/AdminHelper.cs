using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Security.Principal;

namespace MyDeck
{
    /// 관리자 권한 도우미(MyDeckHelper.exe) 설치 · 등록. 입력 도우미와 CPU 온도가 같이 씀.
    /// MyDeck 폴더는 일반 권한으로 바꿀 수 있어서, 거기 있는 파일을 관리자 권한으로 돌리면 다른 프로그램이 바꿔치기해 관리자 권한을 얻을 수 있음.
    /// 그래서 도우미만 Program Files\MyDeck Helper 에 복사해 두고(일반 권한으로는 못 바꿈) 작업 스케줄러는 그 파일만 실행함.
    static class AdminHelper
    {
        /// MyDeckHelper의 Program.Protocol과 같아야 함. 도우미가 바뀌면 둘 다 올림 → 다시 설치를 한 번 물어봄
        public const int Protocol = 3;
        /// 저절로 물어보는 건 한 번에 하나씩: 하나가 도우미를 새로 깔면 다른 쪽은 다시 물어볼 필요 없음
        public static readonly object Asking = new();

        public static string Dir => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "MyDeck Helper");
        public static string Exe => Path.Combine(Dir, "MyDeckHelper.exe");
        static string Bundled => Path.Combine(Paths.AppDir, "helper", "MyDeckHelper.exe");
        static string ProtocolFile => Path.Combine(Dir, "protocol.txt");

        public static int InstalledProtocol
        {
            get { try { return int.TryParse(File.ReadAllText(ProtocolFile).Trim(), out var v) ? v : 0; } catch { return 0; } }
        }

        /// (관리자) 같이 들어 있는 도우미와 CPU 모듈을 Program Files로 복사. 실패하면 이유
        public static string Install()
        {
            if (!File.Exists(Bundled)) return "도우미 파일 없음 (helper\\MyDeckHelper.exe)";
            Directory.CreateDirectory(Dir);
            foreach (var f in Directory.GetFiles(Dir, "*.new").Concat(Directory.GetFiles(Dir, "*.old"))) try { File.Delete(f); } catch { }   // 지난번에 남은 것
            Copy(Bundled, Exe);
            foreach (var bin in new[] { "AMDFamily17.bin", "IntelMSR.bin" })
            {
                var src = Path.Combine(Paths.AppDir, "pawnio", bin);
                if (File.Exists(src)) Copy(src, Path.Combine(Dir, bin));
            }
            File.WriteAllText(ProtocolFile, Protocol.ToString());
            return null;
        }

        /// 돌고 있는 도우미가 파일을 잡고 있어도 바꿀 수 있게: 옆에 복사한 뒤 바꿔치기 (안 되면 옛 파일 이름을 바꿔 둠)
        static void Copy(string src, string dst)
        {
            if (Same(src, dst)) return;   // 이미 같은 파일 (다른 도우미를 켤 때 등)
            var tmp = dst + ".new";
            File.Copy(src, tmp, true);
            try { File.Move(tmp, dst, true); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)   // 돌고 있는 도우미가 잡고 있음: 이름만 바꿔 두고 새 파일을 넣음
            {
                var old = dst + ".old";
                try { File.Delete(old); } catch { }
                File.Move(dst, old);
                File.Move(tmp, dst);
            }
        }

        static bool Same(string a, string b)
        {
            try
            {
                if (!File.Exists(b) || new FileInfo(a).Length != new FileInfo(b).Length) return false;
                using var fa = File.OpenRead(a); using var fb = File.OpenRead(b);
                return System.Security.Cryptography.SHA256.HashData(fa).AsSpan().SequenceEqual(System.Security.Cryptography.SHA256.HashData(fb));
            }
            catch { return false; }
        }

        /// 작업 스케줄러 XML: 지금 사용자로, 가장 높은 권한, 로그인한 동안만, 시간 제한 없음, 트리거 없음 (MyDeck이 켤 때 실행)
        public static string TaskXml(string description, string args, int priority)
        {
            string user = WindowsIdentity.GetCurrent().Name;
            string esc(string s) => System.Security.SecurityElement.Escape(s);
            return $@"<?xml version=""1.0"" encoding=""UTF-16""?>
<Task version=""1.2"" xmlns=""http://schemas.microsoft.com/windows/2004/02/mit/task"">
  <RegistrationInfo><Description>{esc(description)}</Description></RegistrationInfo>
  <Principals><Principal id=""Author""><UserId>{esc(user)}</UserId><LogonType>InteractiveToken</LogonType><RunLevel>HighestAvailable</RunLevel></Principal></Principals>
  <Settings>
    <MultipleInstancesPolicy>IgnoreNew</MultipleInstancesPolicy>
    <DisallowStartIfOnBatteries>false</DisallowStartIfOnBatteries>
    <StopIfGoingOnBatteries>false</StopIfGoingOnBatteries>
    <ExecutionTimeLimit>PT0S</ExecutionTimeLimit>
    <AllowHardTerminate>true</AllowHardTerminate>
    <StartWhenAvailable>false</StartWhenAvailable>
    <IdleSettings><StopOnIdleEnd>false</StopOnIdleEnd><RestartOnIdle>false</RestartOnIdle></IdleSettings>
    <Priority>{priority}</Priority>
  </Settings>
  <Actions Context=""Author""><Exec><Command>{esc(Exe)}</Command><Arguments>{esc(args)}</Arguments></Exec></Actions>
</Task>";
        }

        /// (관리자) 작업 등록 후 바로 실행. 0 성공
        public static int Register(string taskName, string xml)
        {
            var f = Path.Combine(Path.GetTempPath(), "mydeck-" + Guid.NewGuid().ToString("N") + ".xml");
            File.WriteAllText(f, xml, System.Text.Encoding.Unicode);
            try
            {
                if (Run("schtasks.exe", $"/create /tn \"{taskName}\" /xml \"{f}\" /f").code != 0) return 4;
            }
            finally { try { File.Delete(f); } catch { } }
            Run("schtasks.exe", $"/run /tn \"{taskName}\"");
            return 0;
        }

        /// 등록돼 있고 새 방식(Program Files의 도우미, 지금 버전)인지. mustContain: 인자에 꼭 있어야 하는 것 (입력 도우미의 MyDeck 경로 등)
        public static (bool exists, bool ok) Check(string taskName, string mustContain = null)
        {
            var (code, xml) = Run("schtasks.exe", $"/query /tn \"{taskName}\" /xml");
            if (code != 0) return (false, false);
            bool ok = xml.Contains(Exe, StringComparison.OrdinalIgnoreCase) && File.Exists(Exe) && InstalledProtocol >= Protocol
                      && (mustContain == null || xml.Contains(System.Security.SecurityElement.Escape(mustContain), StringComparison.OrdinalIgnoreCase));
            return (true, ok);
        }

        public static (int code, string output) Run(string exe, string args, int timeout = 15000)
        {
            using var p = Process.Start(new ProcessStartInfo(exe, args) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true, StandardOutputEncoding = System.Text.Encoding.UTF8 })!;
            var o = p.StandardOutput.ReadToEndAsync();
            _ = p.StandardError.ReadToEndAsync();
            if (!p.WaitForExit(timeout)) { try { p.Kill(); } catch { } return (-1, ""); }
            return (p.ExitCode, o.Result);
        }
    }
}
