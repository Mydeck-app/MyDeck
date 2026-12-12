using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Forms;

namespace MyDeck
{
    /// 마우스 폴링을 실제로 잼: 윈도우가 받는 마우스 신호(Raw Input)를 세서 가까운 표준 값(125 ~ 8000)으로 맞춤
    /// 제조사 상관없이 됨. 마우스를 꾸준히 움직이는 동안만 잴 수 있고, 멈추면 마지막 값 유지
    /// 마우스 버튼이 버튼판에 있을 때만 켬 (신호를 세기만 하고 막거나 바꾸지 않음)
    static class MouseRate
    {
        static readonly int[] Std = { 125, 250, 500, 1000, 2000, 4000, 8000 };
        const double Bucket = 0.05;   // 50ms씩 묶어 셈
        const int RunLen = 10;        // 0.5초 동안 꾸준히 움직여야 한 번 잰 것으로

        class Dev
        {
            public string Key = "", Name = ""; public int Hz = -1;
            public long BStart; public int BCount; public readonly Queue<int> Run = new();
            public readonly List<(long t, int hz)> Cand = new();
            public long MovedAt;
        }
        static readonly Dictionary<IntPtr, Dev> _devs = new();
        static readonly object _lk = new();
        static Thread _th; static Sink _win; static volatile bool _want;
        static IntPtr _last;

        /// 켜기 · 끄기 (버튼이 있을 때만 켬)
        public static void Use(bool on)
        {
            _want = on;
            if (on && _th == null)
            {
                _th = new Thread(Loop) { IsBackground = true, Name = "마우스 폴링" };
                _th.SetApartmentState(ApartmentState.STA);
                _th.Start();
            }
            else if (!on && _win != null)
            {
                try { _win.BeginInvokeStop(); } catch { }
            }
        }

        /// 가장 최근에 움직인 마우스: key = "vid_xxxx&pid_xxxx", 이름, 잰 폴링(-1 = 아직 못 잼)
        public static (string key, string name, int hz)? Current()
        {
            lock (_lk)
            {
                if (_last == IntPtr.Zero || !_devs.TryGetValue(_last, out var d)) return null;
                return (d.Key, d.Name, d.Hz);
            }
        }

        static void Loop()
        {
            try
            {
                _win = new Sink();
                Application.Run();
            }
            catch (Exception e) { Log.Write("마우스 폴링 재기 실패: " + e.Message); }
            finally { _win = null; _th = null; }
            if (_want) Use(true);   // 끄는 사이에 다시 켜졌으면
        }

        static long Now => Stopwatch.GetTimestamp();
        static double Sec(long ticks) => ticks / (double)Stopwatch.Frequency;

        static void OnMove(IntPtr h)
        {
            long now = Now;
            lock (_lk)
            {
                if (!_devs.TryGetValue(h, out var d)) { d = new Dev(); Describe(h, d); _devs[h] = d; }
                d.MovedAt = now; _last = h;
                double el = Sec(now - d.BStart);
                if (d.BStart == 0 || el > Bucket * 2) { d.Run.Clear(); d.BStart = now; d.BCount = 1; return; }   // 멈췄다 다시: 처음부터
                if (el < Bucket) { d.BCount++; return; }
                d.Run.Enqueue(d.BCount); d.BStart += (long)(Bucket * Stopwatch.Frequency); d.BCount = 1;
                if (d.Run.Count < RunLen) return;
                int sum = 0, mn = int.MaxValue, mx = 0;
                foreach (var c in d.Run) { sum += c; mn = Math.Min(mn, c); mx = Math.Max(mx, c); }
                d.Run.Dequeue();
                if (mn < mx * 0.75) return;   // 들쭉날쭉 (천천히 움직임): 안 씀
                double rate = sum / (RunLen * Bucket);
                int best = 0; double br = 9;
                foreach (var s in Std) { var r = Math.Abs(Math.Log(rate / s)); if (r < br) { br = r; best = s; } }
                if (rate / best < 0.85 || rate / best > 1.12) return;   // 표준 값과 너무 멂
                d.Cand.Add((now, best));
                d.Cand.RemoveAll(c => Sec(now - c.t) > 3);
                int top = 0; foreach (var c in d.Cand) top = Math.Max(top, c.hz);
                if (top != d.Hz) { var nm = d.Name; var t = top; System.Threading.Tasks.Task.Run(() => Log.Write($"마우스 폴링 잼: {nm} {t}Hz")); }
                d.Hz = top;   // 최근 3초 중 가장 높은 값 (느리게 움직인 순간에 낮게 잡히는 것 막음)
            }
        }

