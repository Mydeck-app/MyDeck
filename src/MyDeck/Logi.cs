using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using Microsoft.Win32.SafeHandles;

namespace MyDeck
{
    /// 로지텍 마우스 DPI · 폴링 (HID++ 2.0, 따로 설치 없이). '값 묻기'만 보냄, 설정은 바꾸지 않음
    /// 수신기(라이트스피드 · 유니파잉 · 볼트) 너머 장치는 번호 1~6, 선으로 꽂은 장치는 0xFF
    static class Logi
    {
        public record Mouse(string Key, string Name, int Dpi, int Hz);
        const byte Sw = 0x0B;   // 우리 프로그램 표시 (G HUB 같은 다른 프로그램 응답과 구별)

        class Target { public string Path, Key; public byte Idx; public byte FName, FDpi, FRate, FRateX; public string Name; public Mouse Last; }
        static List<Target> _targets; static DateTime _scanAt; static readonly HashSet<string> _logged = new();

        /// 연결된 로지텍 마우스들의 지금 값. 잠든 무선 마우스는 마지막 값
        public static List<Mouse> Read()
        {
            if (_targets == null || (DateTime.Now - _scanAt).TotalSeconds > 30) { _targets = Scan(); _scanAt = DateTime.Now; }
            var res = new List<Mouse>();
            foreach (var t in _targets)
            {
                try
                {
                    using var io = Open(t.Path);
                    if (io == null) continue;
                    int dpi = -1, hz = -1;
                    var r = Ask(io, t.Idx, t.FDpi, 2, 0);   // getSensorDpi(센서 0)
                    if (r != null) dpi = (r[5] << 8) | r[6];
                    if (t.FRateX != 0 && Ask(io, t.Idx, t.FRateX, 2) is { } x) hz = x[4] switch { 0 => 125, 1 => 250, 2 => 500, 3 => 1000, 4 => 2000, 5 => 4000, 6 => 8000, _ => -1 };
                    else if (t.FRate != 0 && Ask(io, t.Idx, t.FRate, 1) is { } y && y[4] > 0) hz = 1000 / y[4];
                    if (r == null && t.Last != null) { res.Add(t.Last); continue; }   // 잠듦: 마지막 값
                    if (dpi <= 0) continue;
                    t.Last = new Mouse(t.Key, t.Name, dpi, hz);
                    res.Add(t.Last);
                }
                catch { if (t.Last != null) res.Add(t.Last); }
            }
            return res;
        }

        static List<Target> Scan()
        {
            var res = new List<Target>();
            foreach (var (path, key) in Paths())
            {
                using var io = Open(path);
                if (io == null) continue;
                foreach (byte idx in new byte[] { 0xFF, 1, 2, 3, 4, 5, 6 })
                {
                    var dpiF = Feature(io, idx, 0x2201);
                    if (dpiF <= 0) continue;   // DPI 기능 없음 (키보드 등) 또는 연결 안 됨
                    var t = new Target { Path = path, Key = key, Idx = idx, FDpi = (byte)dpiF, FName = (byte)Math.Max(0, Feature(io, idx, 0x0005)), FRate = (byte)Math.Max(0, Feature(io, idx, 0x8060)), FRateX = (byte)Math.Max(0, Feature(io, idx, 0x8061)) };
                    t.Name = NameOf(io, t) ?? "Logitech";
                    res.Add(t);
                    if (_logged.Add(key + "/" + idx)) Log.Write($"로지텍 마우스 찾음: {t.Name} ({key}, {idx})");
                }
            }
            return res;
        }

        /// 기능 번호 → 이 장치에서의 자리 (0 = 없음, -1 = 응답 없음)
        static int Feature(FileStream io, byte idx, int id)
        {
            var r = Ask(io, idx, 0, 0, (byte)(id >> 8), (byte)id);
            return r == null ? -1 : r[4];
        }

        static string NameOf(FileStream io, Target t)
        {
            if (t.FName == 0) return null;
            var c = Ask(io, t.Idx, t.FName, 0);
            if (c == null || c[4] == 0) return null;
            var sb = new StringBuilder();
            while (sb.Length < c[4])
            {
                var p = Ask(io, t.Idx, t.FName, 1, (byte)sb.Length);
                if (p == null) break;
                int before = sb.Length;
                for (int i = 4; i < 20 && sb.Length < c[4]; i++) { if (p[i] == 0) break; sb.Append((char)p[i]); }
                if (sb.Length == before) break;
            }
            var s = sb.ToString().Trim();
            return s.Length > 0 ? s : null;
        }

