using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;

namespace MyDeck
{
    /// 마우스 DPI · 폴링, 키보드 폴링 (따로 설치 없이, 제조사 장치에 '값 묻기'만 보냄. 설정은 바꾸지 않음)
    /// 마우스 폴링은 모든 회사 마우스를 실제로 잼 (MouseRate). DPI는 레이저 · 로지텍만 (나머지는 '지원 안 함')
    /// 키보드 폴링은 레이저만
    /// 버튼판에 이 버튼이 있을 때만 5초마다 물어봄
    static class InputDev
    {
        static JsonObject _mouse, _kbd, _wl;
        static DateTime _at, _useAt, _wlAt; static bool _used, _wlUsed, _mUsed; static int _ver = -1; static int _busy, _wlBusy;

        /// 무선 키보드 (지금은 Qwertykeys): 연결 방식(유선 · 2.4GHz · 블루투스 몇 번) + 블루투스 배터리. 쓰는 버튼이 없으면 null
        /// 블루투스 배터리 · 이름은 윈도우가 이미 알고 있는 값만 읽음 (키보드에 명령 안 보냄)
        static readonly string[] WlVids = { "514b" };
        public static JsonObject Wireless()
        {
            Get();   // 쓰는지 확인 (10초마다)
            if (!_wlUsed) return null;
            if ((DateTime.Now - _wlAt).TotalSeconds >= 10 && Interlocked.Exchange(ref _wlBusy, 1) == 0)
            {
                _wlAt = DateTime.Now;
                Task.Run(() => { try { _wl = ReadWireless(); } catch { } finally { _wlBusy = 0; } });
            }
            return (JsonObject)_wl?.DeepClone();
        }

