using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Windows;
using Microsoft.Win32;
using WF = System.Windows.Forms;

namespace MyDeck
{
    static class Program
    {
        [STAThread]
        static void Main(string[] args)
        {
            Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
            // CPU 온도 도우미 (관리자 권한으로 따로 실행됨, 창 없음)
            // 관리자 권한 도우미 등록 (UAC로 켜짐). 도우미 본체는 Program Files의 MyDeckHelper.exe (AdminHelper 참고)
            if (args.Contains("--cpu-temp-setup")) { Environment.Exit(CpuTempHelper.Setup()); return; }
            if (args.Contains("--input-helper-setup")) { Environment.Exit(InputHelper.Setup()); return; }
            // 예전 방식으로 등록된 작업이 이 파일을 관리자 권한으로 켠 경우: 아무것도 안 함 (다시 등록하면 새 방식으로 바뀜)
            if (args.Contains("--cpu-temp") || args.Contains("--input-helper")) { Environment.Exit(0); return; }
            using var mutex = new Mutex(true, "MyDeck.SingleInstance", out bool first);
            using var showEvt = new EventWaitHandle(false, EventResetMode.AutoReset, "MyDeck.Show");
            if (!first) { showEvt.Set(); return; }   // 이미 켜져 있으면 그 창을 보여주고 끝
            InputHelper.Start();
            var app = new App(args.Contains("--tray"), showEvt);
            app.Run();
        }
    }

    class App : Application
    {
        static App _me;
        readonly bool _startHidden;
        readonly EventWaitHandle _showEvt;
        readonly System.Collections.Generic.Dictionary<string, IDeck> _decks = new();
        IDeck _deck => _decks.Values.FirstOrDefault();
        EditorWindow _editor;
        WF.NotifyIcon _tray;
        static System.Threading.Timer _memLog;
        WF.ToolStripMenuItem _miShow, _miTop, _miAuto, _miUpd;
        bool _balloonUpdate;   // 지금 뜬 알림이 '새 버전' 알림이면 누를 때 설치

        const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";

        public App(bool startHidden, EventWaitHandle showEvt) { _me = this; _startHidden = startHidden; _showEvt = showEvt; }

        // 윈도우 11 절전 제한(EcoQoS): 앞에 있는 창이 없으면 프로세스를 느린 코어·낮은 타이머 정밀도로 돌림
        // → 버튼판은 늘 보이는 창이라 끔 (실행 속도 제한 + 타이머 정밀도 무시 둘 다)
        struct PowerThrottling { public uint Version, ControlMask, StateMask; }
        [System.Runtime.InteropServices.DllImport("kernel32.dll")] static extern bool SetProcessInformation(IntPtr h, int cls, ref PowerThrottling info, int size);
        [System.Runtime.InteropServices.DllImport("kernel32.dll")] static extern IntPtr GetCurrentProcess();
        static void NoThrottle()
        {
            try
            {
                var st = new PowerThrottling { Version = 1, ControlMask = 0x1 | 0x4, StateMask = 0 };
                if (!SetProcessInformation(GetCurrentProcess(), 4, ref st, System.Runtime.InteropServices.Marshal.SizeOf<PowerThrottling>()))
                    Log.Write("절전 제한 끄기 실패 " + System.Runtime.InteropServices.Marshal.GetLastWin32Error());
            }
            catch (Exception ex) { Log.Write("절전 제한 끄기 실패: " + ex.Message); }
        }

