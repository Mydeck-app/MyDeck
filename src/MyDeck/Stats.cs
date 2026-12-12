using System;
using System.Linq;
using System.Net.NetworkInformation;
using System.Runtime.InteropServices;
using System.Text.Json.Nodes;

namespace MyDeck
{
    /// PC 상태 버튼: CPU·GPU·RAM 사용률, GPU 온도, 네트워크 속도 (PC 상태 버튼이 있을 때만 1초마다 잼)
    static class Stats
    {
        static readonly object L = new();
        static DateTime _at = DateTime.MinValue;
        static JsonObject _last = new();
        static ulong _idle0, _kern0, _user0;
        static long _rx0, _tx0; static DateTime _netAt;

        public static JsonObject Snapshot()
        {
            lock (L)
            {
                if ((DateTime.Now - _at).TotalMilliseconds < 900) return (JsonObject)_last.DeepClone();
                _at = DateTime.Now;
                var o = new JsonObject { ["cpu"] = Cpu() };
                var ms = new MEMORYSTATUSEX { dwLength = (uint)Marshal.SizeOf<MEMORYSTATUSEX>() };
                if (GlobalMemoryStatusEx(ref ms))
                {
                    o["ram"] = (int)ms.dwMemoryLoad;
                    o["ramUsed"] = Math.Round((ms.ullTotalPhys - ms.ullAvailPhys) / 1073741824.0, 1);
                    o["ramTotal"] = Math.Round(ms.ullTotalPhys / 1073741824.0);
                }
                var (gpu, temp, clk, mclk) = Gpu();
                o["gpu"] = gpu; o["gpuTemp"] = temp; o["gpuClock"] = clk; o["gpuMemClock"] = mclk;
                o["cpuMhz"] = CpuMhz();
                o["cpuTemp"] = CpuTemp();
                o["cpuW"] = CpuTempHelper.ReadPower();   // 도우미(PawnIO)가 읽은 패키지 전력, 없으면 -1
                o["gpuW"] = GpuPower();                  // NVIDIA 보드 전력, 없으면 -1
                o["ramMts"] = RamSpeed();
                if (CpuName() is { Length: > 0 } cn) o["cpuName"] = cn;
                if (_gpuName != "") o["gpuName"] = _gpuName;
                if (_ramName != "") o["ramName"] = _ramName;
                o["drives"] = Drives();
                var (mouse, kbd) = InputDev.Get();   // 마우스 · 키보드 버튼이 있을 때만
                if (mouse != null) o["mouse"] = mouse;
                if (kbd != null) o["kbd"] = kbd;
                if (InputDev.Wireless() is { } wl) o["wl"] = wl;   // 무선 키보드 연결 · 배터리
                var (down, up) = Net();
                o["down"] = (double)down; o["up"] = (double)up;   // double: 큰 값도 Int()로 읽히게
                _last = o;
                return (JsonObject)o.DeepClone();
            }
        }

        // ---------- 드라이브 남은 용량·전체 용량 (탐색기처럼 1024 단위 GB, 30초마다) ----------
        static JsonArray _drives; static DateTime _drivesAt;
        static JsonArray Drives()
        {
            if (_drives == null || (DateTime.Now - _drivesAt).TotalSeconds > 30)
            {
                var arr = new JsonArray();
                try
                {
                    foreach (var d in System.IO.DriveInfo.GetDrives())
                    {
                        try
                        {
                            if (d.DriveType != System.IO.DriveType.Fixed || !d.IsReady) continue;
                            arr.Add(new JsonObject { ["n"] = d.Name.TrimEnd('\\'), ["free"] = Math.Round(d.AvailableFreeSpace / 1073741824.0, 1), ["total"] = Math.Round(d.TotalSize / 1073741824.0, 1) });
                        }
                        catch { }
                    }
                }
                catch { }
                _drives = arr; _drivesAt = DateTime.Now;
            }
            return (JsonArray)_drives.DeepClone();
        }

