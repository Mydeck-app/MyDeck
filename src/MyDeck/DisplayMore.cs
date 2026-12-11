using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text.Json.Nodes;

namespace MyDeck
{
    /// 모니터 자체 조작(DDC/CI): 입력 전환·모니터 하나만 끄기·색 모드·모니터 스피커
    static partial class Display
    {
        public const byte Input = 0x60, Power = 0xD6, Preset = 0x14, Speaker = 0x62;

        /// 값 그대로 쓰기 (입력·전원·색 모드처럼 %가 아닌 것). monitor = "all"이면 모두
        public static int SetRaw(string monitor, byte code, uint value)
        {
            var all = string.IsNullOrEmpty(monitor) || monitor == "all";
            var target = all ? null : Resolve(monitor) ?? monitor;   // 목록을 아직 안 읽었어도 키로 찾음
            if (!all && target == null) throw new Exception("모니터 없음 (연결 확인)");
            int n = 0;
            lock (L)
            {
                Each((key, name, h) =>
                {
                    if (!all && key != target && name != target) return;
                    if (SetVCPFeature(h, code, value)) n++;
                });
            }
            if (n == 0) throw new Exception("모니터 응답 없음 (모니터 설정에서 DDC/CI 켜기 필요)");
            return n;
        }

        /// 값 그대로 읽기 (-1 = 모름)
        public static (int cur, int max) GetRaw(string monitor, byte code)
        {
            var target = string.IsNullOrEmpty(monitor) || monitor == "all" ? null : Resolve(monitor) ?? monitor;
            (int, int) r = (-1, -1);
            lock (L)
            {
                Each((key, name, h) =>
                {
                    if (r.Item1 >= 0 || (target != null && key != target)) return;
                    if (GetVCPFeatureAndVCPFeatureReply(h, code, IntPtr.Zero, out var cur, out var max)) r = ((int)cur, (int)max);
                });
            }
            return r;
        }

        /// "\\.\DISPLAY1" 같은 윈도우 화면 이름 (해상도·주사율 바꿀 때). 주 모니터가 맨 앞
        public static List<(string key, string gdi, string name)> Screens()
        {
            var res = new List<(string, string, string)>();
            var hms = new List<IntPtr>();
            EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, (hm, hdc, rc, d) => { hms.Add(hm); return true; }, IntPtr.Zero);
            foreach (var hm in hms)
            {
                var mi = new MONITORINFOEX { cbSize = Marshal.SizeOf<MONITORINFOEX>() };
                if (!GetMonitorInfo(hm, ref mi)) continue;
                var (key, model) = DeviceId(mi.szDevice);
                var name = EdidName(model, key) ?? model ?? mi.szDevice;
                if ((mi.dwFlags & 1) != 0) res.Insert(0, (key ?? mi.szDevice, mi.szDevice, name)); else res.Add((key ?? mi.szDevice, mi.szDevice, name));
            }
            return res;
        }