        static void Describe(IntPtr h, Dev d)
        {
            try
            {
                int n = 0; GetRawInputDeviceInfoW(h, 0x20000007, null, ref n);
                if (n <= 0) return;
                var sb = new StringBuilder(n + 1);
                if (GetRawInputDeviceInfoW(h, 0x20000007, sb, ref n) <= 0) return;
                var path = sb.ToString(); var low = path.ToLowerInvariant();
                var m = System.Text.RegularExpressions.Regex.Match(low, "vid_([0-9a-f]{4})&pid_([0-9a-f]{4})");
                if (m.Success) d.Key = $"vid_{m.Groups[1].Value}&pid_{m.Groups[2].Value}";
                var f = CreateFile(path, 0, 3, IntPtr.Zero, 3, 0, IntPtr.Zero);
                if (f != new IntPtr(-1))
                {
                    var nb = new byte[256];
                    if (HidD_GetProductString(f, nb, nb.Length)) d.Name = Encoding.Unicode.GetString(nb).TrimEnd('\0');
                    CloseHandle(f);
                }
            }
            catch { }
        }

        sealed class Sink : NativeWindow
        {
            public Sink()
            {
                CreateHandle(new CreateParams { Parent = new IntPtr(-3) });   // 메시지만 받는 창
                var r = new RID[] { new RID { page = 1, usage = 2, flags = 0x100, target = Handle } };   // 마우스, 뒤에서도 받기
                if (!RegisterRawInputDevices(r, 1, Marshal.SizeOf<RID>())) throw new Exception("등록 안 됨 " + Marshal.GetLastWin32Error());
                Log.Write("마우스 폴링 재기 켬");
            }
            public void BeginInvokeStop() => PostMessage(Handle, 0x0400 + 7, IntPtr.Zero, IntPtr.Zero);
            static readonly int Hdr = Marshal.SizeOf<RIH>();
            byte[] _buf = new byte[64];
            protected override void WndProc(ref Message m)
            {
                if (m.Msg == 0x00FF)   // WM_INPUT
                {
                    int n = _buf.Length;
                    if (GetRawInputData(m.LParam, 0x10000003, _buf, ref n, Hdr) > 0 && n >= Hdr + 20)
                    {
                        var dev = IntPtr.Size == 8 ? new IntPtr(BitConverter.ToInt64(_buf, 8)) : new IntPtr(BitConverter.ToInt32(_buf, 8));
                        int flags = BitConverter.ToUInt16(_buf, Hdr);
                        int dx = BitConverter.ToInt32(_buf, Hdr + 12), dy = BitConverter.ToInt32(_buf, Hdr + 16);
                        // 진짜 장치에서 온 상대 이동만 (프로그램이 만든 입력 · 절대 좌표 · 버튼만 누른 신호는 뺌)
                        if (dev != IntPtr.Zero && (flags & 1) == 0 && (dx != 0 || dy != 0)) OnMove(dev);
                    }
                    base.WndProc(ref m);
                    return;
                }
                if (m.Msg == 0x0400 + 7)
                {
                    var r = new RID[] { new RID { page = 1, usage = 2, flags = 0x1, target = IntPtr.Zero } };   // 그만 받기
                    RegisterRawInputDevices(r, 1, Marshal.SizeOf<RID>());
                    DestroyHandle();
                    Application.ExitThread();
                    return;
                }
                base.WndProc(ref m);
            }
        }

        [StructLayout(LayoutKind.Sequential)] struct RID { public ushort page, usage; public uint flags; public IntPtr target; }
        [StructLayout(LayoutKind.Sequential)] struct RIH { public uint type, size; public IntPtr dev, wParam; }
        [DllImport("user32.dll", SetLastError = true)] static extern bool RegisterRawInputDevices(RID[] r, uint n, int size);
        [DllImport("user32.dll")] static extern int GetRawInputData(IntPtr h, uint cmd, byte[] data, ref int size, int hdr);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetRawInputDeviceInfoW(IntPtr h, uint cmd, StringBuilder data, ref int size);
        [DllImport("user32.dll")] static extern bool PostMessage(IntPtr h, int msg, IntPtr w, IntPtr l);
        [DllImport("hid.dll")] static extern bool HidD_GetProductString(IntPtr h, byte[] b, int n);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern IntPtr CreateFile(string n, uint a, uint s, IntPtr sec, uint c, uint f, IntPtr t);
        [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr h);
    }
}
