using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Sockets;
using System.Text;

namespace MyDeck
{
    /// OpenRGB SDK 서버(기본 127.0.0.1:6742)와 직접 대화하는 작은 클라이언트.
    /// 파이썬이나 다른 도구 없이, OpenRGB에서 'SDK 서버'만 켜져 있으면 됨.
    /// 쓰는 것: 장치 목록·모드·LED 색 읽기, 모드 바꾸기, LED 색 칠하기, 프로필 목록·불러오기·저장.
    sealed class OpenRgbClient : IDisposable
    {
        const uint ClientProto = 3;   // 모드 모양이 단순한 판(3)으로 대화. 서버가 더 새것이면 서버가 맞춰 줌
        const int ReqCount = 0, ReqData = 1, ReqProto = 40, SetName = 50,
                  ReqProfiles = 150, SaveProfile = 151, LoadProfile = 152,
                  UpdateLeds = 1050, UpdateMode = 1101;

        public sealed class Mode { public int Index; public string Name; public uint ColorMode; public byte[] Raw; }
        public sealed class Device
        {
            public int Index; public string Name; public int ActiveMode;
            public List<Mode> Modes = new(); public int LedCount; public List<uint> Colors = new();
            public bool Lit => Colors.Any(c => (c & 0xFFFFFF) != 0);
            public Mode FindMode(params string[] names) => names.Select(n => Modes.FirstOrDefault(m => m.Name.Equals(n, StringComparison.OrdinalIgnoreCase))).FirstOrDefault(m => m != null);
        }

        readonly TcpClient _tcp;
        readonly NetworkStream _s;
        uint _proto;
        public List<Device> Devices { get; } = new();

        static OpenRgbClient() { try { Encoding.RegisterProvider(CodePagesEncodingProvider.Instance); } catch { } }

        public OpenRgbClient(string host = "127.0.0.1", int port = 6742, int timeoutMs = 3000)
        {
            _tcp = new TcpClient { NoDelay = true, ReceiveTimeout = timeoutMs, SendTimeout = timeoutMs };
            var ar = _tcp.BeginConnect(host, port, null, null);
            if (!ar.AsyncWaitHandle.WaitOne(timeoutMs) || !_tcp.Connected) { _tcp.Close(); throw new Exception("OpenRGB 연결 실패 (OpenRGB SDK 서버 켜기 필요)"); }
            _tcp.EndConnect(ar);
            _s = _tcp.GetStream();
            Send(0, ReqProto, BitConverter.GetBytes(ClientProto));
            var (_, pid, data) = Read(1500, allowTimeout: true);
            _proto = pid == ReqProto && data.Length >= 4 ? Math.Min(ClientProto, BitConverter.ToUInt32(data, 0)) : 0;
            Send(0, SetName, Encoding.UTF8.GetBytes("MyDeck\0"));
            Refresh();
        }

        public void Dispose() { try { _s?.Dispose(); _tcp?.Close(); } catch { } }

        // ---------- 보내기·받기 ----------
        void Send(uint dev, int id, byte[] data)
        {
            data ??= Array.Empty<byte>();
            var buf = new byte[16 + data.Length];
            Encoding.ASCII.GetBytes("ORGB").CopyTo(buf, 0);
            BitConverter.GetBytes(dev).CopyTo(buf, 4);
            BitConverter.GetBytes((uint)id).CopyTo(buf, 8);
            BitConverter.GetBytes((uint)data.Length).CopyTo(buf, 12);
            data.CopyTo(buf, 16);
            _s.Write(buf, 0, buf.Length);
        }

        void ReadExact(byte[] b)
        {
            int got = 0;
            while (got < b.Length)
            {
                int n = _s.Read(b, got, b.Length - got);
                if (n <= 0) throw new IOException("OpenRGB 연결 끊김");
                got += n;
            }
        }