        protected override void OnStartup(StartupEventArgs e)
        {
            base.OnStartup(e);
            NoThrottle();
            ShutdownMode = ShutdownMode.OnExplicitShutdown;
            DispatcherUnhandledException += (s, a) => { Log.Write("UI 오류: " + a.Exception); a.Handled = true; };
            AppDomain.CurrentDomain.UnhandledException += (s, a) => Log.Write((a.IsTerminating ? "오류로 꺼짐: " : "오류: ") + a.ExceptionObject);
            // 버튼판(WinForms) 안에서 난 오류: 기본은 오류 창 → 기록만 하고 계속
            WF.Application.SetUnhandledExceptionMode(WF.UnhandledExceptionMode.CatchException);
            WF.Application.ThreadException += (s, a) => Log.Write("버튼판 오류: " + a.Exception);
            System.Threading.Tasks.TaskScheduler.UnobservedTaskException += (s, a) => { Log.Write("뒤 작업 오류: " + a.Exception?.GetBaseException()); a.SetObserved(); };
            SessionEnding += (s, a) => Log.Write("윈도우 " + (a.ReasonSessionEnding == ReasonSessionEnding.Shutdown ? "종료" : "로그오프") + "로 꺼짐");
            // 오류로 죽거나 멈추면 윈도우가 다시 켜 줌 (1분 넘게 켜져 있던 경우만. 직접 끄거나 업데이트로 끈 건 해당 없음)
            try { RegisterApplicationRestart("--tray", 0); } catch { }

            bool firstRun = !File.Exists(Paths.Config);
            new Store();
            Icons.Load();
            IconSweep.Start();
            State.Start();
            Audio.StartMicWatch();
            // 메모리 기록 (누수 찾기, 30분마다): 전체 · .NET · 핸들
            _memLog = new System.Threading.Timer(_ =>
            {
                try
                {
                    using var me = System.Diagnostics.Process.GetCurrentProcess();
                    var gi = GC.GetGCMemoryInfo();
                    Log.Write($"메모리 전체 {me.PrivateMemorySize64 >> 20}MB · .NET {GC.GetTotalMemory(false) >> 20}MB (힙 {gi.HeapSizeBytes >> 20}MB, GC {GC.CollectionCount(0)}/{GC.CollectionCount(1)}/{GC.CollectionCount(2)}) · 핸들 {me.HandleCount} · 스레드 {me.Threads.Count}");
                }
                catch { }
            }, null, TimeSpan.FromMinutes(1), TimeSpan.FromMinutes(30));
            var server = new Server
            {
                PickFile = () => Dispatcher.Invoke(() =>
                {
                    var dlg = new OpenFileDialog { Title = "실행할 파일 선택", Filter = "모든 파일|*.*|프로그램|*.exe;*.lnk;*.bat;*.cmd" };
                    return dlg.ShowDialog(_editor) == true ? dlg.FileName : "";
                }),
                GetAutostart = () => Autostart,
                SetAutostart = v => Dispatcher.Invoke(() => { Autostart = v; UpdateMenu(); }),
                // 설정 화면 '연결': 밖에서 쓰기 준비됐는지, 폰 연결 설정 실행
                TailnetReady = () => TailnetRuleExists(Server.I.Port),
                PhoneSetup = () => Dispatcher.Invoke(RunPhoneSetup),
                // 설정 화면 '화면': 버튼판마다 지금 '항상 위'인지
                GetTops = () => Dispatcher.Invoke(() => { var o = new System.Text.Json.Nodes.JsonObject(); foreach (var (id, w) in _decks) o[id] = w.IsTop; return o; }),
            };
            server.Start();
            // 밖에서 쓰기 (켜 둔 경우). PIN이 바뀌면 다시 확인
            Funnel.Apply();
            Store.I.Changed += _ => Funnel.Apply();
            if (firstRun) Autostart = true;

            SyncDecks(!_startHidden);
            Store.I.Changed += _ => Dispatcher.BeginInvoke(new Action(() => SyncDecks(true)));
            // '가상 버튼판 보이기/숨기기' 동작
            Actions.ToggleDeck = id => Dispatcher.BeginInvoke(new Action(() =>
            {
                var d = !string.IsNullOrEmpty(id) && _decks.TryGetValue(id, out var x) ? x : _deck;
                d?.ToggleDeck();
            }));
            BuildTray();
            if (server.StartError == null && Environment.GetCommandLineArgs().Contains("--editor")) OpenEditor();

            if (server.StartError != null)
                MessageBox.Show($"서버 시작 실패\n{server.StartError}\n\n포트 {server.Port}를 다른 프로그램이 사용 중일 수 있음", "My Deck", MessageBoxButton.OK, MessageBoxImage.Warning);
            else if (firstRun)
                Notify(server.LanEnabled ? "실행됨 · 폰 접속 주소: 설정 → 연결" : "실행됨 · 폰 연결: 설정 → 연결 → 연결 설정");

            // 자동 업데이트 (깃허브 Releases)
            Updater.Quit = () => Dispatcher.Invoke(Quit);
            Updater.Start(msg => Dispatcher.BeginInvoke(new Action(() =>
            {
                Notify(msg);
                _balloonUpdate = Updater.Latest != null && msg.StartsWith("새 버전");
            })));
            // 설치가 시작되면 (트레이·알림·웹 어디서 눌러도) 게이지 창
            Updater.Changed += () => Dispatcher.BeginInvoke(new Action(ShowUpdateProgress));

            // 두 번째 실행 → 창 보여주기
            new Thread(() =>
            {
                while (true) { _showEvt.WaitOne(); Dispatcher.BeginInvoke(new Action(() => _deck?.ShowDeck())); }
            }) { IsBackground = true }.Start();
        }

