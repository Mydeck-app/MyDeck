using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json.Nodes;
using System.Threading;

namespace MyDeck
{
    /// 버튼 동작 실행
    static class Actions
    {
        /// 가상 버튼판 보이기/숨기기 (App이 연결)
        public static Action<string> ToggleDeck;

        public static string Run(JsonNode a, int depth = 0, string device = null)
        {
            var t = a.Str("type", "none");
            switch (t)
            {
                case "command": return RunCommand(a);
                case "program": return RunProgram(a);
                case "close": return CloseApp(a.Str("process") != "" ? a.Str("process") : a.Str("path"), a.Bool("force"));
                case "hotkey":
                    var hk = a.Str("keys").Trim().ToLowerInvariant();
                    if (hk is "playpause" or "nexttrack" or "prevtrack" or "mediastop")
                    {
                        if (hk == "playpause") Mv.MediaKeyHint();
                        if (MediaCtl.Try(hk)) return "단축키 " + hk;
                    }
                    return Input.SendHotkey(a.Str("keys"));
                case "text": return TextAction(a);
                case "trackpad": return "트랙패드는 폰 · 태블릿에서";
                case "url": return OpenUrl(a);
                case "media": return Media(a.Str("what", "playpause"));
                case "audioOut": return Audio.SetOutput(a.Str("device"));
                case "audioIn": return Audio.SetInput(a.Str("device"));
                case "siteVol": return Site.Command(a.Str("site", "all"), a.Str("mode", "up"), a.Int("amount", 5));
                case "sound": return Sound.Play(a);
                case "soundStop": return Sound.StopAll();
                case "profile":
                    var dev = a.Str("device") != "" ? a.Str("device") : device;
                    var cfg = Store.I.Get();
                    var prof = Model.Profile(cfg, a.Str("profile"));
                    if (prof == null) throw new Exception("프로필 없음");
                    Profiles.Set(prof.Str("device"), prof.Str("id"));
                    return "프로필: " + prof.Str("name");
                case "deck":
                    ToggleDeck?.Invoke(a.Str("device"));
                    return "";
                case "nav":
                case "pageIndicator":
                    return "";
                case "mic": return Mic(a.Str("mode", "toggle"));
                case "volume": return Volume(a.Str("mode", "up"), a.Int("amount", 10));
                case "system": return SystemAction(a.Str("what"));
                case "display": return DisplayAction(a);
                case "rgb": return Rgb.Action(a);
                case "mv": return Mv.Send(a);
                case "slider":   // 슬라이더 버튼을 짧게 누르면 음소거 전환 (모니터는 어둡게 ↔ 원래대로)
                    var tg = a.Str("target");
                    if (tg == "brightness" || tg == "contrast")
                    {
                        var code = Display.Code(tg);
                        return $"{Display.Label(code)} {Display.Toggle(a.Str("monitor", "all"), code)}%";
                    }
                    if (tg == "site") return Site.Command(a.Str("site", "all"), "mute", 0);
                    if (tg == "mvTile") return Mv.Send(new JsonObject { ["cmd"] = "mute", ["slot"] = a.Int("slot", 0) });
                    var mic = tg == "mic";
                    if (mic) return Mic("toggle");
                    var m = Audio.SetMute(mic, !Audio.GetMute(mic));
                    return mic ? (m ? "마이크 꺼짐" : "마이크 켜짐") : (m ? $"{Audio.OutputKind()} 음소거" : $"{Audio.OutputKind()} 음소거 해제");
                case "delay":
                    var ms = Math.Clamp(a.Int("ms", 500), 0, 60000);
                    Thread.Sleep(ms);
                    return $"{ms}ms 대기";
                case "macro":
                    if (depth > 0) throw new Exception("멀티 액션 안에 멀티 액션 불가");
                    var steps = a.Objs("steps").ToList();
                    string last = "";
                    int gap = Math.Clamp(a.Int("gap", 0), 0, 2000);   // 동작 사이 간격 (ms)
                    for (int i = 0; i < steps.Count; i++)
                    {
                        if (i > 0 && gap > 0) Thread.Sleep(gap);
                        try { var r = Run(steps[i], depth + 1, device); if (!string.IsNullOrEmpty(r)) last = r; }
                        catch (Exception e) { throw new Exception($"{i + 1}번째 단계 실패: {e.Message}"); }
                    }
                    return $"매크로 {steps.Count}단계 완료" + (last != "" ? " · " + last : "");
                case "monitor": return MonitorActions.Monitor(a);
                case "screen": return MonitorActions.Screen(a);
                case "power": return Power.Run(a);
                case "appVol": return Audio.AppVolume(a);
                case "appOut": return Audio.AppOutput(a);
                case "radio": return Radios.Run(a);
                case "tool": return ScreenTools.Run(a);
                case "timer":
                case "timerReset":
                    throw new Exception("타이머는 버튼에서만");
                case "stat":
                    // CPU 온도가 꺼져 있으면 눌러서 켜기 (설정 메뉴 대신, PC에 윈도우 확인 창)
                    if (a.Str("show", "all") is "cputemp" or "all" or "cpuAll" && CpuTempHelper.Read() <= 0 && !CpuTempHelper.TaskExists())
                        return CpuTempHelper.StartSetup() ? "CPU 온도 켜는 중" : "CPU 온도 취소됨";
                    return "";
                case "clock":
                case "calendar":
                case "page":
                case "folder":
                case "none":
                    return "";
            }
            throw new Exception("모르는 동작 종류: " + t);
        }

