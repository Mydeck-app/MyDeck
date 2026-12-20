using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Windows.Threading;
using Vortice.Direct2D1;
using Vortice.DXGI;
using Vortice.Mathematics;
using WF = System.Windows.Forms;
using WM = System.Windows.Media;
using WMI = System.Windows.Media.Imaging;

namespace MyDeck
{
    /// PC 가상 버튼판 — 그래픽카드 출력판(스왑체인)에 직접 그리는 창.
    /// 창 크기를 끄는 동안엔 출력판 크기를 그대로 두고 Windows가 마지막 장면을 창 크기와 같은 순간에 늘려 보여 줌
    /// (그 사이에도 움짤은 계속 움직임). 놓으면 출력판을 새 크기로 바꾸고 한 번 다시 그림 → 튀지 않음.
    /// 좌표는 모두 DIP(96dpi 기준)이고 그릴 때 화면 배율을 곱함. 동작은 예전 WPF 창(DeckWindow)과 같음.
    sealed partial class DeckForm : WF.Form, IDeck
    {
        static readonly Color4 CBg = Gpu.C("#141414"), CBar = Gpu.C("#141414"), CLine = Gpu.C("#2a2a2a"), CText = Gpu.C("#e8e8e8"),
            CDim = Gpu.C("#7d7d7d"), CEmpty = Gpu.C("#1b1b1b"), CAccent = Gpu.C("#e89234"), COk = Gpu.C("#3f9f63"), CErr = Gpu.C("#d24c4c");
        const float BarH = 30, AreaTop = 2, Border = 1, Corner = 8;
        const double GapRatio = 4.0 / 76.0;
        static double GapFor(double size) => Math.Max(2, Math.Floor(size * GapRatio + 1e-6));

        public event Action<string> OpenEditor;
        public event Action HiddenChanged;
        public string DeviceId { get; }
        public bool AllowClose { get; set; }

        string _profileId, _activeSeen;
        int _pageIdx;
        readonly List<string> _folders = new();
        bool _popupMode;
        JsonObject _cfg, _dev;
        WinState _ws;
        string WsPath => Path.Combine(Paths.Data, $"window-{DeviceId}.json");
        bool _topmost;

        sealed class WinState
        {
            public double Left { get; set; } = double.NaN;
            public double Top { get; set; } = double.NaN;
            public double Width { get; set; } = double.NaN;
            public double Height { get; set; } = double.NaN;
            public bool Topmost { get; set; } = true;
            public int KeySize { get; set; }
            // 화면 픽셀 (그래픽카드 창)
            public int LeftPx { get; set; } = int.MinValue;
            public int TopPx { get; set; } = int.MinValue;
            public int WidthPx { get; set; }
        }

        JsonObject Vsd => _dev?["vsd"] as JsonObject ?? Model.DefaultVsd();
        internal double Op(string kind) => Math.Clamp((_dev?["op"] as JsonObject)?.Int(kind, 100) ?? 100, 0, 100) / 100.0;
        internal JsonObject Cfg => _cfg;
        internal static readonly System.Diagnostics.Stopwatch Clock = System.Diagnostics.Stopwatch.StartNew();
        internal static double Now => Clock.Elapsed.TotalMilliseconds;

        public DeckForm(string deviceId)
        {
            Gpu.Init();
            DeviceId = deviceId;
            Text = "My Deck";
            AutoScaleMode = WF.AutoScaleMode.None;
            FormBorderStyle = WF.FormBorderStyle.Sizable;
            MaximizeBox = false;
            ShowInTaskbar = true;
            StartPosition = WF.FormStartPosition.Manual;
            BackColor = System.Drawing.Color.FromArgb(0x14, 0x14, 0x14);
            AllowDrop = true;
            SetStyle(WF.ControlStyles.AllPaintingInWmPaint | WF.ControlStyles.Opaque | WF.ControlStyles.UserPaint, true);
            try { Icon = new System.Drawing.Icon(System.Windows.Application.GetResourceStream(new Uri("pack://application:,,,/app.ico")).Stream); } catch { }

            try
            {
                var p = File.Exists(WsPath) ? WsPath : deviceId == "pc" && File.Exists(Paths.Window) ? Paths.Window : null;
                if (p != null) _ws = JsonSerializer.Deserialize<WinState>(File.ReadAllText(p));
            }
            catch { }
            _ws ??= new WinState();
            _topmost = _ws.Topmost;

            // 시계 · 달력 버튼: 초가 바뀌는 순간에 같이 다시 그림 (버튼 여러 개가 같은 박자로)
            _clockT = new DispatcherTimer();
            _clockT.Tick += (s, e) =>
            {
                _clockT.Interval = TimeSpan.FromMilliseconds(1000 - DateTime.Now.Millisecond + 5);
                if (!Visible || IsDisposed || WindowState == WF.FormWindowState.Minimized) return;
                RefreshClocks();
            };
            _clockT.Interval = TimeSpan.FromMilliseconds(1000 - DateTime.Now.Millisecond + 5);
            _clockT.Start();
            _saveSize = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(600) };
            _saveSize.Tick += (s, e) => { _saveSize.Stop(); SavePos(); };
            _timer.Tick += (s, e) => Tick();
            _coverTimer.Tick += (s, e) => UpdateAnim();
            InitDwell();