        // ---------- CPU (지난번과 비교한 사용 시간) ----------
        static int Cpu()
        {
            if (!GetSystemTimes(out var idle, out var kern, out var user)) return -1;
            ulong i = idle.U, k = kern.U, u = user.U;
            ulong di = i - _idle0, dk = k - _kern0, du = u - _user0;
            bool first = _kern0 == 0;
            _idle0 = i; _kern0 = k; _user0 = u;
            ulong total = dk + du;   // kernel 시간에 idle이 들어 있음
            if (first || total == 0) return -1;
            return (int)Math.Round(Math.Clamp((total - di) * 100.0 / total, 0, 100));
        }

        // ---------- GPU (NVIDIA: 드라이버의 nvml.dll) ----------
        static bool _nvTried, _nvOk; static IntPtr _nvDev;
        static (int util, int temp, int clock, int memClock) Gpu()
        {
            try
            {
                if (!_nvTried)
                {
                    _nvTried = true;
                    _nvOk = nvmlInit_v2() == 0 && nvmlDeviceGetHandleByIndex_v2(0, out _nvDev) == 0;
                    if (!_nvOk) Log.Write("GPU 사용률: NVIDIA 그래픽카드 없음 (표시 안 함)");
                }
                if (!_nvOk) return (-1, -1, -1, -1);
                int u = nvmlDeviceGetUtilizationRates(_nvDev, out var r) == 0 ? (int)r.gpu : -1;
                int t = nvmlDeviceGetTemperature(_nvDev, 0, out var c) == 0 ? (int)c : -1;
                int g = nvmlDeviceGetClockInfo(_nvDev, 0 /*그래픽*/, out var gc) == 0 ? (int)gc : -1;
                int m = nvmlDeviceGetClockInfo(_nvDev, 2 /*메모리*/, out var mc) == 0 ? (int)mc : -1;
                return (u, t, g, m);
            }
            catch (DllNotFoundException) { _nvOk = false; return (-1, -1, -1, -1); }
            catch (EntryPointNotFoundException) { _nvOk = false; return (-1, -1, -1, -1); }
        }

        static int GpuPower()
        {
            try { return _nvOk && nvmlDeviceGetPowerUsage(_nvDev, out var mw) == 0 ? (int)Math.Round(mw / 1000.0) : -1; }
            catch { return -1; }
        }

        // ---------- CPU 클럭: 기본 클럭 × 지금 성능(%) = 실제로 도는 속도 (작업 관리자 '속도'와 같음) ----------
        static IntPtr _pdhQ, _pdhC; static bool _pdhTried; static int _baseMhz;
        static int CpuMhz()
        {
            try
            {
                if (!_pdhTried)
                {
                    _pdhTried = true;
                    using var k = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(@"HARDWARE\DESCRIPTION\System\CentralProcessor\0");
                    _baseMhz = k?.GetValue("~MHz") is int mhz ? mhz : 0;
                    if (PdhOpenQueryW(null, IntPtr.Zero, out _pdhQ) != 0 || PdhAddEnglishCounterW(_pdhQ, @"\Processor Information(_Total)\% Processor Performance", IntPtr.Zero, out _pdhC) != 0) _pdhC = IntPtr.Zero;
                    if (_pdhC != IntPtr.Zero) PdhCollectQueryData(_pdhQ);
                    return -1;
                }
                if (_pdhC == IntPtr.Zero || _baseMhz <= 0) return -1;
                if (PdhCollectQueryData(_pdhQ) != 0) return -1;
                if (PdhGetFormattedCounterValue(_pdhC, 0x200 /*DOUBLE*/, IntPtr.Zero, out var v) != 0 || v.Status != 0) return -1;
                return (int)Math.Round(_baseMhz * v.Value / 100);
            }
            catch { return -1; }
        }