        static string Mic(string mode)
        {
            // 마이크 자체 버튼으로 꺼져 있으면 윈도우 음소거로는 켤 수 없음 → 두 음소거가 어긋나지 않게 알려만 줌
            if (Audio.MicHwMuted)
            {
                if (mode == "off") return "마이크 꺼짐";
                if (Audio.GetMute(true)) Audio.SetMute(true, false);
                throw new Exception(Audio.MicHwIsQuadCast ? "마이크 하드웨어 음소거 상태 · 마이크 윗부분을 눌러 해제" : "마이크 하드웨어 음소거 상태 · 헤드셋 음소거 버튼으로 해제");
            }
            bool mute = mode switch { "on" => false, "off" => true, _ => !Audio.GetMute(true) };
            Audio.SetMute(true, mute);
            return mute ? "마이크 꺼짐" : "마이크 켜짐";
        }

        static string Volume(string mode, int amount)
        {
            amount = Math.Clamp(amount <= 0 ? 10 : amount, 1, 100);
            var kind = Audio.OutputKind();
            switch (mode)
            {
                case "up": return $"{kind} 볼륨 {Audio.SetVolume(Audio.GetVolume() + amount)}%";
                case "down": return $"{kind} 볼륨 {Audio.SetVolume(Audio.GetVolume() - amount)}%";
                case "set": return $"{kind} 볼륨 {Audio.SetVolume(amount)}%";
                case "muteOn": Audio.SetMute(false, true); return $"{kind} 음소거";
                case "muteOff": Audio.SetMute(false, false); return $"{kind} 음소거 해제";
                default: return Audio.SetMute(false, !Audio.GetMute(false)) ? $"{kind} 음소거" : $"{kind} 음소거 해제";
            }
        }

        static string DisplayAction(JsonNode a)
        {
            var code = Display.Code(a.Str("what", "brightness"));
            var mon = a.Str("monitor", "all");
            int amount = Math.Clamp(a.Int("amount", 5), a.Str("mode") == "set" ? 0 : 1, 100);
            int cur = Display.Get(mon, code);
            if (cur < 0) { Display.ReadAll(); cur = Display.Get(mon, code); }
            if (cur < 0) cur = 50;
            int v = a.Str("mode", "up") switch { "down" => cur - amount, "set" => amount, _ => cur + amount };
            return $"{Display.Label(code)} {Display.Set(mon, code, v)}%";
        }

        [DllImport("user32.dll")] static extern bool LockWorkStation();
        [DllImport("user32.dll")] static extern bool PostMessageW(IntPtr h, uint msg, IntPtr w, IntPtr l);

        static string SystemAction(string what)
        {
            switch (what)
            {
                case "lock": LockWorkStation(); return "잠금";
                case "monitorOff":
                    // 누르는 손이 마우스를 움직여 바로 켜지지 않게 잠깐 기다린 뒤, 모든 창에 '모니터 끄기' 신호 (기다리지 않고 보냄)
                    ThreadPool.QueueUserWorkItem(_ => { Thread.Sleep(500); PostMessageW((IntPtr)0xFFFF, 0x0112, (IntPtr)0xF170, (IntPtr)2); });
                    return "모니터 끄기";
            }
            throw new Exception("모르는 시스템 동작: " + what);
        }