        /// 가상 기기마다 버튼판 창 하나: 새로 생긴 기기는 창을 만들고, 지운 기기는 창을 닫음
        void SyncDecks(bool showNew)
        {
            var cfg = Store.I.Get();
            var ids = Model.Devices(cfg).Where(d => d.Str("kind") == "virtual").Select(d => d.Str("id")).ToList();
            foreach (var gone in _decks.Keys.Except(ids).ToList())
            {
                var w = _decks[gone]; _decks.Remove(gone);
                w.AllowClose = true; w.CloseDeck();
            }
            foreach (var id in ids.Where(i => !_decks.ContainsKey(i)))
            {
                var w = MakeDeck(id);
                w.OpenEditor += OpenEditor;
                w.HiddenChanged += UpdateMenu;
                _decks[id] = w;
                if (showNew) w.ShowDeck();
            }
            UpdateMenu();
        }

        /// 버튼판 창: 그래픽카드로 직접 그리는 창(크기 바꿀 때 안 튐). 그래픽카드 준비에 실패하면 예전 창
        static IDeck MakeDeck(string id)
        {
            if (Environment.GetEnvironmentVariable("MYDECK_WPF") != "1")
                try { return new DeckForm(id); }
                catch (Exception e) { Log.Write("그래픽카드 버튼판 실패, 예전 창으로: " + e); }
            return new DeckWindow(id);
        }

        public static void Notify(string msg)
        {
            if (_me?._tray == null) return;
            _me._tray.ShowBalloonTip(4000, "My Deck", msg, WF.ToolTipIcon.None);
        }

        static bool Autostart
        {
            get { using var k = Registry.CurrentUser.OpenSubKey(RunKey); return k?.GetValue("MyDeck") is string s && s.Contains(Environment.ProcessPath, StringComparison.OrdinalIgnoreCase); }
            set
            {
                using var k = Registry.CurrentUser.OpenSubKey(RunKey, true) ?? Registry.CurrentUser.CreateSubKey(RunKey);
                if (value) k.SetValue("MyDeck", $"\"{Environment.ProcessPath}\" --tray");
                else k.DeleteValue("MyDeck", false);
            }
        }

        // 버튼판은 포커스를 받지 않아 다시 클릭한 편집창에 Activated가 오지 않을 수 있다.
        internal static IntPtr ActiveEditor => _me?._editor is { IsActive: true, IsVisible: true } editor
            ? new System.Windows.Interop.WindowInteropHelper(editor).Handle : IntPtr.Zero;

        void OpenEditor(string hash = null)
        {
            if (Server.I.StartError != null) { MessageBox.Show("서버 꺼짐 · 편집 화면 열기 실패", "My Deck"); return; }
            if (_editor == null || !_editor.IsLoaded)
            {
                _editor = new EditorWindow(Server.I.Port, hash);
                _editor.Closed += (s, e) => _editor = null;
                _editor.Show();
            }
            else _editor.Go(hash);
            if (_editor.WindowState == WindowState.Minimized) _editor.WindowState = WindowState.Normal;
            _editor.ShowInFront();
        }

        void BuildTray()
        {
            var menu = new WF.ContextMenuStrip { ShowImageMargin = false, ShowCheckMargin = true, Font = new System.Drawing.Font("Segoe UI", 9f) };
            _miShow = new WF.ToolStripMenuItem("버튼판 보이기", null, (s, e) => _deck?.ToggleDeck()) { Font = new System.Drawing.Font("Segoe UI", 9f, System.Drawing.FontStyle.Bold) };
            _miTop = new WF.ToolStripMenuItem("항상 위에", null, (s, e) => { if (_deck != null) { _deck.IsTop = !_deck.IsTop; UpdateMenu(); } });
            _miAuto = new WF.ToolStripMenuItem("로그인할 때 자동 실행", null, (s, e) => { Autostart = !Autostart; UpdateMenu(); });
            menu.Items.Add(_miShow);
            menu.Items.Add(new WF.ToolStripMenuItem("편집…", null, (s, e) => OpenEditor()));
            menu.Items.Add(_miTop);
            menu.Items.Add(new WF.ToolStripSeparator());
            menu.Items.Add(_miAuto);
            menu.Items.Add(new WF.ToolStripMenuItem("기록 파일 열기", null, (s, e) => Process.Start(new ProcessStartInfo(Paths.Log) { UseShellExecute = true })));
            _miUpd = new WF.ToolStripMenuItem("업데이트 확인", null, async (s, e) =>
            {
                if (Updater.Latest != null) { await Updater.Install(); return; }
                var has = await Updater.Check();
                Notify(has ? $"새 버전 v{Updater.Latest.Str("version")} · 눌러서 설치" : Updater.Status);
                _balloonUpdate = has;
            });
            menu.Items.Add(_miUpd);
            menu.Items.Add(new WF.ToolStripSeparator());
            menu.Items.Add(new WF.ToolStripMenuItem("종료", null, (s, e) => Quit()));
            menu.Opening += (s, e) => UpdateMenu();

            System.Drawing.Icon icon;
            try { icon = new System.Drawing.Icon(GetResourceStream(new Uri("pack://application:,,,/app.ico")).Stream, WF.SystemInformation.SmallIconSize); }
            catch { icon = System.Drawing.Icon.ExtractAssociatedIcon(Environment.ProcessPath); }
            _tray = new WF.NotifyIcon { Icon = icon, Text = "My Deck", ContextMenuStrip = menu, Visible = true };
            _tray.MouseClick += (s, e) => { if (e.Button == WF.MouseButtons.Left) _deck?.ToggleDeck(); };
            _tray.BalloonTipClicked += async (s, e) => { if (_balloonUpdate && Updater.Latest != null) { _balloonUpdate = false; await Updater.Install(); } };
            _tray.BalloonTipClosed += (s, e) => _balloonUpdate = false;
            UpdateMenu();
        }