        // ---------- 제품 이름 (버튼 위 작은 글씨) ----------
        static string _cpuName; static string _gpuName = "", _ramName = "";
        static string CpuName()
        {
            if (_cpuName != null) return _cpuName;
            try
            {
                using var k = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(@"HARDWARE\DESCRIPTION\System\CentralProcessor\0");
                _cpuName = ShortCpu(k?.GetValue("ProcessorNameString") as string ?? "");
            }
            catch { _cpuName = ""; }
            return _cpuName;
        }
        static string Squash(string s) => System.Text.RegularExpressions.Regex.Replace(s, @"\s+", " ").Trim();
        /// "AMD Ryzen 7 9800X3D 8-Core Processor" → "Ryzen 7 9800X3D", "Intel(R) Core(TM) i7-14700K" → "Core i7-14700K"
        public static string ShortCpu(string n)
        {
            n = System.Text.RegularExpressions.Regex.Replace(n, @"^\s*\d+(st|nd|rd|th) Gen\s+", "");
            n = System.Text.RegularExpressions.Regex.Replace(n, @"\((R|TM|tm|r)\)|\bCPU\b|@.*$|\b\d+-Core\b|\bProcessor\b|\b(with|w/) Radeon.*$|^\s*(AMD|Intel)\b", " ");
            return Squash(n);
        }
        /// "NVIDIA GeForce RTX 5080" → "RTX 5080", "AMD Radeon RX 7900 XTX" → "Radeon RX 7900 XTX", "Intel(R) Arc(TM) A770 Graphics" → "Arc A770"
        public static string ShortGpu(string n)
        {
            n = System.Text.RegularExpressions.Regex.Replace(n, @"\((R|TM|tm|r)\)|^\s*(NVIDIA|AMD|Intel)\b|\bGeForce\b|\bGraphics\b", " ");
            return Squash(n);
        }
        static string MemType(int t) => t switch { 34 => "DDR5", 35 => "LPDDR5", 26 => "DDR4", 30 => "LPDDR4", 24 => "DDR3", _ => "" };

        // ---------- RAM 속도 · 제조사 · GPU 이름 (바뀌지 않으니 한 번만, 뒤에서) ----------
        static int _ramMts = -1; static bool _ramTried;
        static int RamSpeed()
        {
            if (!_ramTried)
            {
                _ramTried = true;
                System.Threading.Tasks.Task.Run(() =>
                {
                    try
                    {
                        const string ps = "$m = @(Get-CimInstance Win32_PhysicalMemory); $g = @(Get-CimInstance Win32_VideoController | ForEach-Object Name); " +
                            "[pscustomobject]@{ mts = ($m | Measure-Object ConfiguredClockSpeed -Maximum).Maximum; maker = \"$($m[0].Manufacturer)\"; type = [int]$m[0].SMBIOSMemoryType; gpus = $g } | ConvertTo-Json -Compress";
                        var enc = Convert.ToBase64String(System.Text.Encoding.Unicode.GetBytes(ps));
                        var psi = new System.Diagnostics.ProcessStartInfo("powershell.exe", "-NoProfile -NonInteractive -EncodedCommand " + enc)
                        { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, StandardOutputEncoding = System.Text.Encoding.UTF8 };
                        using var p = System.Diagnostics.Process.Start(psi);
                        var s = p.StandardOutput.ReadToEnd().Trim();
                        p.WaitForExit(15000);
                        var j = JsonNode.Parse(s);
                        if (j.Int("mts", 0) > 0) _ramMts = j.Int("mts", 0);
                        var maker = j.Str("maker").Trim();
                        if (maker.Equals("Unknown", StringComparison.OrdinalIgnoreCase) || maker.StartsWith("0")) maker = "";
                        _ramName = Squash(maker + " " + MemType(j.Int("type", 0)));
                        var gpus = (j["gpus"] as JsonArray)?.Select(x => x?.ToString() ?? "").ToList()
                                   ?? (j.Str("gpus") is { Length: > 0 } one ? new System.Collections.Generic.List<string> { one } : new());
                        var gpu = gpus.FirstOrDefault(x => x.Contains("NVIDIA", StringComparison.OrdinalIgnoreCase))
                               ?? gpus.FirstOrDefault(x => System.Text.RegularExpressions.Regex.IsMatch(x, @"Radeon\s+RX|Arc", System.Text.RegularExpressions.RegexOptions.IgnoreCase))
                               ?? gpus.FirstOrDefault(x => !x.Contains("Basic", StringComparison.OrdinalIgnoreCase) && !x.Contains("Virtual", StringComparison.OrdinalIgnoreCase)) ?? "";
                        _gpuName = ShortGpu(gpu);
                    }
                    catch (Exception e) { Log.Write("하드웨어 이름 못 읽음: " + e.Message); }
                });
            }
            return _ramMts;
        }

