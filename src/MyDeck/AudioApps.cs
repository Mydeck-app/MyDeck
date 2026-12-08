using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text.Json.Nodes;

namespace MyDeck
{
    /// 프로그램별 소리: 볼륨·음소거 (윈도우 볼륨 믹서와 같음), 프로그램마다 출력 장치 정하기
    static partial class Audio
    {
        static string ProcKey(string s)
        {
            s = Environment.ExpandEnvironmentVariables((s ?? "").Trim().Trim('"'));
            if (s.Contains('\\') || s.Contains('/')) s = System.IO.Path.GetFileName(s);
            if (s.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) s = s[..^4];
            return s;
        }

        /// 그 프로그램의 소리 세션마다 f (모든 출력 장치에서)
        static int EachSession(string proc, Action<ISimpleAudioVolume> f)
        {
            var name = ProcKey(proc);
            if (name == "") throw new Exception("프로그램 이름 없음");
            var pids = new HashSet<uint>(Process.GetProcessesByName(name).Select(p => { var id = (uint)p.Id; p.Dispose(); return id; }));
            if (pids.Count == 0) throw new Exception($"{name}: 실행 중 아님");
            int n = 0;
            lock (L)
            {
                var en = Enum();
                try
                {
                    Check(en.EnumAudioEndpoints(Render, DEVICE_STATE_ACTIVE, out var col));
                    col.GetCount(out var cnt);
                    for (uint i = 0; i < cnt; i++)
                    {
                        col.Item(i, out var d);
                        object mo = null;
                        try
                        {
                            var iid = typeof(IAudioSessionManager2).GUID;
                            if (d.Activate(ref iid, 23, IntPtr.Zero, out mo) != 0) continue;
                            var mgr = (IAudioSessionManager2)mo;
                            if (mgr.GetSessionEnumerator(out var se) != 0) continue;
                            se.GetCount(out var sc);
                            for (int j = 0; j < sc; j++)
                            {
                                if (se.GetSession(j, out var ctl) != 0) continue;
                                try
                                {
                                    var c2 = (IAudioSessionControl2)ctl;
                                    c2.GetProcessId(out var pid);
                                    if (pids.Contains(pid)) { f((ISimpleAudioVolume)ctl); n++; }
                                }
                                finally { Marshal.ReleaseComObject(ctl); }
                            }
                            Marshal.ReleaseComObject(se);
                        }
                        finally { if (mo != null) Marshal.ReleaseComObject(mo); Marshal.ReleaseComObject(d); }
                    }
                    Marshal.ReleaseComObject(col);
                }
                finally { Marshal.ReleaseComObject(en); }
            }
            if (n == 0) throw new Exception($"{name}: 소리 내는 중 아님");
            return n;
        }

        public static string AppVolume(JsonNode a)
        {
            var proc = a.Str("process");
            var mode = a.Str("mode", "mute");
            int amt = Math.Clamp(a.Int("amount", 10), 0, 100);
            int vol = -1; bool? muted = null;
            EachSession(proc, v =>
            {
                var g = Guid.Empty;
                v.GetMasterVolume(out var cur); v.GetMute(out var m);
                switch (mode)
                {
                    case "up": vol = Math.Clamp((int)Math.Round(cur * 100) + amt, 0, 100); v.SetMasterVolume(vol / 100f, ref g); break;
                    case "down": vol = Math.Clamp((int)Math.Round(cur * 100) - amt, 0, 100); v.SetMasterVolume(vol / 100f, ref g); break;
                    case "set": vol = amt; v.SetMasterVolume(vol / 100f, ref g); break;
                    case "muteOn": muted = true; v.SetMute(true, ref g); break;
                    case "muteOff": muted = false; v.SetMute(false, ref g); break;
                    default: muted ??= !m; v.SetMute(muted.Value, ref g); break;
                }
            });
            var n = ProcKey(proc);
            return muted != null ? $"{n} {(muted.Value ? "음소거" : "음소거 해제")}" : $"{n} 볼륨 {vol}%";
        }

        /// 프로그램 하나의 출력 장치만 바꿈 (윈도우 설정 > 앱 볼륨 및 장치 기본 설정과 같음). device = "" 이면 기본 장치로 되돌림
        public static string AppOutput(JsonNode a)
        {
            var name = ProcKey(a.Str("process"));
            if (name == "") throw new Exception("프로그램 이름 없음");
            var key = a.Str("device").Trim();
            Device dev = null;
            if (key != "")
            {
                var all = List(false);
                dev = all.FirstOrDefault(x => x.Id == key) ?? all.FirstOrDefault(x => x.Name.IndexOf(key, StringComparison.OrdinalIgnoreCase) >= 0);
                if (dev == null) throw new Exception($"'{key}' 장치 없음 (연결 확인)");
            }
            var ps = Process.GetProcessesByName(name);
            if (ps.Length == 0) throw new Exception($"{name}: 실행 중 아님");
            var factory = PolicyFactory();
            IntPtr hs = IntPtr.Zero;
            try
            {
                if (dev != null)
                {
                    var path = $@"\\?\SWD#MMDEVAPI#{dev.Id}#{{e6327cad-dcec-4949-ae8a-991e976a79d2}}";
                    Check(WindowsCreateString(path, path.Length, out hs));
                }
                int ok = 0;
                foreach (var p in ps)
                {
                    for (int role = 0; role < 2; role++)
                        if (SetPersisted(factory, (uint)p.Id, 0 /*eRender*/, role, hs) == 0) ok++;
                    p.Dispose();
                }
                if (ok == 0) throw new Exception("출력 장치 바꾸기 실패");
            }
            finally
            {
                if (hs != IntPtr.Zero) WindowsDeleteString(hs);
                Marshal.Release(factory);
            }
            return $"{name} → {(dev?.Name ?? "기본 장치")}";
        }