        UpdateWindow _updWin;
        void ShowUpdateProgress()
        {
            var st = Updater.Status ?? "";
            bool installing = st.StartsWith("받는 중") || st == "설치 중" || st == "다시 켜는 중";
            if (_updWin == null)
            {
                if (!installing) return;
                _updWin = new UpdateWindow(Updater.Current.ToString(3), Updater.Latest?.Str("version") ?? "?");
                _updWin.Closed += (s, e) => _updWin = null;
                _updWin.Show();
            }
            if (installing || st.StartsWith("설치 실패")) _updWin.SetState(st, Updater.Progress);
        }

        void UpdateMenu()
        {
            if (_tray == null || _deck == null) return;
            _miShow.Text = _deck.Shown ? "버튼판 숨기기" : "버튼판 보이기";
            _miTop.Checked = _deck.IsTop;
            // 버튼판이 여러 개면 나머지는 하위 메뉴로
            _miShow.DropDownItems.Clear();
            if (_decks.Count > 1)
            {
                var cfg = Store.I.Get();
                foreach (var (id, w) in _decks)
                {
                    var name = Model.Device(cfg, id).Str("name", id);
                    _miShow.DropDownItems.Add(new WF.ToolStripMenuItem(name, null, (s, e) => w.ToggleDeck()) { Checked = w.Shown });
                }
            }
            _miAuto.Checked = Autostart;
            _miUpd.Visible = Updater.Repo != "";
            _miUpd.Text = Updater.Latest != null ? $"업데이트 설치 (v{Updater.Latest.Str("version")})" : $"업데이트 확인 (v{Updater.Current.ToString(3)})";
            _miUpd.Font = new System.Drawing.Font("Segoe UI", 9f, Updater.Latest != null ? System.Drawing.FontStyle.Bold : System.Drawing.FontStyle.Regular);

        }

        // setup-phone.ps1이 만드는 Tailscale용 방화벽 규칙이 있는지
        static bool TailnetRuleExists(int port)
        {
            try
            {
                var t = Type.GetTypeFromProgID("HNetCfg.FwPolicy2");
                if (t == null) return false;
                dynamic fw = Activator.CreateInstance(t);
                var r = fw.Rules.Item($"MyDeck TCP {port} Tailscale");
                return r != null;
            }
            catch { return false; }
        }

        void RunPhoneSetup()
        {
            var script = Path.Combine(Paths.AppDir, "setup-phone.ps1");
            if (!File.Exists(script)) { MessageBox.Show("setup-phone.ps1 파일 없음", "My Deck"); return; }
            var sid = System.Security.Principal.WindowsIdentity.GetCurrent().User?.Value ?? "";
            try
            {
                Process.Start(new ProcessStartInfo("powershell.exe",
                    $"-NoProfile -ExecutionPolicy Bypass -File \"{script}\" -Port {Server.I.Port} -Sid {sid} -Exe \"{Environment.ProcessPath}\"")
                { UseShellExecute = true, Verb = "runas" });
            }
            catch (System.ComponentModel.Win32Exception) { /* 사용자가 UAC 취소 */ }
        }

        [System.Runtime.InteropServices.DllImport("kernel32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
        static extern int RegisterApplicationRestart(string args, int flags);

        void Quit()
        {
            Log.Write("끔 (트레이 '끝내기' 또는 업데이트)");
            Funnel.Stop();
            _deck.AllowClose = true;
            _tray.Visible = false;
            _tray.Dispose();
            Shutdown();
        }
    }
}
