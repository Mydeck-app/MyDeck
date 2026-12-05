using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using Microsoft.Win32.SafeHandles;

namespace MyDeck
{
    /// HyperX QuadCast S: 마이크 윗부분을 쳐서 끄고 켤 때 불빛 제어 장치(USB VID 03F0)가 보내는 신호를 받아 바로 알아챔.
    /// 측정 결과: 보고서 05-10-00 = 꺼짐, 05-10-01 = 켜짐 (치는 순간 옴). 읽기만 하고 장치에 아무것도 보내지 않음.
    static class MicHid
    {
        public static bool Known { get; private set; }   // 신호를 한 번이라도 받았는지 (그 전에는 신호 크기로 판단)
        public static bool Muted { get; private set; }

        public static void Start() => new Thread(Loop) { IsBackground = true, Name = "michid" }.Start();

        static void Loop()
        {
            while (true)
            {
                try
                {
                    var path = Find();
                    if (path != null) Read(path);
                }
                catch (Exception e) { Log.Write("마이크 신호 읽기: " + e.Message); }
                Known = false;
                Thread.Sleep(5000);   // 마이크를 뺐거나 못 찾으면 5초 뒤 다시
            }
        }

        static void Read(string path)
        {
            using var h = CreateFile(path, 0x80000000 /*GENERIC_READ*/, 3, IntPtr.Zero, 3, 0, IntPtr.Zero);
            if (h.IsInvalid) return;
            using var fs = new FileStream(h, FileAccess.Read, 8, false);
            var b = new byte[8];
            while (true)
            {
                int n = fs.Read(b, 0, b.Length);
                if (n <= 0) return;
                if (n >= 3 && b[0] == 0x05 && b[1] == 0x10)
                {
                    bool m = b[2] == 0;
                    if (!Known || m != Muted) { Known = true; Muted = m; State.Poke(); }
                }
            }
        }

        /// QuadCast 불빛 제어 장치의 공급업체 정의 입력(usage page 0xFFFF, 8바이트)
        static string Find()
        {
            var g = new Guid("4D1E55B2-F16F-11CF-88CB-001111000030");
            var set = SetupDiGetClassDevs(ref g, IntPtr.Zero, IntPtr.Zero, 0x12);
            if (set == IntPtr.Zero || set == new IntPtr(-1)) return null;
            try
            {
                var ifd = new SP_DEVICE_INTERFACE_DATA { cbSize = Marshal.SizeOf<SP_DEVICE_INTERFACE_DATA>() };
                for (uint i = 0; SetupDiEnumDeviceInterfaces(set, IntPtr.Zero, ref g, i, ref ifd); i++)
                {
                    SetupDiGetDeviceInterfaceDetail(set, ref ifd, IntPtr.Zero, 0, out var need, IntPtr.Zero);
                    if (need == 0) continue;
                    var buf = Marshal.AllocHGlobal((int)need);
                    try
                    {
                        Marshal.WriteInt32(buf, 8);
                        if (!SetupDiGetDeviceInterfaceDetail(set, ref ifd, buf, need, out _, IntPtr.Zero)) continue;
                        var p = Marshal.PtrToStringUni(buf + 4);
                        if (p == null || p.IndexOf("vid_03f0", StringComparison.OrdinalIgnoreCase) < 0) continue;
                        using var h = CreateFile(p, 0, 3, IntPtr.Zero, 3, 0, IntPtr.Zero);
                        if (h.IsInvalid || !HidD_GetPreparsedData(h, out var pd)) continue;
                        HidP_GetCaps(pd, out var caps);
                        HidD_FreePreparsedData(pd);
                        if (caps.UsagePage == 0xFFFF && caps.InputReportByteLength == 8) return p;
                    }
                    finally { Marshal.FreeHGlobal(buf); }
                }
            }
            finally { SetupDiDestroyDeviceInfoList(set); }
            return null;
        }

        [DllImport("setupapi.dll", SetLastError = true)] static extern IntPtr SetupDiGetClassDevs(ref Guid g, IntPtr e, IntPtr h, int f);
        [DllImport("setupapi.dll", SetLastError = true)] static extern bool SetupDiEnumDeviceInterfaces(IntPtr s, IntPtr d, ref Guid g, uint i, ref SP_DEVICE_INTERFACE_DATA data);
        [DllImport("setupapi.dll", SetLastError = true, CharSet = CharSet.Unicode)] static extern bool SetupDiGetDeviceInterfaceDetail(IntPtr s, ref SP_DEVICE_INTERFACE_DATA data, IntPtr detail, uint size, out uint need, IntPtr info);
        [DllImport("setupapi.dll")] static extern bool SetupDiDestroyDeviceInfoList(IntPtr s);
        [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)] static extern SafeFileHandle CreateFile(string n, uint a, uint s, IntPtr sa, uint c, uint f, IntPtr t);
        [DllImport("hid.dll")] static extern bool HidD_GetPreparsedData(SafeFileHandle h, out IntPtr pd);
        [DllImport("hid.dll")] static extern bool HidD_FreePreparsedData(IntPtr pd);
        [DllImport("hid.dll")] static extern int HidP_GetCaps(IntPtr pd, out HIDP_CAPS caps);

        struct SP_DEVICE_INTERFACE_DATA { public int cbSize; public Guid g; public int flags; public IntPtr r; }
        [StructLayout(LayoutKind.Sequential)]
        struct HIDP_CAPS
        {
            public ushort Usage, UsagePage, InputReportByteLength, OutputReportByteLength, FeatureReportByteLength;
            [MarshalAs(UnmanagedType.ByValArray, SizeConst = 17)] public ushort[] Reserved;
            public ushort a, b, c, d, e, f, g, h, i, j;
        }
    }
}
