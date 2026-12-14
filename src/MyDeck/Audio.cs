using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;

namespace MyDeck
{
    /// 윈도우 Core Audio로 직접 출력 장치 전환 / 볼륨 / 음소거 / 마이크를 다룸
    static partial class Audio
    {
        public record Device(string Id, string Name);

        const int Render = 0, Capture = 1;
        const int DEVICE_STATE_ACTIVE = 1;
        static readonly object L = new object();

        static IMMDeviceEnumerator Enum() => (IMMDeviceEnumerator)new MMDeviceEnumeratorCom();

        public static List<Device> List(bool capture)
        {
            var res = new List<Device>();
            lock (L)
            {
                var en = Enum();
                try
                {
                    Check(en.EnumAudioEndpoints(capture ? Capture : Render, DEVICE_STATE_ACTIVE, out var col));
                    col.GetCount(out var n);
                    for (uint i = 0; i < n; i++)
                    {
                        col.Item(i, out var d);
                        res.Add(new Device(Id(d), Name(d)));
                        Marshal.ReleaseComObject(d);
                    }
                    Marshal.ReleaseComObject(col);
                }
                finally { Marshal.ReleaseComObject(en); }
            }
            return res;
        }

        public static Device Default(bool capture)
        {
            lock (L)
            {
                var en = Enum();
                try
                {
                    if (en.GetDefaultAudioEndpoint(capture ? Capture : Render, 1 /*eMultimedia*/, out var d) != 0 || d == null) return null;
                    var r = new Device(Id(d), Name(d));
                    Marshal.ReleaseComObject(d);
                    return r;
                }
                finally { Marshal.ReleaseComObject(en); }
            }
        }

        /// 기본 출력 장치가 헤드셋/이어폰인지 스피커인지 ("헤드셋" | "스피커")
        public static string OutputKind()
        {
            try
            {
                lock (L)
                {
                    var en = Enum();
                    IMMDevice d = null;
                    try
                    {
                        if (en.GetDefaultAudioEndpoint(Render, 1 /*eMultimedia*/, out d) != 0 || d == null) return "스피커";
                        uint ff = FormFactor(d);
                        if (ff == 3 /*Headphones*/ || ff == 5 /*Headset*/) return "헤드셋";
                        var n = Name(d) ?? "";
                        if (IsHeadsetName(n)) return "헤드셋";
                        return "스피커";
                    }
                    finally
                    {
                        if (d != null) Marshal.ReleaseComObject(d);
                        Marshal.ReleaseComObject(en);
                    }
                }
            }
            catch { return "스피커"; }
        }

        static bool IsHeadsetName(string name)
        {
            var s = (name ?? "").ToLowerInvariant();
            return s.Contains("headset") || s.Contains("headphone") || s.Contains("earphone")
                || s.Contains("헤드셋") || s.Contains("헤드폰") || s.Contains("이어폰")
                || s.Contains("blackshark") || s.Contains("airpods") || s.Contains("buds");
        }

        static uint FormFactor(IMMDevice d)
        {
            if (d.OpenPropertyStore(0, out var ps) != 0) return 0;
            try
            {
                var key = new PROPERTYKEY { fmtid = new Guid("1da5d803-d492-4edd-8c23-e0c0ffee7f0e"), pid = 0 };
                if (ps.GetValue(ref key, out var pv) != 0) return 0;
                try { return pv.vt is 19 /*VT_UI4*/ or 3 /*VT_I4*/ ? unchecked((uint)pv.p.ToInt64()) : 0; }
                finally { PropVariantClear(ref pv); }
            }
            catch { return 0; }
            finally { Marshal.ReleaseComObject(ps); }
        }

        /// 이름 일부로 입력 장치(마이크)를 찾아 기본 장치로
        public static string SetInput(string nameOrId) => SetDefault(nameOrId, true);

        /// 이름 일부(예: "KA13")로 출력 장치를 찾아 기본 장치로
        public static string SetOutput(string nameOrId) => SetDefault(nameOrId, false);

        static string SetDefault(string nameOrId, bool capture)
        {
            var key = (nameOrId ?? "").Trim();
            if (key.Length == 0) throw new Exception("장치 이름 없음");
            var all = List(capture);
            var d = all.FirstOrDefault(x => x.Id == key)
                 ?? all.FirstOrDefault(x => x.Name.Equals(key, StringComparison.OrdinalIgnoreCase))
                 ?? all.FirstOrDefault(x => x.Name.IndexOf(key, StringComparison.OrdinalIgnoreCase) >= 0);
            if (d == null) throw new Exception($"'{key}' 장치 없음 (연결 확인)");
            var pc = (IPolicyConfig)new PolicyConfigClientCom();
            try
            {
                for (int role = 0; role < 3; role++) Check(pc.SetDefaultEndpoint(d.Id, role));
            }
            finally { Marshal.ReleaseComObject(pc); }
            return (capture ? "입력: " : "출력: ") + d.Name;
        }