            _disp = Dispatcher.CurrentDispatcher;
            _storeChanged = _ => _disp.BeginInvoke(new Action(() =>
            {
                if (_clockQuit || IsDisposed) return;
                // 배치 잠금만 바뀜: 버튼판을 통째로 다시 만들지 않음 (다시 만들기 0.3~0.4초 동안 마우스가 버벅였음)
                if (_lightChange) { _lightChange = false; _cfg = Store.I.Get(); _dev = Model.Device(_cfg, DeviceId); return; }
                Rebuild();
            }));
            _stateChanged = _ => _disp.BeginInvoke(new Action(OnState));
            Store.I.Changed += _storeChanged;
            State.Changed += _stateChanged;
            // 크기: 저장된 크기 또는 키 크기 설정
            CreateHandle();
            Rebuild();
            float sc = Scale;
            int wpx = _ws.WidthPx > 0 ? _ws.WidthPx : (int)Math.Round((double.IsNaN(_ws.Width) ? WidthFor(Math.Clamp(Vsd.Int("keySize", 76), 30, 240)) : _ws.Width) * sc);
            Size = new System.Drawing.Size(wpx, (int)Math.Round(HeightFor(wpx / sc) * sc));
            _coverTimer.Start();
        }
        readonly Dispatcher _disp;
        readonly Action<int> _storeChanged;
        readonly Action<JsonObject> _stateChanged;