        // ---------- CPU 온도: 윈도우는 그냥은 안 알려 줌 → LibreHardwareMonitor(관리자로 실행, 웹 서버 켜기)가 있으면 거기서 ----------
        static int _cpuTemp = -1; static DateTime _lhmAt; static int _lhmBusy;
        static readonly System.Net.Http.HttpClient Http = new() { Timeout = TimeSpan.FromMilliseconds(800) };
        static int CpuTemp()
        {
            // PawnIO 도우미가 적은 값이 있으면 그걸로, 없으면 도우미를 켜 보고 그동안은 LibreHardwareMonitor
            int pt = CpuTempHelper.Read();
            if (pt > 0) return pt;
            CpuTempHelper.EnsureRunning();
            if ((DateTime.Now - _lhmAt).TotalSeconds >= 2 && System.Threading.Interlocked.Exchange(ref _lhmBusy, 1) == 0)
            {
                _lhmAt = DateTime.Now;
                System.Threading.Tasks.Task.Run(async () =>
                {
                    try { _cpuTemp = FindCpuTemp(JsonNode.Parse(await Http.GetStringAsync("http://127.0.0.1:8085/data.json"))); }
                    catch { _cpuTemp = -1; }
                    finally { _lhmBusy = 0; }
                });
            }
            return _cpuTemp;
        }

        /// LibreHardwareMonitor 나무에서 CPU 아래 Temperatures의 대표 값 (Tctl/Tdie · Package · 첫 값 순)
        static int FindCpuTemp(JsonNode root)
        {
            JsonNode cpu = null;
            void Walk(JsonNode n)
            {
                if (n == null || cpu != null) return;
                var img = n.Str("ImageURL");
                if (img.Contains("cpu", StringComparison.OrdinalIgnoreCase)) { cpu = n; return; }
                if (n["Children"] is JsonArray ch) foreach (var c in ch) Walk(c);
            }
            Walk(root);
            if (cpu == null) return -1;
            var temps = new System.Collections.Generic.List<(string name, double v)>();
            void Grab(JsonNode n, bool inTemp)
            {
                if (n == null) return;
                var text = n.Str("Text");
                bool t = inTemp || text == "Temperatures";
                if (inTemp && n.Str("Value") is var val && val.Contains('°'))
                {
                    var num = new string(val.TakeWhile(ch => char.IsDigit(ch) || ch == '.' || ch == ',').ToArray()).Replace(',', '.');
                    if (double.TryParse(num, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var d)) temps.Add((text, d));
                }
                if (n["Children"] is JsonArray ch) foreach (var c in ch) Grab(c, t);
            }
            Grab(cpu, false);
            if (temps.Count == 0) return -1;
            var best = temps.FirstOrDefault(x => x.name.Contains("Tctl", StringComparison.OrdinalIgnoreCase) || x.name.Contains("Tdie", StringComparison.OrdinalIgnoreCase));
            if (best.name == null) best = temps.FirstOrDefault(x => x.name.Contains("Package", StringComparison.OrdinalIgnoreCase));
            if (best.name == null) best = temps[0];
            return (int)Math.Round(best.v);
        }