        static T WithVolume<T>(bool capture, Func<IAudioEndpointVolume, T> f)
        {
            lock (L)
            {
                var en = Enum();
                IMMDevice d = null; object o = null;
                try
                {
                    Check(en.GetDefaultAudioEndpoint(capture ? Capture : Render, 1, out d));
                    var iid = typeof(IAudioEndpointVolume).GUID;
                    Check(d.Activate(ref iid, 23 /*CLSCTX_ALL*/, IntPtr.Zero, out o));
                    return f((IAudioEndpointVolume)o);
                }
                finally
                {
                    if (o != null) Marshal.ReleaseComObject(o);
                    if (d != null) Marshal.ReleaseComObject(d);
                    Marshal.ReleaseComObject(en);
                }
            }
        }

        public static int GetVolume(bool capture = false) => WithVolume(capture, v => { v.GetMasterVolumeLevelScalar(out var s); return (int)Math.Round(s * 100); });

        public static int SetVolume(int pct, bool capture = false)
        {
            pct = Math.Clamp(pct, 0, 100);
            return WithVolume(capture, v =>
            {
                var g = Guid.Empty;
                // 출력 볼륨을 올릴 때만 음소거 해제. 입력 장치는 음소거 상태를 보존한다.
                bool unmute = false;
                if (!capture && pct > 0 && v.GetMute(out var muted) >= 0 && muted
                    && v.GetMasterVolumeLevelScalar(out var previous) >= 0)
                    unmute = pct > Math.Round(previous * 100) || pct == 100;
                Check(v.SetMasterVolumeLevelScalar(pct / 100f, ref g));
                if (unmute) Check(v.SetMute(false, ref g));
                return pct;
            });
        }

        public static bool GetMute(bool capture) => WithVolume(capture, v => { v.GetMute(out var m); return m; });

        /// 볼륨과 음소거를 한 번에 (상태 계산이 0.4초마다 불러서 장치를 두 번 열지 않게)
        public static (int vol, bool muted) GetVolMute(bool capture) => WithVolume(capture, v => { v.GetMasterVolumeLevelScalar(out var s); v.GetMute(out var m); return ((int)Math.Round(s * 100), m); });

        public static bool SetMute(bool capture, bool mute) =>
            WithVolume(capture, v => { var g = Guid.Empty; Check(v.SetMute(mute, ref g)); return mute; });

        static void Check(int hr) { if (hr < 0) Marshal.ThrowExceptionForHR(hr); }

        // ---------------- 마이크 자체 음소거 감지 ----------------
        // QuadCast처럼 마이크에 달린 버튼으로 끄면 윈도우는 모름. 대신 신호가 '꺼짐 바닥값'(아주 작고 거의 일정)으로 떨어짐.
        // 켜져 있으면 조용해도 마이크 잡음이 늘 들어와 값이 크고 출렁임 (측정: 켜짐 0.0016~0.0065, 꺼짐 0.00015~0.00021 고정).
        // 신호 크기만 보고 소리는 저장하지 않음. 마이크를 쓰는 프로그램이 없어 값이 0이면 '모름'으로 봄.
        // QuadCast가 기본 녹음 장치면 마이크가 USB로 보내는 신호(MicHid, 치는 순간 옴)를 우선 쓰고, 그 신호를 아직 못 받았으면 신호 크기로 판단.
        // 다른 마이크는 이 판단을 하지 않음: 잡음 제거가 있거나 조용한 마이크는 말을 안 하면 신호가 바닥으로 떨어져 '꺼짐'으로 잘못 보임
        static bool IsQuadCast => _capName.IndexOf("QuadCast", StringComparison.OrdinalIgnoreCase) >= 0;
        // 다른 마이크·헤드셋은 기기가 보내는 표준 음소거 신호(HeadsetMute)가 있을 때만
        public static bool MicHwMuted => IsQuadCast ? (MicHid.Known ? MicHid.Muted : _meterMuted) : HeadsetMute.Active && HeadsetMute.Muted;
        public static bool MicHwIsQuadCast => IsQuadCast;
        static volatile bool _meterMuted;
        static volatile string _capName = "";

        public static void StartMicWatch()
        {
            new System.Threading.Thread(MicWatchLoop) { IsBackground = true, Name = "micwatch" }.Start();
            MicHid.Start();
            HeadsetMute.Start();
        }