        static IntPtr PolicyFactory()
        {
            const string cls = "Windows.Media.Internal.AudioPolicyConfig";
            Check(WindowsCreateString(cls, cls.Length, out var hs));
            try
            {
                // 윈도우 버전마다 이름표가 다름 (21H2부터 새 것)
                foreach (var g in new[] { new Guid("ab3d4648-e242-459f-b02f-541c70306324"), new Guid("2a59116d-6c4f-45e0-a74f-707e3fef9258") })
                {
                    var iid = g;
                    if (RoGetActivationFactory(hs, ref iid, out var f) == 0 && f != IntPtr.Zero) return f;
                }
            }
            finally { WindowsDeleteString(hs); }
            throw new Exception("이 윈도우에서는 프로그램별 출력 장치를 바꿀 수 없음");
        }

        // IAudioPolicyConfigFactory::SetPersistedDefaultAudioEndpoint (IUnknown 3 + IInspectable 3 + 19번째 다음)
        static unsafe int SetPersisted(IntPtr f, uint pid, int flow, int role, IntPtr hs)
        {
            var vt = *(IntPtr**)f;
            var fn = (delegate* unmanaged[Stdcall]<IntPtr, uint, int, int, IntPtr, int>)vt[25];
            return fn(f, pid, flow, role, hs);
        }

        [DllImport("combase.dll", CharSet = CharSet.Unicode)] static extern int WindowsCreateString(string s, int len, out IntPtr hs);
        [DllImport("combase.dll")] static extern int WindowsDeleteString(IntPtr hs);
        [DllImport("combase.dll")] static extern int RoGetActivationFactory(IntPtr cls, ref Guid iid, out IntPtr factory);

        [ComImport, Guid("77AA99A0-1BD6-484F-8BC7-2C654C9A9B6F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IAudioSessionManager2
        {
            [PreserveSig] int GetAudioSessionControl(IntPtr guid, int flags, out IntPtr ctl);
            [PreserveSig] int GetSimpleAudioVolume(IntPtr guid, int flags, out IntPtr vol);
            [PreserveSig] int GetSessionEnumerator(out IAudioSessionEnumerator e);
        }

        [ComImport, Guid("E2F5BB11-0570-40CA-ACDD-3AA01277DEE8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IAudioSessionEnumerator
        {
            [PreserveSig] int GetCount(out int n);
            [PreserveSig] int GetSession(int i, [MarshalAs(UnmanagedType.IUnknown)] out object ctl);
        }

        [ComImport, Guid("bfb7ff88-7239-4fc9-8fa2-07c950be9c6d"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IAudioSessionControl2
        {
            [PreserveSig] int GetState(out int s);
            [PreserveSig] int GetDisplayName(out IntPtr n);
            [PreserveSig] int SetDisplayName(IntPtr n, ref Guid ctx);
            [PreserveSig] int GetIconPath(out IntPtr p);
            [PreserveSig] int SetIconPath(IntPtr p, ref Guid ctx);
            [PreserveSig] int GetGroupingParam(out Guid g);
            [PreserveSig] int SetGroupingParam(ref Guid g, ref Guid ctx);
            [PreserveSig] int RegisterAudioSessionNotification(IntPtr n);
            [PreserveSig] int UnregisterAudioSessionNotification(IntPtr n);
            [PreserveSig] int GetSessionIdentifier(out IntPtr s);
            [PreserveSig] int GetSessionInstanceIdentifier(out IntPtr s);
            [PreserveSig] int GetProcessId(out uint pid);
            [PreserveSig] int IsSystemSoundsSession();
            [PreserveSig] int SetDuckingPreference(bool optOut);
        }

        [ComImport, Guid("87CE5498-68D6-44E5-9215-6DA47EF883D8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface ISimpleAudioVolume
        {
            [PreserveSig] int SetMasterVolume(float level, ref Guid ctx);
            [PreserveSig] int GetMasterVolume(out float level);
            [PreserveSig] int SetMute([MarshalAs(UnmanagedType.Bool)] bool mute, ref Guid ctx);
            [PreserveSig] int GetMute([MarshalAs(UnmanagedType.Bool)] out bool mute);
        }
    }
}
