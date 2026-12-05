using System;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32.SafeHandles;

namespace MyDeck
{
    /// 음소거 버튼이 있는 헤드셋·마이크 대부분이 USB로 보내는 표준 '전화 음소거' 신호(HID Telephony 0x0B / Phone Mute 0x2F)를 읽음.
    /// 지금 기본 녹음 장치와 같은 기기(Container ID가 같은 것)만 봄. 읽기만 하고 장치에 아무것도 보내지 않음.
    /// 신호 모양이 기기마다 둘: 누르고 있는 동안만 오는 것(누를 때마다 켜짐/꺼짐 바꿈)과 꺼져 있는 동안 계속 오는 것.
    /// 음소거라고 했는데 말소리가 들어오면 틀린 것 → 바로 고치고, 세 번 틀리면 이 기기 신호는 믿지 않음
    /// (Teams 같은 프로그램이 대신 꺼 주길 기다리는 기기는 스스로 안 꺼지기 때문).
    static class HeadsetMute
    {
        /// 기본 녹음 장치의 Container ID (Audio가 정해 줌). 바뀌면 다시 찾음
        public static volatile string Container = "";
        public static bool Active => _known && _wrong < 3;
        public static bool Muted => _muted;
        public static string DeviceName { get; private set; } = "";

        static volatile bool _known, _muted;
        static int _wrong;
        static bool _bit, _oneShot, _before;
        static long _onAt;

        public static void Start() => new Thread(Loop) { IsBackground = true, Name = "headsetmute" }.Start();

        /// 음소거라고 알고 있는데 소리가 들어옴 (Audio가 알려 줌)
        public static void HeardVoice()
        {
            if (!_known || !_muted) return;
            _muted = false;
            if (++_wrong == 3) Log.Write($"헤드셋 음소거 신호: {DeviceName}은(는) 스스로 꺼지지 않는 것 같아서 이 신호는 안 씀");
            State.Poke();
        }

        static void Set(bool m)
        {
            bool was = _known && _muted;
            _known = true; _muted = m;
            if (was != m || !Active) State.Poke();
        }

        static void Loop()
        {
            string seen = null;
            while (true)
            {
                try
                {
                    var c = Container;
                    if (c != seen) { seen = c; Reset(); }
                    if (c != "")
                    {
                        var path = Find(c, out var name);
                        if (path != null)
                        {
                            if (name != DeviceName) { DeviceName = name; Log.Write($"헤드셋 음소거 신호 읽는 중: {name}"); }
                            Read(path, c);
                            Reset();
                        }
                    }
                }
                catch (Exception e) { Log.Write("헤드셋 음소거 신호: " + e.Message); Reset(); }
                Thread.Sleep(3000);
            }
        }

        static void Reset()
        {
            bool was = _known && _muted;
            _known = false; _muted = false; _bit = false; _oneShot = false; _wrong = 0;
            if (was) State.Poke();
        }

        static void Read(string path, string container)
        {
            using var h = CreateFile(path, 0x80000000 /*GENERIC_READ*/, 3, IntPtr.Zero, 3, 0x40000000 /*OVERLAPPED*/, IntPtr.Zero);
            if (h.IsInvalid || !HidD_GetPreparsedData(h, out var pd)) return;
            try
            {
                HidP_GetCaps(pd, out var caps);
                if (caps.InputReportByteLength == 0) return;
                using var fs = new System.IO.FileStream(h, System.IO.FileAccess.Read, 0, true);
                var buf = new byte[caps.InputReportByteLength];
                var usages = new ushort[64];
                Task<int> pending = null;
                while (Container == container)
                {
                    pending ??= fs.ReadAsync(buf, 0, buf.Length);
                    if (!pending.Wait(1000)) continue;   // 1초마다 녹음 장치가 바뀌었는지 확인
                    int n = pending.Result; pending = null;
                    if (n <= 0) return;
                    uint len = (uint)usages.Length;
                    int st = HidP_GetUsages(0 /*Input*/, 0x0B, 0, usages, ref len, pd, buf, (uint)n);
                    if (st == HIDP_STATUS_INCOMPATIBLE_REPORT_ID) continue;   // 음소거가 없는 다른 보고서
                    if (st != HIDP_STATUS_SUCCESS) continue;
                    OnBit(usages.Take((int)len).Contains((ushort)0x2F));
                }
            }
            finally { HidD_FreePreparsedData(pd); }
        }

        static void OnBit(bool on)
        {
            if (on == _bit) return;
            _bit = on;
            long now = Environment.TickCount64;
            if (on)
            {
                _onAt = now; _before = _known && _muted;
                if (!_oneShot) Set(true);
            }
            else if (now - _onAt < 700) { _oneShot = true; Set(!_before); }   // 짧게 눌렀다 뗌 → 누를 때마다 바뀌는 기기
            else Set(false);                                                   // 계속 오던 신호가 끊김 → 켜짐
        }