        static void MicWatchLoop()
        {
            IMMDeviceEnumerator en = null; IMMDevice dev = null; IAudioMeterInformation meter = null; string id = null;
            var win = new Queue<float>();
            var checkAt = DateTime.MinValue;
            void Drop()
            {
                if (meter != null) { try { Marshal.ReleaseComObject(meter); } catch { } meter = null; }
                if (dev != null) { try { Marshal.ReleaseComObject(dev); } catch { } dev = null; }
                id = null; win.Clear();
            }
            while (true)
            {
                try
                {
                    // 3초마다 기본 녹음 장치가 바뀌었는지 확인
                    if (DateTime.Now >= checkAt)
                    {
                        checkAt = DateTime.Now.AddSeconds(3);
                        en ??= Enum();
                        if (en.GetDefaultAudioEndpoint(Capture, 1, out var nd) == 0 && nd != null)
                        {
                            var nid = Id(nd);
                            if (nid != id)
                            {
                                Drop();
                                dev = nd; id = nid;
                                _capName = Name(nd) ?? "";
                                HeadsetMute.Container = ContainerOf(nd);
                                Log.Write($"기본 녹음 장치: {_capName} (기기 묶음 {HeadsetMute.Container})");
                                var iid = typeof(IAudioMeterInformation).GUID;
                                Check(dev.Activate(ref iid, 23, IntPtr.Zero, out var o));
                                meter = (IAudioMeterInformation)o;
                            }
                            else Marshal.ReleaseComObject(nd);
                        }
                        else { Drop(); HeadsetMute.Container = ""; }
                    }
                    float p = 0;
                    if (meter != null && meter.GetPeakValue(out p) != 0) p = 0;
                    win.Enqueue(p);
                    while (win.Count > 4) win.Dequeue();   // 50ms × 4 = 0.2초
                    bool muted = _meterMuted;
                    if (p >= 0.02f) HeadsetMute.HeardVoice();   // 헤드셋이 꺼졌다고 했는데 말소리가 옴 → 틀림
                    if (p >= 0.0006f) muted = false;   // 소리가 들어오면 바로 켜짐
                    else if (win.Count >= 4)
                    {
                        // 꺼짐 바닥값은 0.000153 / 0.000183 / 0.000214 세 값만 나옴 → 0.2초 동안 그 범위에만 있으면 꺼짐
                        float mx = win.Max(), mn = win.Min();
                        if (mx == 0) muted = false;   // 값이 없음 (마이크를 쓰는 프로그램이 없음) → 모름
                        else if (mn > 0 && mx < 0.0003f && mx - mn < 0.0001f) muted = true;
                    }
                    if (muted != _meterMuted) { _meterMuted = muted; State.Poke(); }
                }
                catch { Drop(); en = null; _meterMuted = false; }
                System.Threading.Thread.Sleep(50);
            }
        }