        static string Decode(byte[] b)
        {
            if (b == null || b.Length == 0) return "";
            try { return new UTF8Encoding(false, true).GetString(b); }
            catch { return Encoding.GetEncoding(949).GetString(b); }
        }

        static string RunCommand(JsonNode a)
        {
            var cmd = a.Str("command").Trim();
            if (cmd == "") throw new Exception("명령 없음");
            var psi = new ProcessStartInfo("cmd.exe", $"/d /s /c \"{cmd}\"")
            {
                UseShellExecute = false,
                CreateNoWindow = !a.Bool("showWindow"),
                WorkingDirectory = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
            };
            psi.Environment["MYDECK"] = Paths.AppDir.TrimEnd('\\');   // 명령에서 %MYDECK%\pc.cmd 처럼 씀
            if (!a.Bool("wait", true))
            {
                Process.Start(psi);
                return "실행함";
            }
            psi.RedirectStandardOutput = true;
            psi.RedirectStandardError = true;
            using var p = Process.Start(psi);
            var outMs = new MemoryStream(); var errMs = new MemoryStream();
            var t1 = p.StandardOutput.BaseStream.CopyToAsync(outMs);
            var t2 = p.StandardError.BaseStream.CopyToAsync(errMs);
            if (!p.WaitForExit(60000)) { try { p.Kill(true); } catch { } throw new Exception("60초 초과로 중지됨"); }
            System.Threading.Tasks.Task.WaitAll(new[] { t1, t2 }, 2000);
            var text = (Decode(outMs.ToArray()) + "\n" + Decode(errMs.ToArray())).Trim();
            var last = text.Split('\n').Select(l => l.Trim()).Where(l => l != "").LastOrDefault() ?? "";
            if (p.ExitCode != 0) throw new Exception($"종료 코드 {p.ExitCode}" + (last != "" ? ": " + last : ""));
            return last == "" ? "완료" : last;
        }

        static string RunProgram(JsonNode a)
        {
            var path = Environment.ExpandEnvironmentVariables(a.Str("path").Trim().Trim('"'));
            if (path == "") throw new Exception("경로 없음");
            var args = a.Str("args").Trim();
            var cwd = a.Str("cwd").Trim();
            if (cwd == "") { var d = Path.GetDirectoryName(path); if (Directory.Exists(d)) cwd = d; }
            var psi = new ProcessStartInfo(path) { UseShellExecute = true, Arguments = args };
            if (cwd != "") psi.WorkingDirectory = cwd;
            Process.Start(psi);
            return "실행: " + Path.GetFileName(path.TrimEnd('\\', '/'));
        }

        static readonly System.Net.Http.HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(10) };

        static string OpenUrl(JsonNode a)
        {
            var url = a.Str("url").Trim();
            if (url == "") throw new Exception("주소 없음");
            if (!url.Contains("://")) url = "https://" + url;
            if (a.Bool("background"))   // 브라우저를 열지 않고 GET 요청만 (웹훅)
            {
                var r = Http.GetAsync(url).GetAwaiter().GetResult();
                return $"요청 보냄 ({(int)r.StatusCode})";
            }
            Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
            return "열기: " + url;
        }

        static string ProcName(string s)
        {
            s = Environment.ExpandEnvironmentVariables((s ?? "").Trim().Trim('"'));
            if (s.Contains('\\') || s.Contains('/')) s = Path.GetFileName(s);
            if (s.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) s = s[..^4];
            return s;
        }

        public static string CloseApp(string procOrPath, bool force)
        {
            var name = ProcName(procOrPath);
            if (name == "") throw new Exception("닫을 프로그램 미지정");
            var ps = Process.GetProcessesByName(name);
            if (ps.Length == 0) return $"{name}: 실행 중 아님";
            foreach (var p in ps)
            {
                try { if (force || !p.CloseMainWindow()) p.Kill(); } catch { }
                p.Dispose();
            }
            return (force ? "강제 종료: " : "닫기: ") + name;
        }