        public static List<(string key, string gdi, string name)> ScreensFor(string monitor)
        {
            var all = Screens();
            if (string.IsNullOrEmpty(monitor) || monitor == "all") return all;
            var hit = all.Where(s => s.key == monitor || s.name.Equals(monitor, StringComparison.OrdinalIgnoreCase)).ToList();
            if (hit.Count == 0) throw new Exception("모니터 없음 (연결 확인)");
            return hit;
        }
    }

    /// 모니터·화면 관련 버튼 동작
    static class MonitorActions
    {
        static readonly Dictionary<string, bool> PowerOff = new();

        public static string Monitor(JsonNode a)
        {
            var mon = a.Str("monitor", "all");
            switch (a.Str("what", "input"))
            {
                case "input":
                    {
                        uint v = (uint)Math.Clamp(a.Int("input", 0x0F), 1, 0xFF);
                        Display.SetRaw(mon, Display.Input, v);
                        return "입력 전환: " + InputName(v);
                    }
                case "power":
                    {
                        var mode = a.Str("pmode", "toggle");
                        bool off = mode == "off" || (mode == "toggle" && !(PowerOff.TryGetValue(mon, out var o) && o));
                        // 1 = 켜짐, 4 = 꺼짐 (DPM). 꺼진 모니터는 DDC 명령을 못 받을 수 있음 → 그땐 모니터 전원 버튼으로
                        Display.SetRaw(mon, Display.Power, off ? 4u : 1u);
                        PowerOff[mon] = off;
                        return off ? "모니터 끔" : "모니터 켬";
                    }
                case "preset":
                    {
                        uint v = (uint)Math.Clamp(a.Int("preset", 1), 1, 0xFF);
                        Display.SetRaw(mon, Display.Preset, v);
                        return "색 모드: " + PresetName(v);
                    }
                case "speaker":
                    {
                        var (cur, max) = Display.GetRaw(mon, Display.Speaker);
                        if (max <= 0) max = 100;
                        int pct = cur < 0 ? 50 : (int)Math.Round(cur * 100.0 / max);
                        int amt = Math.Clamp(a.Int("amount", 10), 0, 100);
                        var m = a.Str("mode", "up");
                        if (m is "mute" or "unmute") { Display.SetRaw(mon, 0x8D, m == "mute" ? 1u : 2u); return m == "mute" ? "모니터 스피커 음소거" : "모니터 스피커 음소거 해제"; }
                        int v = Math.Clamp(m switch { "down" => pct - amt, "set" => amt, _ => pct + amt }, 0, 100);
                        Display.SetRaw(mon, Display.Speaker, (uint)Math.Round(v * max / 100.0));
                        return $"모니터 스피커 {v}%";
                    }
            }
            throw new Exception("모르는 모니터 동작");
        }

        public static string InputName(uint v) => v switch
        {
            0x01 => "VGA", 0x03 => "DVI", 0x0F => "DP 1", 0x10 => "DP 2", 0x11 => "HDMI 1", 0x12 => "HDMI 2", 0x13 => "HDMI 3", 0x1B => "USB-C", _ => $"입력 {v}",
        };
        static string PresetName(uint v) => v switch
        {
            0x01 => "sRGB", 0x02 => "기본", 0x04 => "4000K", 0x05 => "5000K", 0x06 => "6500K", 0x08 => "7500K", 0x0A => "9300K", 0x0B => "사용자 1", 0x0C => "사용자 2", _ => $"모드 {v}",
        };

        // ---------------- 화면 설정 (윈도우) ----------------
        public static string Screen(JsonNode a)
        {
            var what = a.Str("what", "refresh");
            switch (what)
            {
                case "refresh":
                    return Each(a, (gdi, dm) =>
                    {
                        var steps = RefreshSteps(a, gdi, dm);
                        int i = steps.FindIndex(h => Math.Abs(h - dm.dmDisplayFrequency) <= 1);
                        int want = steps[(i + 1) % steps.Count];   // 지금 값 다음 단계 (목록에 없으면 첫 단계)
                        dm.dmDisplayFrequency = want; dm.dmFields = DM_DISPLAYFREQUENCY;
                        return (dm, $"주사율 {want}Hz");
                    });
                case "resolution":
                    return Each(a, (gdi, dm) =>
                    {
                        var (w, h) = Res(a.Str("res", "1920x1080"));
                        var (w2, h2) = Res(a.Str("res2", ""));
                        if (w2 > 0 && dm.dmPelsWidth == w && dm.dmPelsHeight == h) { w = w2; h = h2; }
                        dm.dmPelsWidth = w; dm.dmPelsHeight = h; dm.dmFields = DM_PELSWIDTH | DM_PELSHEIGHT;
                        return (dm, $"해상도 {w}×{h}");
                    });
                case "rotate":
                    return Each(a, (gdi, dm) =>
                    {
                        int deg = a.Int("deg", 0);
                        uint o = (uint)(deg / 90 % 4);
                        bool swap = (o % 2) != (dm.dmDisplayOrientation % 2);
                        if (swap) (dm.dmPelsWidth, dm.dmPelsHeight) = (dm.dmPelsHeight, dm.dmPelsWidth);
                        dm.dmDisplayOrientation = o; dm.dmFields = DM_DISPLAYORIENTATION | DM_PELSWIDTH | DM_PELSHEIGHT;
                        return (dm, $"화면 회전 {deg}°");
                    });
                case "mode":
                    {
                        var m = a.Str("smode", "extend");
                        var arg = m switch { "clone" => "/clone", "internal" => "/internal", "external" => "/external", _ => "/extend" };
                        System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("DisplaySwitch.exe", arg) { UseShellExecute = false, CreateNoWindow = true });
                        return m switch { "clone" => "화면 복제", "internal" => "첫 화면만", "external" => "두 번째 화면만", _ => "화면 확장" };
                    }
                case "hdr": return Hdr.Set(a.Str("monitor", "all"), a.Str("mode", "toggle"));
                case "dark": return DarkMode(a.Str("mode", "toggle"));
            }
            throw new Exception("모르는 화면 동작");
        }

        /// 주사율 단계: cycle("최대, 144, 60") 순서대로 돌아감. 최대는 그 모니터의 지금 해상도 기준.
        /// cycle이 없던 예전 버튼: hz2가 있으면 최대 → hz → hz2, 없으면 hz 하나
        static List<int> RefreshSteps(JsonNode a, string gdi, DEVMODE cur)
        {
            int max = MaxHz(gdi, cur);
            var cyc = a.Str("cycle", "").Trim();
            IEnumerable<string> toks = cyc != ""
                ? cyc.Split(new[] { ',', ' ', '/', '→', '>' }, StringSplitOptions.RemoveEmptyEntries)
                : a.Int("hz2", 0) > 0 ? new[] { "max", a.Int("hz", 144).ToString(), a.Int("hz2", 0).ToString() }
                : new[] { a.Int("hz", 60).ToString() };
            var list = new List<int>();
            foreach (var t in toks)
            {
                int v = t.Trim().ToLowerInvariant() is "max" or "최대" ? max : int.TryParse(t.Trim().TrimEnd('h', 'H', 'z', 'Z'), out var n) ? n : 0;
                if (v <= 0 || (max > 0 && v > max + 1)) continue;
                if (!list.Any(x => Math.Abs(x - v) <= 1)) list.Add(v);
            }
            if (list.Count == 0) list.Add(max > 0 ? max : 60);
            return list;
        }
        static int MaxHz(string gdi, DEVMODE cur)
        {
            int max = 0;
            var dm = new DEVMODE { dmSize = (ushort)Marshal.SizeOf<DEVMODE>() };
            for (int i = 0; EnumDisplaySettingsW(gdi, i, ref dm); i++)
                if (dm.dmPelsWidth == cur.dmPelsWidth && dm.dmPelsHeight == cur.dmPelsHeight && dm.dmDisplayFrequency > max) max = dm.dmDisplayFrequency;
            return max > 0 ? max : cur.dmDisplayFrequency;
        }

        /// 모니터별 현재 해상도·주사율 ("_default" = 주 모니터)
        public static JsonObject ScreenSnapshot()
        {
            var o = new JsonObject();
            foreach (var s in Display.Screens())
            {
                var dm = new DEVMODE { dmSize = (ushort)Marshal.SizeOf<DEVMODE>() };
                if (!EnumDisplaySettingsW(s.gdi, -1, ref dm)) continue;
                var entry = new JsonObject { ["w"] = dm.dmPelsWidth, ["h"] = dm.dmPelsHeight, ["hz"] = dm.dmDisplayFrequency };
                o[s.key] = entry;
                if (!o.ContainsKey("_default")) o["_default"] = entry.DeepClone();
            }
            return o;
        }

        static (int, int) Res(string s)
        {
            var p = (s ?? "").ToLowerInvariant().Replace("×", "x").Replace("*", "x").Split('x');
            return p.Length == 2 && int.TryParse(p[0].Trim(), out var w) && int.TryParse(p[1].Trim(), out var h) ? (w, h) : (0, 0);
        }

        static string Each(JsonNode a, Func<string, DEVMODE, (DEVMODE, string)> f)
        {
            string msg = null; Exception err = null;
            // 모든 모니터: 그 값을 지원하는 모니터만 바뀜 (하나도 안 되면 오류)
            foreach (var s in Display.ScreensFor(a.Str("monitor", "all")))
            {
                try
                {
                    var dm = new DEVMODE { dmSize = (ushort)Marshal.SizeOf<DEVMODE>() };
                    if (!EnumDisplaySettingsW(s.gdi, -1, ref dm)) throw new Exception("화면 설정 읽기 실패");
                    var (nd, m) = f(s.gdi, dm);
                    int r = ChangeDisplaySettingsExW(s.gdi, ref nd, IntPtr.Zero, CDS_UPDATEREGISTRY, IntPtr.Zero);
                    if (r != 0) throw new Exception(r == -2 ? "이 모니터가 지원하지 않는 값" : $"화면 설정 실패 ({r})");
                    msg = m;
                }
                catch (Exception e) { err ??= e; }
            }
            return msg ?? throw (err ?? new Exception("모니터 없음"));
        }

        // 다크 모드: 앱·윈도우 둘 다
        static string DarkMode(string mode)
        {
            const string P = @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize";
            using var k = Microsoft.Win32.Registry.CurrentUser.CreateSubKey(P);
            bool lightNow = (k.GetValue("AppsUseLightTheme") as int? ?? 1) == 1;
            bool dark = mode == "on" || (mode == "toggle" && lightNow);
            int v = dark ? 0 : 1;
            k.SetValue("AppsUseLightTheme", v, Microsoft.Win32.RegistryValueKind.DWord);
            k.SetValue("SystemUsesLightTheme", v, Microsoft.Win32.RegistryValueKind.DWord);
            SendMessageTimeoutW((IntPtr)0xFFFF, 0x001A, IntPtr.Zero, "ImmersiveColorSet", 2, 500, out _);
            return dark ? "다크 모드" : "라이트 모드";
        }

        const uint DM_DISPLAYFREQUENCY = 0x400000, DM_PELSWIDTH = 0x80000, DM_PELSHEIGHT = 0x100000, DM_DISPLAYORIENTATION = 0x80;
        const uint CDS_UPDATEREGISTRY = 1;

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        struct DEVMODE
        {
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string dmDeviceName;
            public ushort dmSpecVersion, dmDriverVersion, dmSize, dmDriverExtra;
            public uint dmFields;
            public int dmPositionX, dmPositionY;
            public uint dmDisplayOrientation, dmDisplayFixedOutput;
            public short dmColor, dmDuplex, dmYResolution, dmTTOption, dmCollate;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string dmFormName;
            public ushort dmLogPixels;
            public int dmBitsPerPel, dmPelsWidth, dmPelsHeight;
            public uint dmDisplayFlags;
            public int dmDisplayFrequency;
            public uint dmICMMethod, dmICMIntent, dmMediaType, dmDitherType, dmReserved1, dmReserved2, dmPanningWidth, dmPanningHeight;
        }

        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern bool EnumDisplaySettingsW(string dev, int mode, ref DEVMODE dm);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int ChangeDisplaySettingsExW(string dev, ref DEVMODE dm, IntPtr hwnd, uint flags, IntPtr param);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr SendMessageTimeoutW(IntPtr h, uint msg, IntPtr w, string l, uint flags, uint timeout, out IntPtr result);
    }

    /// HDR 켜기·끄기 (윈도우 '고급 색' 설정)
    static class Hdr
    {
        public static string Set(string monitor, string mode)
        {
            uint np = 0, nm = 0;
            if (GetDisplayConfigBufferSizes(2 /*QDC_ONLY_ACTIVE_PATHS*/, out np, out nm) != 0) throw new Exception("화면 정보 읽기 실패");
            var paths = new PATH[np]; var modes = new MODE[nm];
            if (QueryDisplayConfig(2, ref np, paths, ref nm, modes, IntPtr.Zero) != 0) throw new Exception("화면 정보 읽기 실패");
            var want = string.IsNullOrEmpty(monitor) || monitor == "all" ? null : monitor;
            int done = 0; bool? state = null;
            for (int i = 0; i < np; i++)
            {
                var p = paths[i];
                var name = new TARGET_NAME { header = new HEADER { type = 2, size = (uint)Marshal.SizeOf<TARGET_NAME>(), adapterId = p.targetAdapter, id = p.targetId } };
                if (DisplayConfigGetDeviceInfo(ref name) != 0) continue;
                if (want != null && (name.monitorDevicePath ?? "").IndexOf(want, StringComparison.OrdinalIgnoreCase) < 0 && !(name.monitorFriendlyDeviceName ?? "").Equals(want, StringComparison.OrdinalIgnoreCase)) continue;
                var info = new COLOR_INFO { header = new HEADER { type = 9, size = (uint)Marshal.SizeOf<COLOR_INFO>(), adapterId = p.targetAdapter, id = p.targetId } };
                if (DisplayConfigGetDeviceInfo(ref info) != 0) continue;
                bool supported = (info.value & 1) != 0, on = (info.value & 2) != 0;
                if (!supported) continue;
                bool target = mode == "on" || (mode == "toggle" && !(state ?? on));
                state ??= target;
                var set = new SET_COLOR { header = new HEADER { type = 10, size = (uint)Marshal.SizeOf<SET_COLOR>(), adapterId = p.targetAdapter, id = p.targetId }, value = target ? 1u : 0u };
                if (DisplayConfigSetDeviceInfo(ref set) == 0) done++;
            }
            if (done == 0) throw new Exception("HDR을 지원하는 모니터 없음");
            return state == true ? "HDR 켬" : "HDR 끔";
        }

        [StructLayout(LayoutKind.Sequential)] struct LUID { public uint lo; public int hi; }
        [StructLayout(LayoutKind.Sequential)]
        struct PATH
        {
            public LUID srcAdapter; public uint srcId, srcMode, srcFlags;
            public LUID targetAdapter; public uint targetId, targetMode, tech, rot, scale; public uint rn, rd; public uint scan; public int avail; public uint targetFlags;
            public uint flags;
        }
        [StructLayout(LayoutKind.Sequential, Size = 64)] struct MODE { public uint type, id; public LUID adapter; }
        [StructLayout(LayoutKind.Sequential)] struct HEADER { public int type; public uint size; public LUID adapterId; public uint id; }
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        struct TARGET_NAME
        {
            public HEADER header; public uint flags, tech; public ushort edidMan, edidProd; public uint connInst;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)] public string monitorFriendlyDeviceName;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string monitorDevicePath;
        }
        [StructLayout(LayoutKind.Sequential)] struct COLOR_INFO { public HEADER header; public uint value; public uint encoding; public uint bits; }
        [StructLayout(LayoutKind.Sequential)] struct SET_COLOR { public HEADER header; public uint value; }

        [DllImport("user32.dll")] static extern int GetDisplayConfigBufferSizes(uint flags, out uint np, out uint nm);
        [DllImport("user32.dll")] static extern int QueryDisplayConfig(uint flags, ref uint np, [Out] PATH[] paths, ref uint nm, [Out] MODE[] modes, IntPtr topo);
        [DllImport("user32.dll")] static extern int DisplayConfigGetDeviceInfo(ref TARGET_NAME r);
        [DllImport("user32.dll")] static extern int DisplayConfigGetDeviceInfo(ref COLOR_INFO r);
        [DllImport("user32.dll")] static extern int DisplayConfigSetDeviceInfo(ref SET_COLOR r);
    }
}