        // ---------- 네트워크 (초당 바이트) ----------
        static (long down, long up) Net()
        {
            long rx = 0, tx = 0;
            try
            {
                foreach (var n in NetworkInterface.GetAllNetworkInterfaces())
                {
                    if (n.OperationalStatus != OperationalStatus.Up) continue;
                    if (n.NetworkInterfaceType is NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel) continue;
                    // Tailscale 같은 가상 장치는 실제 장치와 겹쳐 세지 않게 뺌
                    var d = (n.Description + " " + n.Name).ToLowerInvariant();
                    if (d.Contains("tailscale") || d.Contains("wintun") || d.Contains("virtual") || d.Contains("hyper-v") || d.Contains("vethernet")) continue;
                    var s = n.GetIPStatistics();
                    rx += s.BytesReceived; tx += s.BytesSent;
                }
            }
            catch { return (-1, -1); }
            var now = DateTime.Now;
            double sec = (now - _netAt).TotalSeconds;
            bool first = _netAt == default;
            long dr = rx - _rx0, dt = tx - _tx0;
            _rx0 = rx; _tx0 = tx; _netAt = now;
            if (first || sec <= 0 || dr < 0 || dt < 0) return (-1, -1);
            return ((long)(dr / sec), (long)(dt / sec));
        }

        /// 1234567 → "1.2 MB/s"
        public static string Speed(long b) => b < 0 ? "-" : b >= 1048576 ? $"{b / 1048576.0:0.0} MB/s" : b >= 1024 ? $"{b / 1024.0:0} KB/s" : $"{b} B/s";

        [StructLayout(LayoutKind.Sequential)] struct FILETIME { public uint Lo, Hi; public ulong U => ((ulong)Hi << 32) | Lo; }
        [DllImport("kernel32.dll")] static extern bool GetSystemTimes(out FILETIME idle, out FILETIME kernel, out FILETIME user);

        [StructLayout(LayoutKind.Sequential)]
        struct MEMORYSTATUSEX
        {
            public uint dwLength, dwMemoryLoad;
            public ulong ullTotalPhys, ullAvailPhys, ullTotalPageFile, ullAvailPageFile, ullTotalVirtual, ullAvailVirtual, ullAvailExtendedVirtual;
        }
        [DllImport("kernel32.dll")] static extern bool GlobalMemoryStatusEx(ref MEMORYSTATUSEX m);

        [StructLayout(LayoutKind.Sequential)] struct NvUtil { public uint gpu, memory; }
        [DllImport("nvml.dll")] static extern int nvmlInit_v2();
        [DllImport("nvml.dll")] static extern int nvmlDeviceGetHandleByIndex_v2(uint i, out IntPtr dev);
        [DllImport("nvml.dll")] static extern int nvmlDeviceGetUtilizationRates(IntPtr dev, out NvUtil u);
        [DllImport("nvml.dll")] static extern int nvmlDeviceGetTemperature(IntPtr dev, int sensor, out uint temp);
        [DllImport("nvml.dll")] static extern int nvmlDeviceGetPowerUsage(IntPtr dev, out uint milliwatts);
        [DllImport("nvml.dll")] static extern int nvmlDeviceGetClockInfo(IntPtr dev, int type, out uint mhz);

        [StructLayout(LayoutKind.Sequential)] struct PDH_VALUE { public uint Status; public uint pad; public double Value; }
        [DllImport("pdh.dll", CharSet = CharSet.Unicode)] static extern int PdhOpenQueryW(string src, IntPtr user, out IntPtr q);
        [DllImport("pdh.dll", CharSet = CharSet.Unicode)] static extern int PdhAddEnglishCounterW(IntPtr q, string path, IntPtr user, out IntPtr c);
        [DllImport("pdh.dll")] static extern int PdhCollectQueryData(IntPtr q);
        [DllImport("pdh.dll")] static extern int PdhGetFormattedCounterValue(IntPtr c, uint fmt, IntPtr type, out PDH_VALUE v);
    }
}
