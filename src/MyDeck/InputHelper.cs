using System;
using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Threading;

namespace MyDeck
{
    /// 관리자 권한 입력 도우미: 작업 관리자처럼 관리자 권한으로 뜬 창이 앞에 있으면, 일반 권한 MyDeck의 마우스 · 키 입력(SendInput)을 윈도우가 막음.
    /// 그래서 관리자 권한의 작은 도우미(Program Files의 MyDeckHelper.exe --input, AdminHelper 참고)가 MyDeck 대신 입력을 넣음.
    /// 작업 스케줄러에 한 번 등록(MyDeck.exe --input-helper-setup, UAC 한 번). 여기는 MyDeck 쪽: 파이프로 입력을 넘기고, 설치 · 등록
    /// MyDeck만 쓰게: 도우미는 연결한 프로그램이 등록할 때의 MyDeck.exe 인지 확인. MyDeck이 꺼지면 같이 꺼짐. UAC 확인 화면(보안 데스크톱)은 여전히 안 됨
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
                if ((DateTime.Now - _taskAt).TotalSeconds > 10) { _taskAt = DateTime.Now; try { _hasTask = AdminHelper.Check(TaskName).exists; } catch { _hasTask = false; } }
                return _hasTask;
            }
        }

        /// MyDeck이 켜질 때: 새 방식으로 등록돼 있으면 도우미를 켬 (관리자 확인 없이: 등록할 때 '가장 높은 권한'으로 해 둠)
        /// 처음이거나, 예전 방식(MyDeck 폴더의 파일을 관리자로 실행) · 옛 도우미 · MyDeck 폴더가 바뀐 경우면 한 번 물어봄
        public static void Start()
        {
            System.Threading.Tasks.Task.Run(() =>
            {
                try
                {
                    var (exists, ok) = AdminHelper.Check(TaskName, Environment.ProcessPath);
                    if (ok) { AdminHelper.Run("schtasks.exe", $"/run /tn \"{TaskName}\""); return; }
                    string mark = "p" + AdminHelper.Protocol;
                    string asked = File.Exists(AskedFile) ? File.ReadAllText(AskedFile).Trim() : null;
                    if (exists ? asked == mark : asked != null) return;   // 이미 물어봄 ('아니요'면 설정 › 앱에서 켤 수 있음)
                    Thread.Sleep(8000);
                    lock (AdminHelper.Asking)
                    {
                        if (AdminHelper.Check(TaskName, Environment.ProcessPath).ok) { AdminHelper.Run("schtasks.exe", $"/run /tn \"{TaskName}\""); return; }
                        File.WriteAllText(AskedFile, mark);
                        Log.Write(exists ? "입력 도우미: 새 도우미로 바꾸려고 다시 물어봄" : "입력 도우미: 처음이라 켜기 물어봄");
                        if (!StartSetup(true)) Log.Write("입력 도우미: 취소됨");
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
        public static bool StartSetup(bool wait = false)
        {
            try
            {
                var p = Process.Start(new ProcessStartInfo(Environment.ProcessPath!, "--input-helper-setup") { UseShellExecute = true, Verb = "runas" });
                if (p == null) return false;
                var done = System.Threading.Tasks.Task.Run(() => { p.WaitForExit(); Log.Write($"입력 도우미 설정 끝 ({p.ExitCode})"); _taskAt = default; _retryAt = 0; });
                if (wait) done.Wait(120000);
                return true;
            }
            catch (System.ComponentModel.Win32Exception) { return false; }   // UAC에서 '아니요'
        }

        // ---------- 관리자 쪽 ----------
        /// (관리자) 도우미를 Program Files에 복사하고 작업 스케줄러에 등록, 바로 켬
        public static int Setup()
        {
            try
            {
                var err = AdminHelper.Install();
                if (err != null) { Log.Write("입력 도우미 설치 실패: " + err); return 5; }
                var args = $"--input --client \"{Environment.ProcessPath}\"";
                return AdminHelper.Register(TaskName, AdminHelper.TaskXml("MyDeck: 관리자 권한 창에도 마우스 · 키 입력", args, 4));
            }
            catch (Exception e) { Log.Write("입력 도우미 설치 실패: " + e.Message); return 1; }
        }

    }
}