        (uint dev, int id, byte[] data) Read(int timeoutMs = 3000, bool allowTimeout = false)
        {
            _tcp.ReceiveTimeout = timeoutMs;
            var h = new byte[16];
            try { ReadExact(h); }
            catch (IOException) when (allowTimeout) { return (0, -1, Array.Empty<byte>()); }
            if (Encoding.ASCII.GetString(h, 0, 4) != "ORGB") throw new IOException("OpenRGB 응답 오류");
            var data = new byte[BitConverter.ToUInt32(h, 12)];
            ReadExact(data);
            return (BitConverter.ToUInt32(h, 4), (int)BitConverter.ToUInt32(h, 8), data);
        }

        byte[] Request(uint dev, int id, byte[] data = null)
        {
            Send(dev, id, data);
            for (int i = 0; i < 20; i++)
            {
                var (_, pid, d) = Read();
                if (pid == id) return d;   // 그 사이 온 다른 알림(장치 바뀜 등)은 건너뜀
            }
            throw new IOException("OpenRGB 응답 없음");
        }

        // ---------- 읽기 ----------
        sealed class Rd
        {
            readonly byte[] _b; public int P;
            public Rd(byte[] b, int p = 0) { _b = b; P = p; }
            public uint U32() { var v = BitConverter.ToUInt32(_b, P); P += 4; return v; }
            public int I32() { var v = BitConverter.ToInt32(_b, P); P += 4; return v; }
            public ushort U16() { var v = BitConverter.ToUInt16(_b, P); P += 2; return v; }
            public string Str()
            {
                int n = U16();
                var s = Decode(_b, P, n);
                P += n;
                return s;
            }
            public void Skip(int n) => P += n;
        }

        /// 이름은 보통 UTF-8, 한글 윈도우에서 저장한 프로필은 CP949일 때가 있음
        static string Decode(byte[] b, int at, int n)
        {
            var raw = new byte[n];
            Array.Copy(b, at, raw, 0, n);
            try { return new UTF8Encoding(false, true).GetString(raw).TrimEnd('\0'); }
            catch
            {
                try { return Encoding.GetEncoding(949).GetString(raw).TrimEnd('\0'); }
                catch { return Encoding.UTF8.GetString(raw).TrimEnd('\0'); }
            }
        }

        public void Refresh()
        {
            Devices.Clear();
            var cnt = BitConverter.ToUInt32(Request(0, ReqCount), 0);
            for (uint i = 0; i < cnt; i++)
            {
                var d = Request(i, ReqData, _proto > 0 ? BitConverter.GetBytes(_proto) : null);
                try { Devices.Add(Parse((int)i, d)); } catch (Exception e) { Log.Write($"OpenRGB 장치 {i} 읽기 실패: {e.Message}"); }
            }
        }

        Device Parse(int index, byte[] b)
        {
            var r = new Rd(b);
            r.U32();                 // data size
            r.I32();                 // type
            var dev = new Device { Index = index, Name = r.Str() };
            if (_proto >= 1) r.Str(); // vendor
            r.Str(); r.Str(); r.Str(); r.Str();   // description, version, serial, location
            int nModes = r.U16();
            dev.ActiveMode = r.I32();
            for (int m = 0; m < nModes; m++)
            {
                int start = r.P;
                var mode = new Mode { Index = m, Name = r.Str() };
                r.I32(); r.U32();                // value, flags
                r.U32(); r.U32();                // speed min/max
                if (_proto >= 3) { r.U32(); r.U32(); }   // brightness min/max
                r.U32(); r.U32();                // colors min/max
                r.U32();                         // speed
                if (_proto >= 3) r.U32();        // brightness
                r.U32();                         // direction
                mode.ColorMode = r.U32();
                int nc = r.U16(); r.Skip(nc * 4);
                mode.Raw = b.Skip(start).Take(r.P - start).ToArray();
                dev.Modes.Add(mode);
            }
            int nZones = r.U16();
            for (int z = 0; z < nZones; z++)
            {
                r.Str(); r.I32(); r.U32(); r.U32(); r.U32();
                int mlen = r.U16();
                r.Skip(mlen);
                if (_proto >= 4) { int ns = r.U16(); for (int q = 0; q < ns; q++) { r.Str(); r.I32(); r.U32(); r.U32(); } }
            }
            dev.LedCount = r.U16();
            for (int l = 0; l < dev.LedCount; l++) { r.Str(); r.U32(); }
            int ncol = r.U16();
            for (int c = 0; c < ncol; c++) dev.Colors.Add(r.U32());
            return dev;
        }