        [ComImport, Guid("C02216F6-8C67-4B5B-9D00-D008E73E0064"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IAudioMeterInformation
        {
            [PreserveSig] int GetPeakValue(out float peak);
        }

        static string Id(IMMDevice d) { d.GetId(out var id); return id; }

        static string Name(IMMDevice d)
        {
            if (d.OpenPropertyStore(0, out var ps) != 0) return "";
            try
            {
                var key = new PROPERTYKEY { fmtid = new Guid("a45c254e-df1c-4efd-8020-67d146a850e0"), pid = 14 };
                if (ps.GetValue(ref key, out var pv) != 0) return "";
                try { return pv.vt == 31 ? Marshal.PtrToStringUni(pv.p) : ""; }
                finally { PropVariantClear(ref pv); }
            }
            finally { Marshal.ReleaseComObject(ps); }
        }

        /// 장치 묶음 id (같은 기기의 녹음 장치와 HID 장치가 같은 값을 가짐)
        static string ContainerOf(IMMDevice d)
        {
            if (d.OpenPropertyStore(0, out var ps) != 0) return "";
            try
            {
                var key = new PROPERTYKEY { fmtid = new Guid("8c7ed206-3f8a-4827-b3ab-ae9e1faefc6c"), pid = 2 };
                if (ps.GetValue(ref key, out var pv) != 0) return "";
                try { return pv.vt == 72 && pv.p != IntPtr.Zero ? Marshal.PtrToStructure<Guid>(pv.p).ToString() : ""; }
                finally { PropVariantClear(ref pv); }
            }
            catch { return ""; }
            finally { Marshal.ReleaseComObject(ps); }
        }

        [DllImport("ole32.dll")] static extern int PropVariantClear(ref PROPVARIANT pv);

        // ---------------- COM 정의 ----------------
        [ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")] class MMDeviceEnumeratorCom { }
        [ComImport, Guid("870af99c-171d-4f9e-af0d-e63df40c2bc9")] class PolicyConfigClientCom { }

        [StructLayout(LayoutKind.Sequential)] struct PROPERTYKEY { public Guid fmtid; public int pid; }

        [StructLayout(LayoutKind.Explicit, Size = 24)]
        struct PROPVARIANT { [FieldOffset(0)] public ushort vt; [FieldOffset(8)] public IntPtr p; }

        [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IMMDeviceEnumerator
        {
            [PreserveSig] int EnumAudioEndpoints(int dataFlow, int stateMask, out IMMDeviceCollection devices);
            [PreserveSig] int GetDefaultAudioEndpoint(int dataFlow, int role, out IMMDevice endpoint);
            [PreserveSig] int GetDevice([MarshalAs(UnmanagedType.LPWStr)] string id, out IMMDevice device);
            [PreserveSig] int RegisterEndpointNotificationCallback(IntPtr client);
            [PreserveSig] int UnregisterEndpointNotificationCallback(IntPtr client);
        }

        [ComImport, Guid("0BD7A1BE-7A1A-44DB-8397-CC5392387B5E"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IMMDeviceCollection
        {
            [PreserveSig] int GetCount(out uint count);
            [PreserveSig] int Item(uint index, out IMMDevice device);
        }

        [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IMMDevice
        {
            [PreserveSig] int Activate(ref Guid iid, int clsCtx, IntPtr activationParams, [MarshalAs(UnmanagedType.IUnknown)] out object iface);
            [PreserveSig] int OpenPropertyStore(int access, out IPropertyStore store);
            [PreserveSig] int GetId([MarshalAs(UnmanagedType.LPWStr)] out string id);
            [PreserveSig] int GetState(out int state);
        }

        [ComImport, Guid("886d8eeb-8cf2-4446-8d02-cdba1dbdcf99"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IPropertyStore
        {
            [PreserveSig] int GetCount(out int count);
            [PreserveSig] int GetAt(int i, out PROPERTYKEY key);
            [PreserveSig] int GetValue(ref PROPERTYKEY key, out PROPVARIANT value);
            [PreserveSig] int SetValue(ref PROPERTYKEY key, ref PROPVARIANT value);
            [PreserveSig] int Commit();
        }

        [ComImport, Guid("5CDF2C82-841E-4546-9722-0CF74078229A"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IAudioEndpointVolume
        {
            [PreserveSig] int RegisterControlChangeNotify(IntPtr notify);
            [PreserveSig] int UnregisterControlChangeNotify(IntPtr notify);
            [PreserveSig] int GetChannelCount(out uint count);
            [PreserveSig] int SetMasterVolumeLevel(float db, ref Guid ctx);
            [PreserveSig] int SetMasterVolumeLevelScalar(float level, ref Guid ctx);
            [PreserveSig] int GetMasterVolumeLevel(out float db);
            [PreserveSig] int GetMasterVolumeLevelScalar(out float level);
            [PreserveSig] int SetChannelVolumeLevel(uint ch, float db, ref Guid ctx);
            [PreserveSig] int SetChannelVolumeLevelScalar(uint ch, float level, ref Guid ctx);
            [PreserveSig] int GetChannelVolumeLevel(uint ch, out float db);
            [PreserveSig] int GetChannelVolumeLevelScalar(uint ch, out float level);
            [PreserveSig] int SetMute([MarshalAs(UnmanagedType.Bool)] bool mute, ref Guid ctx);
            [PreserveSig] int GetMute([MarshalAs(UnmanagedType.Bool)] out bool mute);
            [PreserveSig] int GetVolumeStepInfo(out uint step, out uint count);
            [PreserveSig] int VolumeStepUp(ref Guid ctx);
            [PreserveSig] int VolumeStepDown(ref Guid ctx);
            [PreserveSig] int QueryHardwareSupport(out uint mask);
            [PreserveSig] int GetVolumeRange(out float min, out float max, out float inc);
        }

        [ComImport, Guid("f8679f50-850a-41cf-9c72-430f290290c8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IPolicyConfig
        {
            [PreserveSig] int GetMixFormat();
            [PreserveSig] int GetDeviceFormat();
            [PreserveSig] int ResetDeviceFormat();
            [PreserveSig] int SetDeviceFormat();
            [PreserveSig] int GetProcessingPeriod();
            [PreserveSig] int SetProcessingPeriod();
            [PreserveSig] int GetShareMode();
            [PreserveSig] int SetShareMode();
            [PreserveSig] int GetPropertyValue();
            [PreserveSig] int SetPropertyValue();
            [PreserveSig] int SetDefaultEndpoint([MarshalAs(UnmanagedType.LPWStr)] string deviceId, int role);
            [PreserveSig] int SetEndpointVisibility();
        }
    }
}