        static string TextAction(JsonNode a)
        {
            var text = a.Str("text");
            if (a.Str("mode") == "paste")
            {
                // 클립보드에 넣고 Ctrl+V (클립보드는 STA 스레드에서)
                var th = new Thread(() => { try { System.Windows.Forms.Clipboard.SetText(text.Length > 0 ? text : " "); } catch { } });
                th.SetApartmentState(ApartmentState.STA); th.Start(); th.Join(1000);
                Input.SendHotkey("ctrl+v");
            }
            else Input.TypeText(text);
            if (a.Bool("enter")) Input.SendHotkey("enter");
            return $"텍스트 입력 ({text.Length}자)";
        }

        static string Media(string what)
        {
            var (key, label) = what switch
            {
                "prev" => ("prevtrack", "이전 곡"), "next" => ("nexttrack", "다음 곡"), "stop" => ("mediastop", "정지"),
                "mute" => ("volumemute", "음소거"), "volup" => ("volumeup", "볼륨 +"), "voldown" => ("volumedown", "볼륨 -"),
                _ => ("playpause", "재생/일시정지"),
            };
            if (key == "playpause") Mv.MediaKeyHint();
            if (!MediaCtl.Try(key)) Input.SendHotkey(key);
            return label;
        }
    }

    /// 키보드 입력 보내기 (SendInput)
    static class Input
    {
        [StructLayout(LayoutKind.Sequential)]
        struct KEYBDINPUT { public ushort wVk, wScan; public uint dwFlags, time; public IntPtr dwExtraInfo; }
        [StructLayout(LayoutKind.Sequential)]
        struct MOUSEINPUT { public int dx, dy; public uint mouseData, dwFlags, time; public IntPtr dwExtraInfo; }
        [StructLayout(LayoutKind.Explicit)]
        struct UNION { [FieldOffset(0)] public MOUSEINPUT mi; [FieldOffset(0)] public KEYBDINPUT ki; }
        [StructLayout(LayoutKind.Sequential)]
        struct INPUT { public uint type; public UNION u; }

        [DllImport("user32.dll", SetLastError = true)] static extern uint SendInput(uint n, INPUT[] inputs, int size);
        [DllImport("user32.dll")] static extern uint MapVirtualKeyW(uint code, uint type);
        [DllImport("user32.dll")] static extern short VkKeyScanW(char c);

        const uint KEYUP = 2, EXT = 1, UNICODE = 4;

        public static readonly Dictionary<string, int> VK = Build();

        static Dictionary<string, int> Build()
        {
            var d = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase)
            {
                ["ctrl"] = 0x11, ["control"] = 0x11, ["shift"] = 0x10, ["alt"] = 0x12, ["win"] = 0x5B,
                ["rctrl"] = 0xA3, ["rshift"] = 0xA1, ["ralt"] = 0xA5,
                ["enter"] = 0x0D, ["esc"] = 0x1B, ["escape"] = 0x1B, ["tab"] = 0x09, ["space"] = 0x20,
                ["backspace"] = 0x08, ["delete"] = 0x2E, ["del"] = 0x2E, ["insert"] = 0x2D, ["ins"] = 0x2D,
                ["home"] = 0x24, ["end"] = 0x23, ["pageup"] = 0x21, ["pagedown"] = 0x22,
                ["left"] = 0x25, ["up"] = 0x26, ["right"] = 0x27, ["down"] = 0x28,
                ["printscreen"] = 0x2C, ["pause"] = 0x13, ["capslock"] = 0x14, ["numlock"] = 0x90, ["scrolllock"] = 0x91,
                ["menu"] = 0x5D, ["volumeup"] = 0xAF, ["volumedown"] = 0xAE, ["volumemute"] = 0xAD,
                ["playpause"] = 0xB3, ["nexttrack"] = 0xB0, ["prevtrack"] = 0xB1, ["mediastop"] = 0xB2,
                ["plus"] = 0xBB, ["equal"] = 0xBB, ["minus"] = 0xBD, ["comma"] = 0xBC, ["period"] = 0xBE,
                ["semicolon"] = 0xBA, ["slash"] = 0xBF, ["backslash"] = 0xDC, ["quote"] = 0xDE, ["backquote"] = 0xC0,
                ["bracketleft"] = 0xDB, ["bracketright"] = 0xDD, ["hangul"] = 0x15, ["hanja"] = 0x19,
                ["numadd"] = 0x6B, ["numsub"] = 0x6D, ["nummul"] = 0x6A, ["numdiv"] = 0x6F, ["numdot"] = 0x6E,
                ["xbutton1"] = 0x05, ["xbutton2"] = 0x06,   // 마우스 옆 버튼 (뒤로 · 앞으로)
            };
            for (int i = 0; i < 26; i++) d[((char)('a' + i)).ToString()] = 0x41 + i;
            for (int i = 0; i < 10; i++) { d[i.ToString()] = 0x30 + i; d["num" + i] = 0x60 + i; }
            for (int i = 1; i <= 24; i++) d["f" + i] = 0x6F + i;
            return d;
        }

        static readonly HashSet<int> Extended = new HashSet<int> { 0x2D, 0x2E, 0x24, 0x23, 0x21, 0x22, 0x25, 0x26, 0x27, 0x28, 0x5B, 0x5C, 0x5D,
            0xA3, 0xA5, 0x6F, 0x90, 0x2C, 0xAF, 0xAE, 0xAD, 0xB3, 0xB0, 0xB1, 0xB2 };

        public static int VkOf(string name)
        {
            var n = name.Trim();
            if (VK.TryGetValue(n, out var v)) return v;
            if (n.Length == 1) { var r = VkKeyScanW(n[0]); if (r != -1) return r & 0xFF; }
            throw new Exception("모르는 키 이름: " + name);
        }

        /// "ctrl+shift+m" -> [vk...]
        public static List<int> ParseCombo(string s)
        {
            s = (s ?? "").Trim();
            var parts = s.Split('+').Select(p => p.Trim()).Where(p => p != "").ToList();
            if (s.EndsWith("++")) parts.Add("plus");
            if (parts.Count == 0) throw new Exception("단축키 없음");
            return parts.Select(VkOf).ToList();
        }

        static INPUT Key(int vk, bool up)
        {
            if (vk is 0x05 or 0x06)   // 마우스 옆 버튼: 키 대신 마우스 신호
                return new INPUT { type = 0, u = new UNION { mi = new MOUSEINPUT { mouseData = vk == 0x05 ? 1u : 2u, dwFlags = up ? 0x100u : 0x80u } } };
            var f = up ? KEYUP : 0;
            if (Extended.Contains(vk)) f |= EXT;
            return new INPUT { type = 1, u = new UNION { ki = new KEYBDINPUT { wVk = (ushort)vk, wScan = (ushort)MapVirtualKeyW((uint)vk, 0), dwFlags = f } } };
        }

        static void Send(params INPUT[] i) { if (!InputHelper.TrySend(i)) SendInput((uint)i.Length, i, Marshal.SizeOf<INPUT>()); }   // 입력 도우미가 있으면 그쪽으로

        public static string SendHotkey(string keys)
        {
            var combos = (keys ?? "").Split(',').Select(c => c.Trim()).Where(c => c != "").ToList();
            if (combos.Count == 0) throw new Exception("단축키 없음");
            var parsed = combos.Select(ParseCombo).ToList();
            foreach (var vks in parsed)
            {
                foreach (var vk in vks) { Send(Key(vk, false)); Thread.Sleep(15); }
                for (int i = vks.Count - 1; i >= 0; i--) { Send(Key(vks[i], true)); Thread.Sleep(15); }
                Thread.Sleep(50);
            }
            return "단축키 " + string.Join(", ", combos);
        }

        public static string TypeText(string text)
        {
            foreach (var ch in text ?? "")
            {
                if (ch == '\r') continue;
                if (ch == '\n') { Send(Key(0x0D, false), Key(0x0D, true)); continue; }
                if (ch == '\b') { Send(Key(0x08, false), Key(0x08, true)); continue; }   // 폰 키보드 지우기
                var down = new INPUT { type = 1, u = new UNION { ki = new KEYBDINPUT { wScan = ch, dwFlags = UNICODE } } };
                var up = new INPUT { type = 1, u = new UNION { ki = new KEYBDINPUT { wScan = ch, dwFlags = UNICODE | KEYUP } } };
                Send(down, up);
                Thread.Sleep(4);
            }
            return $"텍스트 입력 ({text?.Length ?? 0}자)";
        }
    }
}
