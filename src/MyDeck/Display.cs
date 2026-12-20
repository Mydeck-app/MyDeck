using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using Microsoft.Win32;

namespace MyDeck
{
    /// 모니터 밝기·명암 (DDC/CI). 모니터는 명령 처리가 느려서 값은 캐시해 두고 몇 초마다만 읽음.
    static partial class Display
    {
        public const byte Brightness = 0x10, Contrast = 0x12;
        public record Mon(string Key, string Name);

        static readonly object L = new object();
        static readonly ConcurrentDictionary<string, int> Cache = new();      // "key|code" -> 0~100
        static readonly ConcurrentDictionary<string, int> BeforeToggle = new();
        static List<Mon> _list;
        static DateTime _listAt = DateTime.MinValue;

        public static byte Code(string what) => what == "contrast" ? Contrast : Brightness;

        // 모니터 인식: '꽂혀 있음'(윈도우 모니터 목록)으로 정하고, DDC 응답은 한 번만 확인해 기억함.
        // 예전엔 30초마다 DDC로 물어봐서 모니터가 잠깐 바쁘거나 절전이면 목록에서 빠져 버튼이 반투명해졌음
        static readonly Dictionary<string, string> Known = new();        // DDC로 한 번이라도 답한 모니터 키 → 이름
        static readonly Dictionary<string, DateTime> LastSeen = new();   // 윈도우 목록에서 마지막으로 본 때
        static readonly Dictionary<string, DateTime> Tried = new();      // 답 없던 모니터를 다시 물어본 때 (30초마다만)

        /// 연결된 모니터 (DDC를 지원하는 것만). 5초 캐시. 목록에서 잠깐 빠져도 20초(모니터가 하나도 안 보이면 2분)는 그대로 둠
        public static List<Mon> List()
        {
            lock (L)
            {
                var now = DateTime.Now;
                if (_list != null && now - _listAt < TimeSpan.FromSeconds(5)) return _list;
                var order = new List<string>();
                Each((key, name, h) =>
                {
                    order.Add(key); LastSeen[key] = now;
                    if (Known.ContainsKey(key)) { Known[key] = name; return; }
                    if (Tried.TryGetValue(key, out var t) && now - t < TimeSpan.FromSeconds(30)) return;
                    Tried[key] = now;
                    if (GetVCPFeatureAndVCPFeatureReply(h, Brightness, IntPtr.Zero, out var cur, out var max) && max > 0)
                    {
                        Known[key] = name;
                        Cache[key + "|" + Brightness] = (int)Math.Round(cur * 100.0 / max);
                    }
                });
                var grace = TimeSpan.FromSeconds(order.Count == 0 ? 120 : 20);
                var res = order.Where(Known.ContainsKey).Select(k => new Mon(k, Known[k])).ToList();
                foreach (var kv in Known)
                    if (!order.Contains(kv.Key) && LastSeen.TryGetValue(kv.Key, out var seen) && now - seen < grace) res.Add(new Mon(kv.Key, kv.Value));
                _list = res; _listAt = now;
                return res;
            }
        }

        /// 지금 값 다시 읽기 (State가 몇 초마다 부름)
        public static void ReadAll()
        {
            lock (L)
            {
                Each((key, name, h) =>
                {
                    foreach (var code in new[] { Brightness, Contrast })
                        if (!(SetAt.TryGetValue(key + "|" + code, out var at) && DateTime.Now - at < TimeSpan.FromSeconds(8)) && GetVCPFeatureAndVCPFeatureReply(h, code, IntPtr.Zero, out var cur, out var max) && max > 0)
                            Take(key + "|" + code, (int)Math.Round(cur * 100.0 / max), DateTime.Now,
                                 () => !(GetVCPFeatureAndVCPFeatureReply(h, 0xD6, IntPtr.Zero, out var pm, out var pmax) && pmax <= 5 && pm is >= 2 and <= 5));   // 2~5 = 대기·꺼짐 (엉뚱한 답을 하는 모니터도 있어서 그땐 켜짐으로 봄)
                });
            }
        }

        // 모니터는 켜지는 동안(또는 꺼져 있는 동안) 0 같은 엉뚱한 값을 답함 → 바로 믿지 않음
        static readonly Dictionary<string, DateTime> OkAt = new();       // 마지막으로 답한 때
        static readonly Dictionary<string, DateTime> WokeAt = new();     // 다시 답하기 시작한 때
        static readonly Dictionary<string, DateTime> ZeroSince = new();  // 0으로 떨어진 때