        /// 긴 보고서(0x11, 20바이트) 하나 보내고 같은 장치 · 기능 · 함수의 답을 0.2초 기다림
        static byte[] Ask(FileStream io, byte idx, byte feat, byte fn, params byte[] args)
        {
            var b = new byte[20];
            b[0] = 0x11; b[1] = idx; b[2] = feat; b[3] = (byte)((fn << 4) | Sw);
            for (int i = 0; i < args.Length && i < 16; i++) b[4 + i] = args[i];
            try { io.Write(b, 0, 20); } catch { return null; }
            var until = DateTime.Now.AddMilliseconds(200);
            var o = new byte[20];
            while (DateTime.Now < until)
            {
                using var cts = new CancellationTokenSource(until - DateTime.Now);
                int n;
                try { n = io.ReadAsync(o, 0, 20, cts.Token).GetAwaiter().GetResult(); } catch { return null; }
                if (n < 20 || o[0] != 0x11 || o[1] != idx) continue;
                if (o[2] == 0xFF && o[3] == feat && o[4] == b[3]) return null;   // 오류 답
                if (o[2] == feat && o[3] == b[3]) return (byte[])o.Clone();
            }
            return null;
        }

        static FileStream Open(string path)
        {
            var h = CreateFile(path, 0xC0000000, 3, IntPtr.Zero, 3, 0x40000000, IntPtr.Zero);   // 읽기 · 쓰기, 비동기
            if (h == new IntPtr(-1)) return null;
            try { return new FileStream(new SafeFileHandle(h, true), FileAccess.ReadWrite, 0, true); }
            catch { CloseHandle(h); return null; }
        }

        /// 로지텍(046d) HID 중 HID++ 긴 보고서를 받는 것 (사용 페이지 0xFF00 · 보내기 20바이트)
        static List<(string path, string key)> Paths()
        {
            var res = new List<(string, string)>();
            HidD_GetHidGuid(out var g);
            var set = SetupDiGetClassDevs(ref g, IntPtr.Zero, IntPtr.Zero, 0x12);
            try
            {
                for (int i = 0; ; i++)
                {
                    var d = new SP { cb = Marshal.SizeOf<SP>() };
                    if (!SetupDiEnumDeviceInterfaces(set, IntPtr.Zero, ref g, i, ref d)) break;
                    SetupDiGetDeviceInterfaceDetail(set, ref d, IntPtr.Zero, 0, out int req, IntPtr.Zero);
                    var buf = Marshal.AllocHGlobal(req);
                    try
                    {
                        Marshal.WriteInt32(buf, IntPtr.Size == 8 ? 8 : 6);
                        if (!SetupDiGetDeviceInterfaceDetail(set, ref d, buf, req, out req, IntPtr.Zero)) continue;
                        var p = Marshal.PtrToStringUni(buf + 4) ?? "";
                        var low = p.ToLowerInvariant();
                        var m = System.Text.RegularExpressions.Regex.Match(low, "vid_046d&pid_([0-9a-f]{4})");
                        if (!m.Success) continue;
                        var h = CreateFile(p, 0, 3, IntPtr.Zero, 3, 0, IntPtr.Zero);
                        if (h == new IntPtr(-1)) continue;
                        try
                        {
                            if (!HidD_GetPreparsedData(h, out var pp)) continue;
                            var caps = new byte[64]; HidP_GetCaps(pp, caps); HidD_FreePreparsedData(pp);
                            if (BitConverter.ToUInt16(caps, 2) != 0xFF00 || BitConverter.ToUInt16(caps, 6) != 20) continue;
                            res.Add((p, "vid_046d&pid_" + m.Groups[1].Value));
                        }
                        finally { CloseHandle(h); }
                    }
                    finally { Marshal.FreeHGlobal(buf); }
                }
            }
            finally { SetupDiDestroyDeviceInfoList(set); }
            return res;
        }

        [StructLayout(LayoutKind.Sequential)] struct SP { public int cb; public Guid g; public int f; public IntPtr r; }
        [DllImport("hid.dll")] static extern void HidD_GetHidGuid(out Guid g);
        [DllImport("hid.dll")] static extern bool HidD_GetPreparsedData(IntPtr h, out IntPtr p);
        [DllImport("hid.dll")] static extern bool HidD_FreePreparsedData(IntPtr p);
        [DllImport("hid.dll")] static extern int HidP_GetCaps(IntPtr p, byte[] caps);
        [DllImport("setupapi.dll", CharSet = CharSet.Unicode)] static extern IntPtr SetupDiGetClassDevs(ref Guid g, IntPtr e, IntPtr w, int f);
        [DllImport("setupapi.dll")] static extern bool SetupDiEnumDeviceInterfaces(IntPtr s, IntPtr d, ref Guid g, int i, ref SP d2);
        [DllImport("setupapi.dll", CharSet = CharSet.Unicode)] static extern bool SetupDiGetDeviceInterfaceDetail(IntPtr s, ref SP d, IntPtr det, int sz, out int req, IntPtr x);
        [DllImport("setupapi.dll")] static extern bool SetupDiDestroyDeviceInfoList(IntPtr s);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] static extern IntPtr CreateFile(string n, uint a, uint s, IntPtr sec, uint c, uint f, IntPtr t);
        [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr h);
    }
}