        // ---------- 창 만들기 ----------
        const int WS_EX_NOACTIVATE = 0x08000000, WS_EX_APPWINDOW = 0x00040000, WS_EX_TOOLWINDOW = 0x80, WS_EX_LAYERED = 0x80000, WS_EX_TOPMOST = 0x8;
        protected override WF.CreateParams CreateParams
        {
            get
            {
                var cp = base.CreateParams;
                cp.ExStyle = (cp.ExStyle & ~WS_EX_TOOLWINDOW) | WS_EX_NOACTIVATE | WS_EX_APPWINDOW;
                if (_topmost) cp.ExStyle |= WS_EX_TOPMOST;
                return cp;
            }
        }
        protected override bool ShowWithoutActivation => true;

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            var h = Handle;
            int round = 2; DwmSetWindowAttribute(h, 33, ref round, 4);   // 윈도우 11 둥근 모서리
            int noBorder = unchecked((int)0xFFFFFFFE); DwmSetWindowAttribute(h, 34, ref noBorder, 4);   // 윈도우 테두리 끔 (직접 그림)
            SetWindowPos(h, IntPtr.Zero, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOZORDER | SWP_NOACTIVATE | 0x20 /*FRAMECHANGED*/);
            InitHosts();
            PlaceHosts();
            InitSwap();
            ApplyAlpha();
            RegisterHotkey();
            _mouseProc = MouseLL;
            _mouseHook = SetWindowsHookEx(14, _mouseProc, GetModuleHandle(null), 0);
        }

        protected override void OnFormClosing(WF.FormClosingEventArgs e)
        {
            if (!AllowClose) { e.Cancel = true; HideDeck(); return; }
            base.OnFormClosing(e);
        }
        protected override void OnFormClosed(WF.FormClosedEventArgs e)
        {
            Store.I.Changed -= _storeChanged;
            State.Changed -= _stateChanged;
            base.OnFormClosed(e);
            if (_mouseHook != IntPtr.Zero) UnhookWindowsHookEx(_mouseHook);
            _mouseHook = IntPtr.Zero;
            _timer.Stop(); _coverTimer.Stop(); _clockT.Stop(); _saveSize.Stop();
            _tipTimer?.Stop(); _dwellTimer?.Stop(); StopGuard(); HiRes(false);
            _clockQuit = true; _clockOn = false; _clockWake.Set();
            _timer.Dispose(); _tip.Dispose();
            foreach (var slot in _slots) slot.Dispose();
            foreach (var page in _swPreviews) foreach (var slot in page.Slots) slot.Dispose();
            foreach (var page in _slotCache.Values) foreach (var slot in page) slot.Dispose();
            _carry?.Ghost?.Dispose();
            _slots.Clear(); _swPreviews.Clear(); _slotCache.Clear(); _blurCache.Clear();
            _barRt?.Dispose(); _barRt = null;
            ReleaseOverlay(); _solid?.Dispose(); _target?.Dispose(); _ctx?.Dispose(); _swap?.Dispose();
            _ctx = null; _target = null; _swap = null;
        }

        void RefreshClocks()
        {
            bool changed = false;
            foreach (var slot in _slots)
                if (slot is KeyItem key && Labels.IsClock(key.Data?["action"])) changed |= key.RefreshState();
            if (changed) Invalidate2();
        }

        bool _firstShown;
        protected override void OnVisibleChanged(EventArgs e)
        {
            base.OnVisibleChanged(e);
            UpdateAnim();
            Invalidate2();
            if (Visible && _firstShown) RefreshClocks();
            if (Visible && !_firstShown)
            {
                _firstShown = true;
                Log.Write($"첫 화면 {(DateTime.Now - System.Diagnostics.Process.GetCurrentProcess().StartTime).TotalMilliseconds:0}ms (그래픽카드 창)");
            }
        }

        [DllImport("user32.dll")] static extern uint GetDpiForWindow(IntPtr h);
        /// 화면 배율 (WinForms의 DeviceDpi는 WPF 앱 안에선 96으로 남을 수 있어 창에 직접 물어봄)
        new float Scale => (IsHandleCreated ? Math.Max(96u, GetDpiForWindow(Handle)) : 96u) / 96f;

        // ---------- 출력판 ----------
        IDXGISwapChain1 _swap;
        ID2D1DeviceContext _ctx;
        ID2D1Bitmap1 _target;
        int _bufW, _bufH;
        bool _sizing;

        void InitSwap()
        {
            _ctx = Gpu.D2Dev.CreateDeviceContext(DeviceContextOptions.None);
            _ctx.TextAntialiasMode = Vortice.Direct2D1.TextAntialiasMode.Grayscale;
            var cs = _swapHost.ClientSize;
            _bufW = Math.Max(8, cs.Width); _bufH = Math.Max(8, cs.Height);
            Log.Write($"출력판 만듦 {_bufW}x{_bufH} (배율 {Scale}, 칸 {Cols}x{Rows})");
            var desc = new SwapChainDescription1
            {
                Width = (uint)_bufW, Height = (uint)_bufH,
                Format = Format.B8G8R8A8_UNorm,
                BufferCount = 2,
                BufferUsage = Usage.RenderTargetOutput,
                SampleDescription = new SampleDescription(1, 0),
                Scaling = Scaling.Stretch,          // 창 크기가 바뀌면 Windows가 마지막 장면을 늘려서 보여 줌
                SwapEffect = SwapEffect.FlipDiscard,
                AlphaMode = Vortice.DXGI.AlphaMode.Ignore,
            };
            _swap = Gpu.Dxgi.CreateSwapChainForHwnd(Gpu.D3D, _swapHost.Handle, desc, null, null);
            Gpu.Dxgi.MakeWindowAssociation(_swapHost.Handle, WindowAssociationFlags.IgnoreAll);
            BindTarget();
        }

        void BindTarget()
        {
            using var surface = _swap.GetBuffer<IDXGISurface>(0);
            var props = new BitmapProperties1(new Vortice.DCommon.PixelFormat(Format.B8G8R8A8_UNorm, Vortice.DCommon.AlphaMode.Ignore), 96, 96, BitmapOptions.Target | BitmapOptions.CannotDraw);
            _target = _ctx.CreateBitmapFromDxgiSurface(surface, props);
            _ctx.Target = _target;
        }

        void ResizeBuffers()
        {
            if (_swap == null) return;
            var cs = _swapHost.ClientSize;
            int w = Math.Max(8, cs.Width), h = Math.Max(8, cs.Height);
            if (w == _bufW && h == _bufH) return;
            Log.Write($"출력판 {_bufW}x{_bufH} → {w}x{h} (배율 {Scale})");
            ReleaseOverlay();
            _ctx.Target = null;
            _target?.Dispose(); _target = null;
            Gpu.D3D.ImmediateContext.ClearState(); Gpu.D3D.ImmediateContext.Flush();   // 이전 출력판을 완전히 놓아야 크기를 바꿀 수 있음
            try { _swap.ResizeBuffers(2, (uint)w, (uint)h, Format.Unknown, SwapChainFlags.None).CheckError(); _bufW = w; _bufH = h; }
            catch (Exception e) { Log.Write("출력판 크기 바꾸기 실패: " + e.Message); }
            BindTarget();
            _layoutSig = null;
        }

        // ---------- 그리기 시점 ----------
        readonly WF.Timer _timer = new() { Interval = 15 };
        bool _dirty;
        double _nextGifAt = double.MaxValue;
        internal void Invalidate2() { if (_clockQuit || IsDisposed) return; _dirty = true; if (!_timer.Enabled) _timer.Start(); }
        internal void NoteGif(double at) { if (at < _nextGifAt) _nextGifAt = at; }
        internal bool IsFlipping => _swiping || _swSettling || _flipX.Moving(Now);

        // ---------- 화면 맞춤 시계 ----------
        // 창 타이머(WM_TIMER)는 윈도우 시계 단위(15.6ms)에 묶여서 다른 프로그램 상태에 따라 초당 64장/32장을 오감
        // → 움직이는 동안에는 화면이 바뀔 때마다(DwmFlush) 한 번씩 그리게 함
        [DllImport("dwmapi.dll")] static extern int DwmFlush();
        System.Threading.Thread _clock;
        readonly System.Threading.AutoResetEvent _clockWake = new(false);
        volatile bool _clockOn, _clockQuit;
        int _clockPosted;
        void ClockOn(bool on)
        {
            if (on == _clockOn) return;
            _clockOn = on;
            if (!on) return;
            if (_clock == null)
            {
                _clock = new System.Threading.Thread(ClockLoop) { IsBackground = true, Name = "deck-clock" };
                _clock.Start();
            }
            _clockWake.Set();
        }
        void ClockLoop()
        {
            while (!_clockQuit)
            {
                if (!_clockOn) { _clockWake.WaitOne(); continue; }
                if (DwmFlush() != 0) System.Threading.Thread.Sleep(5);
                if (!_clockOn || _clockQuit) continue;
                if (System.Threading.Interlocked.Exchange(ref _clockPosted, 1) != 0) continue;   // 앞 차례를 아직 못 그림 → 쌓지 않음
                try { if (IsHandleCreated && !IsDisposed) BeginInvoke(new Action(ClockTick)); else _clockPosted = 0; }
                catch { _clockPosted = 0; }
            }
        }
        void ClockTick() { _clockPosted = 0; Tick(true); }

        // ---------- 정밀 타이머 ----------
        // 설정창을 닫으면 MyDeck이 '뒤에 있는 프로그램'이 되어 윈도우가 타이머를 15.6ms 단위로 묶고 절전으로 느리게 돌림
        // (설정창이 열려 있으면 프로세스가 앞에 있어서 괜찮았음) → 움직이는 동안만 1ms 타이머 + 시작할 때 절전 제한 끔(App.NoThrottle)
        [DllImport("winmm.dll")] static extern uint timeBeginPeriod(uint p);
        [DllImport("winmm.dll")] static extern uint timeEndPeriod(uint p);
        bool _hiRes;
        void HiRes(bool on)
        {
            if (on == _hiRes) return;
            _hiRes = on;
            if (on) timeBeginPeriod(1); else timeEndPeriod(1);
        }

        void Tick() => Tick(false);
        void Tick(bool fromClock)
        {
            double now = Now;
            if (_clockQuit || IsDisposed) return;
            RunDone(now);
            if (_clockQuit || IsDisposed) return;
            if (!Visible || WindowState == WF.FormWindowState.Minimized || _animOn == false && !Capture && !_sizing)
            {
                ClockOn(false);
                HiRes(false);
                if (_done.Count == 0) _timer.Stop();
                return;
            }
            bool anim = AnimActive(now);
            ClockOn(anim && Visible);
            HiRes(Visible && (anim || _animOn == true && _nextGifAt != double.MaxValue));
            if (anim && _clockOn && !fromClock) return;   // 움직이는 동안은 화면 시계가 그림
            bool gif = _animOn == true && now >= _nextGifAt;
            if (!_dirty && !anim && !gif)
            {
                if (!_animOn.GetValueOrDefault() || _nextGifAt == double.MaxValue) { if (!HasAnim(now)) { _timer.Stop(); HiRes(false); } }
                return;
            }
            if (TooSoon(now)) return;   // 드라이버가 묶어 둔 간격이 아직 안 지남 → 다음 틱에
            // 여러 GIF의 시점이 몇 ms씩 엇갈려도 유휴 중에는 한 장으로 합친다.
            // 입력·상태·전환은 이 경로를 거치지 않는다. GIF 시간은 원래 시계를 쓴다.
            bool idle = !_dirty && !anim && gif && !_arrange && !IsFlipping && !Capture && !_sizing;
            if (idle && _hover == null && now - _renderAt < 28) return;
            Render(idle);
        }

        // 여기서 바로 그리면 끄는 동안 보여주기(Present)를 기다리느라 창이 마우스를 늦게 따라옴 → 다음 틱에
        protected override void OnPaint(WF.PaintEventArgs e) => Invalidate2();
        protected override void OnPaintBackground(WF.PaintEventArgs e) { }

        // ---------- 창 크기 ----------
        double Chrome => BarH + AreaTop + Border * 2;
        double SideChrome => Border * 2;
        int Cols => Math.Clamp(_dev?.Int("cols", 5) ?? 5, 1, 12);
        int Rows => Math.Clamp(_dev?.Int("rows", 3) ?? 3, 1, 12);
        double WidthFor(double keySize) => SideChrome + Cols * keySize + (Cols + 1) * GapFor(keySize);
        double HeightFor(double windowWidth)
        {
            if (_dev == null) return Height / Scale;
            double w = Math.Max(0, windowWidth - SideChrome);
            double size = Math.Max(24, w / (Cols + (Cols + 1) * GapRatio));
            return Chrome + Rows * size + (Rows + 1) * size * GapRatio;
        }
        double WidthForHeight(double windowHeight)
        {
            double size = Math.Max(24, (windowHeight - Chrome) / (Rows + (Rows + 1) * GapRatio));
            return SideChrome + Cols * size + (Cols + 1) * size * GapRatio;
        }
        double MinWidthDip => SideChrome + Cols * 24 + (Cols + 1) * GapFor(24);

        bool _lightChange;
        void FitHeight()
        {
            if (!IsHandleCreated || WindowState != WF.FormWindowState.Normal) return;
            float sc = Scale;
            int h = (int)Math.Round(HeightFor(Width / sc) * sc);
            if (Math.Abs(h - Height) > 1) SetWindowPos(Handle, IntPtr.Zero, 0, 0, Width, h, SWP_NOMOVE | SWP_NOZORDER | SWP_NOACTIVATE);
        }

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            var st = WindowState;
            if (st != _lastState) { _lastState = st; HiddenChanged?.Invoke(); UpdateAnim(); if (st == WF.FormWindowState.Normal) { FitHeight(); RefreshClocks(); Invalidate2(); } }
            if (st == WF.FormWindowState.Minimized) return;
            PlaceHosts();
            PaintBarNow();   // 위 막대는 늘리지 않고 새 크기로 바로 그림
            if (!_sizing) { ResizeBuffers(); Render(); }   // 끄는 중엔 출력판 그대로 → Windows가 늘려 보여 줌
            if (Visible && WindowState == WF.FormWindowState.Normal) { _saveSize.Stop(); _saveSize.Start(); }
        }

        protected override void OnDpiChanged(WF.DpiChangedEventArgs e)
        {
            base.OnDpiChanged(e);
            _layoutSig = null; _barSig = null;
            PlaceHosts(); InvalidateBar();
            Invalidate2();
        }

        readonly DispatcherTimer _saveSize, _clockT;
        void SavePos()
        {
            if (!IsHandleCreated || WindowState != WF.FormWindowState.Normal || !Visible) return;
            float sc = Scale;
            _ws.WidthPx = Width; _ws.Width = Width / sc; _ws.Height = Height / sc;
            if (!_popupMode) { _ws.LeftPx = Left; _ws.TopPx = Top; _ws.Left = Left / sc; _ws.Top = Top / sc; }
            SaveWs();
        }
        void SaveWs() { try { File.WriteAllText(WsPath, JsonSerializer.Serialize(_ws)); } catch { } }

        // ---------- 지금 보는 곳: 프로필 → 페이지 → 폴더 ----------
        JsonObject Profile(JsonObject cfg) => Model.Profile(cfg, _profileId) ?? Model.Profiles(cfg, DeviceId).FirstOrDefault();
        JsonObject PageOf(JsonObject cfg)
        {
            var pages = Profile(cfg)?.Objs("pages").ToList() ?? new List<JsonObject>();
            if (pages.Count == 0) return null;
            _pageIdx = Math.Clamp(_pageIdx, 0, pages.Count - 1);
            return pages[_pageIdx];
        }
        new JsonObject Container(JsonObject cfg)
        {
            JsonObject c = PageOf(cfg);
            foreach (var fid in _folders)
            {
                var next = Model.Keys(c).Select(x => x.key).FirstOrDefault(k => k.Str("id") == fid);
                if (next == null) break;
                c = next;
            }
            return c;
        }
        bool InFolder => _folders.Count > 0;
        int PageCount => Profile(_cfg)?.Objs("pages").Count() ?? 1;
        string EditorHash(string extra = "") =>
            $"device={DeviceId}&profile={_profileId}&page={_pageIdx}" + (_folders.Count > 0 ? "&folder=" + string.Join(",", _folders) : "") + extra;
        internal string PageIndexLabel() => $"{_pageIdx + 1}";

        void GoPage(int idx) { _folders.Clear(); _sub = 0; _pageIdx = Math.Clamp(idx, 0, Math.Max(0, PageCount - 1)); Rebuild(); }
        void OpenFolder(string keyId) { _folders.Add(keyId); _sub = 0; Rebuild(); }
        void FolderUp(bool toTop) { if (toTop) _folders.Clear(); else if (_folders.Count > 0) _folders.RemoveAt(_folders.Count - 1); _sub = 0; Rebuild(); }

        static void Slow(string what, long t0) { long ms = (System.Diagnostics.Stopwatch.GetTimestamp() - t0) * 1000 / System.Diagnostics.Stopwatch.Frequency; if (ms >= 40) Log.Write($"느림 {what} {ms}ms"); }

        void Rebuild()
        {
            if (IsDisposed) return;
            long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
            _cfg = Store.I.Get();
            _dev = Model.Device(_cfg, DeviceId);
            if (_dev == null) return;
            var active = State.Current["active"].Str(DeviceId);
            if (active != "" && active != _activeSeen) { _activeSeen = active; if (_profileId != active) { _profileId = active; _pageIdx = 0; _folders.Clear(); _sub = 0; } }
            if (Profile(_cfg) == null) return;
            _profileId = Profile(_cfg).Str("id");
            var c = PageOf(_cfg);
            for (int i = 0; i < _folders.Count; i++)
            {
                var k = Model.Keys(c).Select(x => x.key).FirstOrDefault(x => x.Str("id") == _folders[i]);
                if (k == null) { _folders.RemoveRange(i, _folders.Count - i); break; }
                c = k;
            }
            // 느릴 때 어느 단계인지 로그에 같이 (예: 칸 120 · 배경 200)
            var laps = new System.Text.StringBuilder(); long lt = t0;
            void Lap(string n) { long now = System.Diagnostics.Stopwatch.GetTimestamp(), ms = (now - lt) * 1000 / System.Diagnostics.Stopwatch.Frequency; if (ms >= 15) laps.Append($" {n} {ms}"); lt = now; }
            Lap("설정");
            ApplyVsd(); Lap("창");
            BuildItems(); Lap("칸");
            _bgSrc = BgSource(BgNow()); _bgFit = FitNow(); Lap("배경");
            PrewarmSoon();
            Layout(force: true); Lap("배치");
            BuildBar(); Lap("막대");
            FitHeight(); Lap("높이");
            RegisterHotkey(); Lap("단축키");
            Invalidate2();
            Slow("버튼판 다시 만들기" + (laps.Length > 0 ? " (" + laps.ToString().Trim() + ")" : ""), t0);
        }

        void ApplyVsd()
        {
            var v = Vsd;
            if (v["topmost"] is JsonValue tv && tv.TryGetValue<bool>(out var top)) SetTop(top);
            _winAlpha = Math.Clamp(v.Int("opacity", 100), 20, 100) / 100.0;
            ApplyAlpha();
            UpdateFrame();
            int ks = Math.Clamp(v.Int("keySize", 76), 30, 240);
            if (_ws.KeySize != ks && _shownOnce)
            {
                _ws.KeySize = ks;
                float sc = Scale;
                int w = (int)Math.Round(WidthFor(ks) * sc);
                SetWindowPos(Handle, IntPtr.Zero, 0, 0, w, (int)Math.Round(HeightFor(w / sc) * sc), SWP_NOMOVE | SWP_NOZORDER | SWP_NOACTIVATE);
                SaveWs();
            }
            else if (_ws.KeySize == 0) _ws.KeySize = ks;
        }
        bool _shownOnce;

        // ---------- 화면 구성 ----------
        int _sub, _subPages = 1;
        List<(int pos, JsonObject key)> _items = new();
        string _autoSig;

        void BuildItems()
        {
            _items = new();
            var c = Container(_cfg);
            if (c == null) return;
            if (InFolder && c.Str("auto") != "")
            {
                var dyn = State.Current["dyn"]?[c.Str("id")];
                _autoSig = (dyn?.ToJsonString() ?? "") + "|" + Cols;
                foreach (var b in Dyn.Place(c, dyn, Cols)) _items.Add((b.Int("pos"), b));
            }
            else
            {
                _autoSig = null;
                foreach (var (p, k) in Model.Keys(c)) _items.Add((p, k));
                if (!InFolder && Profile(_cfg)["pinned"] is JsonObject pin)
                    foreach (var kv in pin)
                        if (int.TryParse(kv.Key, out var pp) && kv.Value is JsonObject pk && !_items.Any(x => x.pos == pp))
                            _items.Add((pp, pk));
            }
        }

        bool BgFixed => Profile(_cfg).Str("bgMode") == "one";
        string BgNow() => BgFixed ? Profile(_cfg).Str("background") : InFolder ? "" : PageOf(_cfg)?.Str("background") ?? "";
        WMI.BitmapSource _bgSrc;
        Vector3 _bgFit = new(1, .5f, .5f);
        static WMI.BitmapSource BgSource(string bg) => DeckWindow.LoadBg(bg) as WMI.BitmapSource;

        void OnState()
        {
            if (_cfg == null || IsDisposed) return;
            var active = State.Current["active"].Str(DeviceId);
            if (active != "" && active != _activeSeen) { Rebuild(); return; }
            if (_autoSig != null)
            {
                var c = Container(_cfg);
                var sig = (State.Current["dyn"]?[c.Str("id")]?.ToJsonString() ?? "") + "|" + Cols;
                if (sig != _autoSig) { BuildItems(); Layout(force: true); Invalidate2(); return; }
            }
            bool any = false;
            foreach (var k in _slots.OfType<KeyItem>()) any |= k.RefreshState();
            BuildBar();
            if (any) Invalidate2();
        }

        // ---------- 배치 ----------
        readonly List<Slot> _slots = new();
        string _layoutSig;
        double _size, _step;
        RectF _area;        // 버튼판 자리 (배경)
        float _gridX, _gridY;  // 첫 칸 왼쪽 위 (_area 기준)

        (double size, double gap) Metrics(double W, double H)
        {
            int cols = Cols, rows = Rows;
            double size = Math.Floor(Math.Max(24, Math.Min(W / (cols + (cols + 1) * GapRatio), H / (rows + (rows + 1) * GapRatio))));
            return (size, GapFor(size));
        }

        float Wd => _bufW / Scale;
        float Hd => OffY + _bufH / Scale;
        /// 위 막대 너비 (끄는 중에도 지금 창 너비)
        float BarW => ClientSize.Width / Scale;

        new void Layout(bool force = false)
        {
            if (_cfg == null || _dev == null || _bufW <= 0) return;
            float W = Wd, H = Hd;
            _area = new RectF(Border, Border + BarH + AreaTop, Math.Max(1, W - Border * 2), Math.Max(1, H - Border * 2 - BarH - AreaTop));
            var (size, gap) = Metrics(_area.Width, _area.Height);
            _size = size; _step = size + gap;
            int cols = Cols, rows = Rows;
            double gridW = cols * size + (cols + 1) * gap;
            _gridX = (float)Math.Round((_area.Width - gridW) / 2 + gap);
            _gridY = (float)gap;
            var sig = $"{cols}|{rows}|{_sub}";
            if (!force && sig == _layoutSig && _slots.Count > 0)
            {
                foreach (var s in _slots) s.Size = size;
                return;
            }
            _layoutSig = sig;
            int n = _items.Count == 0 ? 0 : _items.Max(x => x.pos) + 1;
            int oldSub = _sub, oldPages = _subPages;
            var cells = DeckWindow.PageCells(n, cols * rows, InFolder, ref _sub, out _subPages);
            if (InFolder && (oldSub != _sub || oldPages != _subPages)) _barSig = null;
            // 지금 장의 키는 모아 두고, 갈 장의 키는 모아 둔 게 있으면 그걸 씀
            CheckSlotVer();
            StashSlots(_slotKey, _slots.ToList());
            _slots.Clear();
            _slotKey = SlotKey(_pageIdx, _sub);
            _slots.AddRange(TakeSlots(_slotKey) ?? MakeSlots(cells));
            for (int i = 0; i < _slots.Count; i++) { _slots[i].Index = i; _slots[i].Size = size; }
            _hover = null;
            ApplyWiggle();
            HideCarrySource();
            _animOn = null; UpdateAnim();
        }

        List<Slot> MakeSlots(List<int> cells)
        {
            bool hideEmpty = Vsd.Bool("hideEmpty");
            var slots = new List<Slot>();
            foreach (var cell in cells)
            {
                if (cell == DeckWindow.CellBack) slots.Add(new KeyItem(this, DeckWindow.Synthetic("__back", "뒤로", "arrow-left"), -1));
                else if (cell == DeckWindow.CellPrev) slots.Add(new KeyItem(this, DeckWindow.Synthetic("__prev", "이전", "arrow-left", dim: _sub <= 0), -1));
                else if (cell == DeckWindow.CellNext) slots.Add(new KeyItem(this, DeckWindow.Synthetic("__next", $"다음 {_sub + 1}/{_subPages}", "arrow-right", dim: _sub >= _subPages - 1), -1));
                else
                {
                    var it = _items.FirstOrDefault(x => x.pos == cell);
                    slots.Add(it.key != null ? new KeyItem(this, it.key, cell) : new EmptySlot(cell, hideEmpty));
                }
            }
            return slots;
        }

        /// i번째 칸의 왼쪽 위 (창 기준 DIP)
        Vector2 CellPos(int i) => new(_area.X + _gridX + (float)((i % Cols) * _step), _area.Y + _gridY + (float)((i / Cols) * _step));

        // ---------- 위 막대 ----------
        sealed class BarItem { public RectF R; public string Text; public bool Strong; public Action Click; public string Tip; public bool Page, Dim; }   // Page: 페이지 넘기기 (크고 밝게)
        readonly List<BarItem> _barItems = new();
        string _barSig;
        BarItem _barHover, _barDown;

        void BuildBar()
        {
            if (_cfg == null || _dev == null) return;
            var prof = Profile(_cfg);
            int pc = InFolder ? _subPages : PageCount, cur = InFolder ? _sub : _pageIdx;
            var crumbs = new List<string>();
            if (InFolder)
            {
                var c = PageOf(_cfg);
                foreach (var fid in _folders)
                {
                    var k = Model.Keys(c).Select(x => x.key).FirstOrDefault(x => x.Str("id") == fid);
                    if (k == null) break;
                    var name = k.Str("label").Trim();
                    crumbs.Add("› " + (name == "" ? "폴더" : name));
                    c = k;
                }
            }
            var sig = $"{_arrange}|{prof?.Str("name")}|{pc}|{cur}|{string.Join("/", crumbs)}|{LayoutLocked}|{_topmost}|{BarW}|{Scale}";
            if (sig == _barSig) return;
            _barSig = sig;
            InvalidateBar();
            _barItems.Clear();
            var fmtN = Gpu.Fmt(UiFont, 12, 400);
            var fmtS = Gpu.Fmt(UiFont, 12, 600);
            float x = Border + 5;
            float end = BarW - Border - 4;
            bool tiny = end - x < 116;
            float menuWidth = Math.Clamp(end - x, 0, 31);
            float editWidth = tiny ? 0 : 42;
            float limit = end - menuWidth - editWidth - 4;
            void Add(string text, bool strong, Action click = null, string tip = null, float reserve = 0)
            {
                var fmt = strong ? fmtS : fmtN;
                float room = limit - x - reserve;
                if (room < 17) return;
                float w = Gpu.TextWidth(text, fmt) + 12;
                if (w > room)
                {
                    var name = text;
                    while (name.Length > 0 && Gpu.TextWidth(name + "…", fmt) + 12 > room)
                        name = name.Substring(0, name.Length - (name.Length > 1 && char.IsSurrogatePair(name, name.Length - 2) ? 2 : 1));
                    text = name + "…";
                    w = room;
                }
                _barItems.Add(new BarItem { R = new RectF(x, Border, w, BarH), Text = text, Strong = strong, Click = click, Tip = tip });
                x += w;
            }
            if (_arrange) Add("완료", true, ExitArrange, "옮기기 끝내기");
            else
            {
                string name = prof.Str("name", "프로필");
                const float arrowW = 32;
                float numW = pc > 1 ? Gpu.TextWidth($"{cur+1}/{pc}", fmtS) + 12 : 0;
                float pageWidth = pc > 1 ? arrowW * 2 + numW : 0;
                bool pagesFit = pc > 1 && limit - x > pageWidth + 35;
                Add(name + " ▾", true, ProfileMenu, name + " · 프로필 전환", pagesFit ? pageWidth : 0);
                if (pagesFit)
                {
                    void Page(string text, float w, bool dim, Action click, string tip)
                    {
                        _barItems.Add(new BarItem { R = new RectF(x, Border, w, BarH), Text = text, Strong = true, Click = click, Tip = tip, Page = true, Dim = dim });
                        x += w;
                    }
                    Page("‹", arrowW, cur <= 0, () => Flip(-1), "이전 페이지");
                    Page($"{cur+1}/{pc}", numW, false, () => Flip(cur < pc - 1 ? 1 : -cur), cur < pc - 1 ? "다음 페이지" : "첫 페이지");
                    Page("›", arrowW, cur >= pc - 1, () => Flip(1), "다음 페이지");
                }
                foreach (var cr in crumbs) Add(cr, true);
            }
            if (!tiny)
                _barItems.Add(new BarItem { R = new RectF(end - menuWidth - editWidth, Border, editWidth, BarH),
                    Text = "편집", Strong = true, Click = () => OpenEditor?.Invoke(EditorHash()), Tip = "버튼 추가 및 편집" });
            _barItems.Add(new BarItem { R = new RectF(end - menuWidth, Border, menuWidth, BarH),
                Text = "•••", Strong = true, Click = DeckMenu, Tip = "배치 잠금, 항상 위, 최소화" });
            Invalidate2();
        }
        void DeckMenu()
        {
            var menu = new WF.ContextMenuStrip { ShowImageMargin = false, ShowCheckMargin = true };
            if (_arrange) menu.Items.Add("옮기기 완료", null, (s, e) => ExitArrange());
            menu.Items.Add("버튼 편집…", null, (s, e) => OpenEditor?.Invoke(EditorHash()));
            menu.Items.Add("프로필 전환…", null, (s, e) => _disp.BeginInvoke(new Action(ProfileMenu)));
            if ((InFolder ? _subPages : PageCount) > 1)
            {
                menu.Items.Add("이전 페이지", null, (s, e) => Flip(-1));
                menu.Items.Add("다음 페이지", null, (s, e) => Flip(1));
            }
            menu.Items.Add(new WF.ToolStripSeparator());
            menu.Items.Add(new WF.ToolStripMenuItem("배치 잠금", null, (s, e) => ToggleLock()) { Checked = LayoutLocked });
            menu.Items.Add(new WF.ToolStripMenuItem("항상 위에 표시", null, (s, e) => IsTop = !IsTop) { Checked = _topmost });
            menu.Items.Add("최소화", null, (s, e) => MinimizeDeck());
            ShowStrip(menu);
        }
        static string _uiFont;
        internal static string UiFont => _uiFont ??= Gpu.Family("Segoe UI Variable Text, Segoe UI, Malgun Gothic");

        void ProfileMenu()
        {
            var m = new WF.ContextMenuStrip { ShowImageMargin = false, ShowCheckMargin = true, Font = new System.Drawing.Font("Segoe UI", 9f) };
            foreach (var p in Model.Profiles(_cfg, DeviceId))
            {
                var id = p.Str("id");
                m.Items.Add(new WF.ToolStripMenuItem(p.Str("name"), null, (s, e) => { Profiles.Set(DeviceId, id); _profileId = id; _pageIdx = 0; _folders.Clear(); Rebuild(); }) { Checked = id == _profileId });
            }
            m.Items.Add(new WF.ToolStripSeparator());
            m.Items.Add(new WF.ToolStripMenuItem("프로필 편집…", null, (s, e) => OpenEditor?.Invoke(EditorHash())));
            ShowStrip(m);
        }

        // ---------- 창 테두리 색 ----------
        bool _deckActive;
        Color4 _frameColor = CLine;
        void SetDeckActive(bool on) { if (!on) StopGuard(); if (_deckActive == on) return; _deckActive = on; UpdateFrame(); }
        void UpdateFrame()
        {
            var v = Vsd;
            var acc = _deckActive && v["frameAccent"]?.GetValue<bool>() != false ? DeckWindow.WinAccent() : null;
            var c = acc != null ? Gpu.C(acc.Color) : v.Str("frame") != "" ? Gpu.C(v.Str("frame")) : CLine;
            if (!c.Equals(_frameColor)) { _frameColor = c; Invalidate2(); InvalidateBar(); }
        }

        // ---------- 알림 ----------
        string _toastMsg; bool _toastErr; double _toastAt = -1e9;
        public void Toast(string msg, bool err)
        {
            _toastMsg = msg; _toastErr = err; _toastAt = Now;
            Invalidate2();
        }
        double ToastOpacity(double now)
        {
            if (_toastMsg == null) return 0;
            double t = (now - _toastAt) / 1000, hold = _toastErr ? 3 : 1.6, end = _toastErr ? 3.3 : 1.9;
            if (t < 0 || t >= end) return 0;
            return t < hold ? 1 : 1 - (t - hold) / (end - hold);
        }
    }
}