        /// 읽은 값을 캐시에 넣을지 정함. isOn = 모니터 전원 상태 (값이 바뀌었을 때만 물어봄)
        internal static void Take(string ck, int v, DateTime now, Func<bool> isOn)
        {
            bool back = OkAt.TryGetValue(ck, out var ok) && now - ok > TimeSpan.FromSeconds(15);
            OkAt[ck] = now;
            if (!Cache.TryGetValue(ck, out var old)) { Cache[ck] = v; return; }
            if (v == old) { ZeroSince.Remove(ck); return; }
            if (back || !isOn()) { WokeAt[ck] = now; return; }                                   // 한동안 답 없다 다시 답함 / 꺼져 있음
            if (WokeAt.TryGetValue(ck, out var w) && now - w < TimeSpan.FromSeconds(10)) return; // 켜진 뒤 10초는 기다림
            if (v == 0 && old > 0)                                                                // 0으로 떨어진 건 20초 계속될 때만
            {
                if (!ZeroSince.TryGetValue(ck, out var z)) { ZeroSince[ck] = now; return; }
                if (now - z < TimeSpan.FromSeconds(20)) return;
            }
            ZeroSince.Remove(ck);
            Cache[ck] = v;
        }

        internal static int Cached(string ck) => Cache.TryGetValue(ck, out var v) ? v : -1;

        static string Resolve(string monitor)
        {
            var list = List();
            if (string.IsNullOrEmpty(monitor) || monitor == "all") return list.FirstOrDefault()?.Key;
            return list.FirstOrDefault(m => m.Key == monitor)?.Key
                ?? list.FirstOrDefault(m => m.Name.Equals(monitor, StringComparison.OrdinalIgnoreCase))?.Key;
        }

        /// 캐시된 값 (-1 = 모름)
        static readonly ConcurrentDictionary<string, DateTime> SetAt = new();   // 바꾼 직후엔 모니터가 예전 값을 답하기도 해서 8초는 읽은 값으로 덮지 않음
        public static int Get(string monitor, byte code)
        {
            var k = Resolve(monitor);
            return k != null && Cache.TryGetValue(k + "|" + code, out var v) ? v : -1;
        }

        public static int Set(string monitor, byte code, int value)
        {
            value = Math.Clamp(value, 0, 100);
            var all = string.IsNullOrEmpty(monitor) || monitor == "all";
            var target = all ? null : Resolve(monitor);
            if (!all && target == null) throw new Exception("모니터 없음 (연결 확인)");
            bool any = false;
            lock (L)
            {
                Each((key, name, h) =>
                {
                    if (!all && key != target) return;
                    if (!GetVCPFeatureAndVCPFeatureReply(h, code, IntPtr.Zero, out _, out var max) || max == 0) max = 100;
                    if (SetVCPFeature(h, code, (uint)Math.Round(value * max / 100.0))) { Cache[key + "|" + code] = value; ZeroSince.Remove(key + "|" + code); SetAt[key + "|" + code] = DateTime.Now; any = true; }
                });
            }
            if (!any) throw new Exception("모니터 응답 없음 (모니터 설정에서 DDC/CI 켜기 필요)");
            return value;
        }

        /// 짧게 누르기: 밝기는 0 ↔ 이전 값, 명암은 50(기본) ↔ 이전 값
        public static int Toggle(string monitor, byte code)
        {
            var key = (Resolve(monitor) ?? "") + "|" + code + "|" + (monitor ?? "");
            int low = code == Brightness ? 0 : 50;
            var cur = Get(monitor, code);
            if (cur != low) { BeforeToggle[key] = cur < 0 ? 100 : cur; return Set(monitor, code, low); }
            return Set(monitor, code, BeforeToggle.TryGetValue(key, out var prev) ? prev : (code == Brightness ? 100 : 50));
        }

        public static string Label(byte code) => code == Contrast ? "명암" : "밝기";

        /// 상태 알림용: { key: { b, c } }
        public static JsonObject Snapshot()
        {
            var o = new JsonObject();
            foreach (var m in List())
                o[m.Key] = new JsonObject { ["b"] = Get(m.Key, Brightness), ["c"] = Get(m.Key, Contrast), ["name"] = m.Name };
            return o;
        }