        static JsonObject ReadWireless()
        {
            string usbName = null, btMac = null;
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
                        var p = (Marshal.PtrToStringUni(buf + 4) ?? "").ToLowerInvariant();
                        foreach (var v in WlVids)
                        {
                            if (usbName == null && p.Contains("vid_" + v))
                            {
                                var h = CreateFile(p, 0, 3, IntPtr.Zero, 3, 0, IntPtr.Zero);
                                if (h != new IntPtr(-1)) { var nb = new byte[256]; usbName = HidD_GetProductString(h, nb, nb.Length) ? Encoding.Unicode.GetString(nb).TrimEnd('\0') : ""; CloseHandle(h); }
                                else usbName = "";
                            }
                            // 블루투스 HID: ...{00001812-...}_dev_vid&02514b_pid&xxxx_rev&xxxx_<MAC 12자리>(&col05)#...
                            if (btMac == null && (p.Contains("vid&02" + v) || p.Contains("vid&0002" + v)))
                            {
                                var m = System.Text.RegularExpressions.Regex.Match(p, "_([0-9a-f]{12})[&#]");
                                btMac = m.Success ? m.Groups[1].Value : "";
                            }
                        }
                    }
                    finally { Marshal.FreeHGlobal(buf); }
                }
            }
            finally { SetupDiDestroyDeviceInfoList(set); }

            var o = new JsonObject();
            // 블루투스가 먼저: 케이블을 꽂은 채(충전) 블루투스로 쓰면 USB 장치도 같이 보임 → 윈도우가 '연결됨'이라고 하면 블루투스
            if (!string.IsNullOrEmpty(btMac))
            {
                var (nm, bat, on) = BtInfo(btMac);
                if (on)
                {
                    var mm = System.Text.RegularExpressions.Regex.Match(nm ?? "", @"^(.*?)[-_ ]?BT\s*(\d)$", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
                    o["name"] = mm.Success ? mm.Groups[1].Value.Trim() : nm ?? "";
                    o["conn"] = mm.Success ? "블루투스 " + mm.Groups[2].Value : "블루투스";
                    o["bat"] = bat;
                    return o;
                }
            }
            if (usbName != null)
            {
                var low = usbName.ToLowerInvariant();
                bool dongle = low.Contains("2.4") || low.Contains("dongle") || low.Contains("receiver") || low.Contains("wireless");
                o["name"] = usbName; o["conn"] = dongle ? "2.4GHz" : "유선"; o["bat"] = -1;
                return o;
            }
            o["conn"] = "꺼짐"; o["bat"] = -1;
            return o;
        }

        /// BTHLE\DEV_<MAC> 장치의 이름 · 배터리 (윈도우 설정 화면이 보여 주는 값)
        static (string name, int bat, bool on) BtInfo(string mac)
        {
            var set = SetupDiGetClassDevsW(IntPtr.Zero, "BTHLE", IntPtr.Zero, 0x4);
            try
            {
                var want = "DEV_" + mac.ToUpperInvariant();
                for (int i = 0; ; i++)
                {
                    var d = new DI { cb = Marshal.SizeOf<DI>() };
                    if (!SetupDiEnumDeviceInfo(set, i, ref d)) break;
                    var sb = new StringBuilder(512);
                    if (!SetupDiGetDeviceInstanceIdW(set, ref d, sb, sb.Capacity, out _) || !sb.ToString().ToUpperInvariant().Contains(want)) continue;
                    var nameKey = new DPK { fmtid = new Guid("a45c254e-df1c-4efd-8020-67d146a850e0"), pid = 14 };
                    var batKey = new DPK { fmtid = new Guid("104EA319-6EE2-4701-BD47-8DDBF425BBE5"), pid = 2 };
                    var onKey = new DPK { fmtid = new Guid("83DA6326-97A6-4088-9453-A1923F573B29"), pid = 15 };   // DEVPKEY_Device_IsConnected
                    var b = new byte[512]; string name = null; int bat = -1; bool on = false;
                    if (SetupDiGetDevicePropertyW(set, ref d, ref nameKey, out _, b, b.Length, out int n, 0)) name = Encoding.Unicode.GetString(b, 0, Math.Max(0, n)).TrimEnd('\0');
                    if (SetupDiGetDevicePropertyW(set, ref d, ref batKey, out _, b, b.Length, out n, 0) && n >= 1) bat = b[0];
                    if (SetupDiGetDevicePropertyW(set, ref d, ref onKey, out _, b, b.Length, out n, 0) && n >= 1) on = b[0] != 0;
                    return (name, bat, on);
                }
            }
            finally { SetupDiDestroyDeviceInfoList(set); }
            return (null, -1, false);
        }
        [StructLayout(LayoutKind.Sequential)] struct DI { public int cb; public Guid g; public uint inst; public IntPtr r; }
        [StructLayout(LayoutKind.Sequential)] struct DPK { public Guid fmtid; public uint pid; }
        [DllImport("setupapi.dll", CharSet = CharSet.Unicode)] static extern IntPtr SetupDiGetClassDevsW(IntPtr g, string enumerator, IntPtr w, int f);
        [DllImport("setupapi.dll")] static extern bool SetupDiEnumDeviceInfo(IntPtr s, int i, ref DI d);
        [DllImport("setupapi.dll", CharSet = CharSet.Unicode)] static extern bool SetupDiGetDeviceInstanceIdW(IntPtr s, ref DI d, StringBuilder sb, int size, out int req);
        [DllImport("setupapi.dll", CharSet = CharSet.Unicode)] static extern bool SetupDiGetDevicePropertyW(IntPtr s, ref DI d, ref DPK key, out uint type, byte[] buf, int size, out int req, int flags);

        /// 상태에 넣을 값: mouse {name, dpi, hz} · kbd {name, hz}. 쓰는 버튼이 없으면 null
        public static (JsonObject mouse, JsonObject kbd) Get()
        {
            if ((DateTime.Now - _useAt).TotalSeconds > 10)
            {
                _useAt = DateTime.Now;
                var v = Store.I?.Version ?? -1;
                if (v != _ver) { _ver = v; var s = Store.I?.Get().ToJsonString() ?? ""; _mUsed = s.Contains("\"show\":\"mouse\""); _used = _mUsed || s.Contains("\"show\":\"keyboard\""); MouseRate.Use(_mUsed); _wlUsed = s.Contains("\"show\":\"wireless\""); }
            }
            if (!_used) return (null, null);
            if ((DateTime.Now - _at).TotalSeconds >= 5 && Interlocked.Exchange(ref _busy, 1) == 0)
            {
                _at = DateTime.Now;
                Task.Run(() => { try { Refresh(); } catch { } finally { _busy = 0; } });
            }
            return ((JsonObject)_mouse?.DeepClone(), (JsonObject)_kbd?.DeepClone());
        }

        static readonly Dictionary<int, (int dpi, int hz)> _last = new();
        static readonly Dictionary<int, int> _lastHz = new();
        static readonly HashSet<int> _c0 = new();   // 0x00/0xC0(8000Hz 방식)이 되는 장치: 0x00/0x85로 안 넘어감
        static void Refresh()
        {
            JsonObject m = null, k = null;
            var mice = new List<(string key, string name, int dpi, int hz, bool sleep)>();   // 제조사에 물어 본 마우스들
            foreach (var (path, pid, name) in RazerPaths())
            {
                bool mouse = pid < 0x0200, kbd = pid >= 0x0200 && pid < 0x0300;
                if ((mouse && m != null) || (kbd && k != null) || (!mouse && !kbd)) continue;
                int hz = Poll(path, pid);
                if (hz < 0 && _lastHz.TryGetValue(pid, out var lh)) hz = lh;   // 응답이 섞여 못 읽음: 마지막 정상 값
                else if (hz > 0) _lastHz[pid] = hz;
                var o = new JsonObject { ["name"] = name, ["hz"] = hz };
                if (mouse)
                {
                    var r = Cmd(path, 0x04, 0x85, 0x07, 0x01);   // DPI 묻기 (저장된 값)
                    o["dpi"] = r != null && r[1] == 2 ? (r[10] << 8) | r[11] : -1;
                    // 무선이 잠들어 있으면 응답 없음: 마지막 값 유지
                    if (r == null && _last.TryGetValue(pid, out var lv)) { o["dpi"] = lv.dpi; if (hz < 0) o["hz"] = lv.hz; o["sleep"] = true; }
                    else if (o.Int("dpi", -1) > 0) _last[pid] = (o.Int("dpi", -1), o.Int("hz", -1));
                    mice.Add(($"vid_1532&pid_{pid:x4}", name, o.Int("dpi", -1), o.Int("hz", -1), o["sleep"] != null));
                    m = o;
                }
                else
                {
                    if (hz < 0 && _kbd != null && _kbd.Str("name") == name) o["hz"] = _kbd.Int("hz", -1);
                    k = o;
                }
            }
            if (_mUsed)
            {
                try { foreach (var x in Logi.Read()) mice.Add((x.Key, x.Name, x.Dpi, x.Hz, false)); } catch { }
                // 가장 최근에 움직인 마우스를 보여 줌. 폴링은 제조사에 물은 값 먼저 (레이저 · 로지텍)
                // 잰 값은 물을 수 없는 마우스에만: 윈도우가 뒤에 있는 프로그램엔 신호를 125Hz쯤으로 줄여 주므로 125 이하는 안 믿음
                var cur = MouseRate.Current();
                var v = cur is { } c ? mice.Find(x => x.key == c.key) : default;
                if (cur is { } cc)
                {
                    int hz = v.name != null && v.hz > 0 ? v.hz : cc.hz > 125 ? cc.hz : -1;
                    m = new JsonObject { ["name"] = v.name ?? (cc.name.Length > 0 ? cc.name : "마우스"), ["dpi"] = v.name != null ? v.dpi : -2, ["hz"] = hz };
                    if (v.sleep) m["sleep"] = true;
                }
                else if (mice.Count > 0) { var f0 = mice[0]; m = new JsonObject { ["name"] = f0.name, ["dpi"] = f0.dpi, ["hz"] = f0.hz }; }
                else m = new JsonObject { ["name"] = "마우스", ["dpi"] = -2, ["hz"] = -1 };   // 아직 안 움직임
            }
            _mouse = m ?? new JsonObject { ["none"] = true };
            _kbd = k ?? new JsonObject { ["none"] = true };
        }

        /// 폴링: 8000Hz까지 되는 장치는 0x00/0xC0, 아니면 0x00/0x85
        static int Poll(string path, int pid)
        {
            var r = Cmd(path, 0x00, 0xC0, 0x01);
            if (r != null && r[1] == 2)
            {
                _c0.Add(pid);
                switch (r[10]) { case 0x01: return 8000; case 0x02: return 4000; case 0x04: return 2000; case 0x08: return 1000; case 0x10: return 500; case 0x40: return 125; }
            }
            if (_c0.Contains(pid)) return -1;   // 8000Hz 방식 장치인데 이번엔 응답이 섞임
            r = Cmd(path, 0x00, 0x85, 0x01);
            if (r != null && r[1] == 2)
                switch (r[9]) { case 0x01: return 1000; case 0x02: return 500; case 0x08: return 125; }
            return -1;
        }

        /// 레이저 90바이트 명령 (보고서 0번). 성공(2) · 실패 응답이면 그 버퍼, 응답이 없으면(무선 잠듦 등) null
        static byte[] Cmd(string path, byte cls, byte id, byte size, params byte[] args)
        {
            var h = CreateFile(path, 0, 3, IntPtr.Zero, 3, 0, IntPtr.Zero);
            if (h == new IntPtr(-1)) return null;
            try
            {
                var b = new byte[91];
                b[2] = 0x1F; b[6] = size; b[7] = cls; b[8] = id;
                for (int i = 0; i < args.Length; i++) b[9 + i] = args[i];
                byte crc = 0; for (int i = 3; i < 89; i++) crc ^= b[i]; b[89] = crc;
                if (!HidD_SetFeature(h, b, 91)) return null;
                for (int t = 0; t < 8; t++)
                {
                    Thread.Sleep(25);
                    var o = new byte[91];
                    if (!HidD_GetFeature(h, o, 91)) return null;
                    if (o[1] == 1) continue;           // 바쁨: 다시
                    if (o[1] == 4) return null;        // 시간 초과 (무선 장치 잠듦)
                    return o[7] == cls && o[8] == id ? o : null;
                }
                return null;
            }
            finally { CloseHandle(h); }
        }

        static List<(string path, int pid, string name)> _paths; static DateTime _pathsAt;
        /// 레이저 HID 중 90바이트 기능 보고서를 받는 것 (장치마다 하나). 30초마다 다시 찾음
        static List<(string, int, string)> RazerPaths()
        {
            if (_paths != null && (DateTime.Now - _pathsAt).TotalSeconds < 30) return _paths;
            var res = new List<(string, int, string)>(); var seen = new HashSet<int>();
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
                        int vi = low.IndexOf("vid_1532&pid_");
                        if (vi < 0) continue;
                        int pid = Convert.ToInt32(low.Substring(vi + 13, 4), 16);
                        if (seen.Contains(pid)) continue;
                        var h = CreateFile(p, 0, 3, IntPtr.Zero, 3, 0, IntPtr.Zero);
                        if (h == new IntPtr(-1)) continue;
                        try
                        {
                            if (!HidD_GetPreparsedData(h, out var pp)) continue;
                            var caps = new byte[64]; HidP_GetCaps(pp, caps); HidD_FreePreparsedData(pp);
                            if (BitConverter.ToUInt16(caps, 8) != 91) continue;
                            var nb = new byte[256];
                            var name = HidD_GetProductString(h, nb, nb.Length) ? Encoding.Unicode.GetString(nb).TrimEnd('\0') : "Razer";
                            seen.Add(pid); res.Add((p, pid, name));
                        }
                        finally { CloseHandle(h); }
                    }
                    finally { Marshal.FreeHGlobal(buf); }
                }
            }
            finally { SetupDiDestroyDeviceInfoList(set); }
            _paths = res; _pathsAt = DateTime.Now;
            return res;
        }

        [StructLayout(LayoutKind.Sequential)] struct SP { public int cb; public Guid g; public int f; public IntPtr r; }
        [DllImport("hid.dll")] static extern void HidD_GetHidGuid(out Guid g);
        [DllImport("hid.dll")] static extern bool HidD_SetFeature(IntPtr h, byte[] b, int n);
        [DllImport("hid.dll")] static extern bool HidD_GetFeature(IntPtr h, byte[] b, int n);
        [DllImport("hid.dll")] static extern bool HidD_GetProductString(IntPtr h, byte[] b, int n);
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