        /// 이 Container ID의 HID 장치 중 전화 음소거 버튼이 있는 것
        static string Find(string container, out string name)
        {
            name = "";
            var g = new Guid("4D1E55B2-F16F-11CF-88CB-001111000030");
            var set = SetupDiGetClassDevs(ref g, IntPtr.Zero, IntPtr.Zero, 0x12);
            if (set == IntPtr.Zero || set == new IntPtr(-1)) return null;
            try
            {
                var ifd = new SP_DEVICE_INTERFACE_DATA { cbSize = Marshal.SizeOf<SP_DEVICE_INTERFACE_DATA>() };
                for (uint i = 0; SetupDiEnumDeviceInterfaces(set, IntPtr.Zero, ref g, i, ref ifd); i++)
                {
                    var dev = new SP_DEVINFO_DATA { cbSize = Marshal.SizeOf<SP_DEVINFO_DATA>() };
                    SetupDiGetDeviceInterfaceDetail(set, ref ifd, IntPtr.Zero, 0, out var need, ref dev);
                    if (need == 0) continue;
                    var buf = Marshal.AllocHGlobal((int)need);
                    try
                    {
                        Marshal.WriteInt32(buf, IntPtr.Size == 8 ? 8 : 6);
                        if (!SetupDiGetDeviceInterfaceDetail(set, ref ifd, buf, need, out _, ref dev)) continue;
                        var key = new DEVPROPKEY { fmtid = new Guid("8c7ed206-3f8a-4827-b3ab-ae9e1faefc6c"), pid = 2 };
                        var gb = new byte[16];
                        if (!SetupDiGetDevicePropertyW(set, ref dev, ref key, out _, gb, 16, out _, 0)) continue;
                        if (!string.Equals(new Guid(gb).ToString(), container, StringComparison.OrdinalIgnoreCase)) continue;
                        var p = Marshal.PtrToStringUni(buf + 4);
                        if (p == null) continue;
                        using var h = CreateFile(p, 0, 3, IntPtr.Zero, 3, 0, IntPtr.Zero);
                        if (h.IsInvalid || !HidD_GetPreparsedData(h, out var pd)) continue;
                        try
                        {
                            ushort cnt = 8;
                            var bc = Marshal.AllocHGlobal(72 * 8);
                            try
                            {
                                if (HidP_GetSpecificButtonCaps(0, 0x0B, 0, 0x2F, bc, ref cnt, pd) != HIDP_STATUS_SUCCESS || cnt == 0) continue;
                            }
                            finally { Marshal.FreeHGlobal(bc); }
                        }
                        finally { HidD_FreePreparsedData(pd); }
                        var sb = new char[128];
                        name = HidD_GetProductString(h, sb, 256) ? new string(sb).TrimEnd('\0') : "헤드셋";
                        return p;
                    }
                    finally { Marshal.FreeHGlobal(buf); }
                }
            }
            finally { SetupDiDestroyDeviceInfoList(set); }
            return null;
        }

        const int HIDP_STATUS_SUCCESS = 0x00110000;
        const int HIDP_STATUS_INCOMPATIBLE_REPORT_ID = unchecked((int)0xC0110010);

        [DllImport("setupapi.dll", SetLastError = true)] static extern IntPtr SetupDiGetClassDevs(ref Guid g, IntPtr e, IntPtr h, int f);
        [DllImport("setupapi.dll", SetLastError = true)] static extern bool SetupDiEnumDeviceInterfaces(IntPtr s, IntPtr d, ref Guid g, uint i, ref SP_DEVICE_INTERFACE_DATA data);
        [DllImport("setupapi.dll", SetLastError = true, CharSet = CharSet.Unicode)] static extern bool SetupDiGetDeviceInterfaceDetail(IntPtr s, ref SP_DEVICE_INTERFACE_DATA data, IntPtr detail, uint size, out uint need, ref SP_DEVINFO_DATA info);
        [DllImport("setupapi.dll", SetLastError = true)] static extern bool SetupDiGetDevicePropertyW(IntPtr s, ref SP_DEVINFO_DATA d, ref DEVPROPKEY k, out uint type, byte[] buf, uint size, out uint req, uint flags);
        [DllImport("setupapi.dll")] static extern bool SetupDiDestroyDeviceInfoList(IntPtr s);
        [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)] static extern SafeFileHandle CreateFile(string n, uint a, uint s, IntPtr sa, uint c, uint f, IntPtr t);
        [DllImport("hid.dll")] static extern bool HidD_GetPreparsedData(SafeFileHandle h, out IntPtr pd);
        [DllImport("hid.dll")] static extern bool HidD_FreePreparsedData(IntPtr pd);
        [DllImport("hid.dll", CharSet = CharSet.Unicode)] static extern bool HidD_GetProductString(SafeFileHandle h, char[] buf, int len);
        [DllImport("hid.dll")] static extern int HidP_GetCaps(IntPtr pd, out HIDP_CAPS caps);
        [DllImport("hid.dll")] static extern int HidP_GetSpecificButtonCaps(int type, ushort page, ushort link, ushort usage, IntPtr caps, ref ushort len, IntPtr pd);
        [DllImport("hid.dll")] static extern int HidP_GetUsages(int type, ushort page, ushort link, [In, Out] ushort[] list, ref uint len, IntPtr pd, byte[] report, uint reportLen);

        struct SP_DEVICE_INTERFACE_DATA { public int cbSize; public Guid g; public int flags; public IntPtr r; }
        struct SP_DEVINFO_DATA { public int cbSize; public Guid cls; public uint inst; public IntPtr r; }
        struct DEVPROPKEY { public Guid fmtid; public uint pid; }
        [StructLayout(LayoutKind.Sequential)]
        struct HIDP_CAPS
        {
            public ushort Usage, UsagePage, InputReportByteLength, OutputReportByteLength, FeatureReportByteLength;
            [MarshalAs(UnmanagedType.ByValArray, SizeConst = 17)] public ushort[] Reserved;
            public ushort a, b, c, d, e, f, g, h, i, j;
        }
    }
}