        // ---------------- 모니터 찾기 ----------------
        /// 모니터마다 (키, 이름, 물리 모니터 핸들)을 넘김. 키 = 장치 인스턴스 ID (예: 5&32d21ec4&0&UID4355)
        static void Each(Action<string, string, IntPtr> f)
        {
            var hms = new List<IntPtr>();
            EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, (hm, hdc, rc, d) => { hms.Add(hm); return true; }, IntPtr.Zero);
            foreach (var hm in hms)
            {
                var mi = new MONITORINFOEX { cbSize = Marshal.SizeOf<MONITORINFOEX>() };
                if (!GetMonitorInfo(hm, ref mi)) continue;
                var (key, model) = DeviceId(mi.szDevice);
                if (!GetNumberOfPhysicalMonitorsFromHMONITOR(hm, out var n) || n == 0) continue;
                var arr = new PHYSICAL_MONITOR[n];
                if (!GetPhysicalMonitorsFromHMONITOR(hm, n, arr)) continue;
                try
                {
                    var name = EdidName(model, key) ?? model ?? mi.szDevice.Replace(@"\\.\", "");
                    f(key ?? mi.szDevice, name, arr[0].hPhysicalMonitor);
                }
                finally { DestroyPhysicalMonitors(n, arr); }
            }
        }

        /// "\\.\DISPLAY1" -> ("5&32d21ec4&0&UID4355", "PHLC32C")
        static (string key, string model) DeviceId(string device)
        {
            var dd = new DISPLAY_DEVICE { cb = Marshal.SizeOf<DISPLAY_DEVICE>() };
            if (!EnumDisplayDevices(device, 0, ref dd, 1 /*EDD_GET_DEVICE_INTERFACE_NAME*/)) return (null, null);
            var parts = (dd.DeviceID ?? "").Split('#');   // \\?\DISPLAY#PHLC32C#5&32d21ec4&0&UID4355#{...}
            return parts.Length >= 3 ? (parts[2], parts[1]) : (null, null);
        }

        /// 레지스트리의 EDID에서 모니터 이름 (예: 27M2N5810)
        static string EdidName(string model, string key)
        {
            if (model == null || key == null) return null;
            try
            {
                using var k = Registry.LocalMachine.OpenSubKey($@"SYSTEM\CurrentControlSet\Enum\DISPLAY\{model}\{key}\Device Parameters");
                if (k?.GetValue("EDID") is not byte[] e || e.Length < 128) return null;
                for (int off = 54; off <= 108; off += 18)
                    if (e[off] == 0 && e[off + 1] == 0 && e[off + 3] == 0xFC)
                        return Encoding.ASCII.GetString(e, off + 5, 13).Split('\n')[0].Trim();
            }
            catch { }
            return null;
        }

        // ---------------- Win32 ----------------
        delegate bool MonitorEnumProc(IntPtr hMonitor, IntPtr hdc, IntPtr rect, IntPtr data);
        [DllImport("user32.dll")] static extern bool EnumDisplayMonitors(IntPtr hdc, IntPtr clip, MonitorEnumProc f, IntPtr data);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern bool GetMonitorInfo(IntPtr hm, ref MONITORINFOEX mi);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern bool EnumDisplayDevices(string device, uint i, ref DISPLAY_DEVICE dd, uint flags);
        [DllImport("dxva2.dll")] static extern bool GetNumberOfPhysicalMonitorsFromHMONITOR(IntPtr hm, out uint n);
        [DllImport("dxva2.dll")] static extern bool GetPhysicalMonitorsFromHMONITOR(IntPtr hm, uint n, [Out] PHYSICAL_MONITOR[] arr);
        [DllImport("dxva2.dll")] static extern bool DestroyPhysicalMonitors(uint n, PHYSICAL_MONITOR[] arr);
        [DllImport("dxva2.dll")] static extern bool GetVCPFeatureAndVCPFeatureReply(IntPtr h, byte code, IntPtr type, out uint cur, out uint max);
        [DllImport("dxva2.dll")] static extern bool SetVCPFeature(IntPtr h, byte code, uint value);

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        struct PHYSICAL_MONITOR { public IntPtr hPhysicalMonitor; [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string desc; }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        struct MONITORINFOEX
        {
            public int cbSize; public int l, t, r, b, wl, wt, wr, wb; public uint dwFlags;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string szDevice;
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        struct DISPLAY_DEVICE
        {
            public int cb;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string DeviceName;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string DeviceString;
            public uint StateFlags;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string DeviceID;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string DeviceKey;
        }
    }
}