        // ---------- 바꾸기 ----------
        public void SetMode(Device d, Mode m)
        {
            var data = new byte[8 + m.Raw.Length];
            BitConverter.GetBytes((uint)data.Length).CopyTo(data, 0);
            BitConverter.GetBytes(m.Index).CopyTo(data, 4);
            m.Raw.CopyTo(data, 8);
            Send((uint)d.Index, UpdateMode, data);
            d.ActiveMode = m.Index;
        }

        /// 색 0xRRGGBB → OpenRGB는 R,G,B,0 순서 바이트
        public static uint Pack(int rgb) => (uint)(((rgb >> 16) & 0xFF) | (((rgb >> 8) & 0xFF) << 8) | ((rgb & 0xFF) << 16));

        public void SetLeds(Device d, IList<uint> colors)
        {
            int n = colors.Count;
            var data = new byte[6 + n * 4];
            BitConverter.GetBytes((uint)data.Length).CopyTo(data, 0);
            BitConverter.GetBytes((ushort)n).CopyTo(data, 4);
            for (int i = 0; i < n; i++) BitConverter.GetBytes(colors[i]).CopyTo(data, 6 + i * 4);
            Send((uint)d.Index, UpdateLeds, data);
            d.Colors = colors.ToList();
        }

        /// 모든 장치를 한 색으로 (Static·Direct 모드로 바꾼 뒤 LED 칠하기). 메모리(DRAM)는 가끔 씹혀서 3번 보냄
        public void SetAll(int rgb)
        {
            var col = Pack(rgb);
            foreach (var d in Devices)
            {
                if (d.LedCount == 0) continue;
                var m = d.FindMode("Static", "Direct");
                try { if (m != null) SetMode(d, m); SetLeds(d, Enumerable.Repeat(col, d.LedCount).ToList()); }
                catch (Exception e) { Log.Write($"조명 {d.Name}: {e.Message}"); }
            }
            FixDram(rgb == 0 ? 0u : col, true);
        }

        public void FixDram(uint? col = null, bool given = false)
        {
            var rams = Devices.Where(d => d.Name.Contains("DRAM", StringComparison.OrdinalIgnoreCase) && d.LedCount > 0).ToList();
            if (rams.Count == 0) return;
            if (!given) try { Refresh(); rams = Devices.Where(d => d.Name.Contains("DRAM", StringComparison.OrdinalIgnoreCase) && d.LedCount > 0).ToList(); } catch { }
            for (int k = 0; k < 3; k++)
            {
                foreach (var d in rams)
                {
                    var cols = given ? Enumerable.Repeat(col ?? 0, d.LedCount).ToList() : d.Colors.ToList();
                    bool black = cols.All(c => (c & 0xFFFFFF) == 0);
                    try
                    {
                        if (black && d.FindMode("Off") is { } off) SetMode(d, off);
                        else { if (d.FindMode("Static") is { } st) SetMode(d, st); SetLeds(d, cols); }
                    }
                    catch { }
                }
                System.Threading.Thread.Sleep(250);
            }
        }

        public bool AnyLit => Devices.Any(d => d.Lit);

        public List<string> Profiles()
        {
            var d = Request(0, ReqProfiles);
            var r = new Rd(d);
            r.U32();
            int n = r.U16();
            var list = new List<string>();
            for (int i = 0; i < n; i++) list.Add(r.Str());
            return list;
        }

        public void Load(string name) => Send(0, LoadProfile, Encoding.UTF8.GetBytes(name + "\0"));
        public void Save(string name) => Send(0, SaveProfile, Encoding.UTF8.GetBytes(name + "\0"));
    }
}
