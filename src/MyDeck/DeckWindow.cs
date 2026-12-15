using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using WF = System.Windows.Forms;

namespace MyDeck
{
    /// PC 가상 버튼판 (정품의 Virtual Stream Deck). 기기(devices의 kind=virtual)마다 창 하나.
    /// 눌러도 포커스를 가져가지 않아서 단축키가 쓰던 창(게임, OBS)으로 그대로 감.
    class DeckWindow : Window, IDeck
    {
        public static readonly Brush Bg = Hex("#141414"), Bar = Hex("#141414"), Line = Hex("#2a2a2a"),
            Text = Hex("#e8e8e8"), Dim = Hex("#7d7d7d"), Empty = Hex("#1b1b1b"), Accent = Hex("#e89234"),
            Ok = Hex("#3f9f63"), Err = Hex("#d24c4c");

        /// 편집 창 열기. 인자: "device=..&profile=..&page=n&folder=a,b&key=id" 또는 "...&new=칸"
        public event Action<string> OpenEditor;
        public event Action HiddenChanged;

        public string DeviceId { get; }
        string _profileId, _activeSeen;
        int _pageIdx;
        readonly List<string> _folders = new();   // 열어 둔 폴더 키 id (안쪽으로)
        bool _popupMode;
        readonly StackPanel _bar = new StackPanel { Orientation = Orientation.Horizontal };
        readonly Grid _grid = new Grid { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Top };
        readonly Grid _area = new Grid { Margin = new Thickness(0, 2, 0, 0), ClipToBounds = true };
        readonly Image _bgImage = new Image { Stretch = Stretch.UniformToFill, IsHitTestVisible = false };
        // 흐린 배경: 흐림 정도마다 한 번만 작게 줄여 흐리고 채도를 올려 둠 (버튼들은 자기 자리만 잘라 씀)
        // 배경 그림(넘길 때 옆 장 배경도 같이 쓰므로 그림·크기·흐림 정도별로)
        readonly Dictionary<(ImageSource, double, double, int), System.Windows.Media.Imaging.BitmapSource> _blurCache = new();
        internal System.Windows.Media.Imaging.BitmapSource BlurredBg(Image bgi, int blur)
        {
            if (bgi?.Source == null || bgi.ActualWidth < 4 || bgi.ActualHeight < 4) return null;
            // 창 크기와 상관없이 고정 해상도(가로 1600, 비율만 따름)로 한 번 만들어 두고 늘려 씀 → 창 크기를 바꿔도 다시 안 만듦
            // (창 비율은 버튼 칸에 맞춰 고정이라, 버튼 뒤 배경은 크기만 달라지고 내용은 같음)
            const double RefW = 1600;
            var size = new Size(RefW, Math.Max(8, Math.Round(RefW * bgi.ActualHeight / bgi.ActualWidth / 8) * 8));
            var ck = (bgi.Source, size.Width, size.Height, blur);
            if (_blurCache.TryGetValue(ck, out var hit)) return hit;
            // 없으면 뒤에서 만들고(켤 때·크기 바꿀 때 버벅이지 않게), 다 되면 기다리던 버튼들이 다시 그림
            if (!_blurPending.Add(ck)) return null;
            var src = bgi.Source;
            if (!src.IsFrozen) { src = src.Clone(); src.Freeze(); }
            BgWork(() =>
            {
                var bmp = MakeBlur(src, size, blur);
                Dispatcher.BeginInvoke(new Action(() =>
                {
                    _blurPending.Remove(ck);
                    if (bmp == null) return;
                    if (_blurCache.Count > 24) _blurCache.Clear();
                    _blurCache[ck] = bmp;
                    var ws = _blurWaiters.ToList(); _blurWaiters.Clear();
                    foreach (var k in ws) k.UpdateBlur();
                }));
            });
            return null;
        }
        readonly HashSet<(ImageSource, double, double, int)> _blurPending = new();
        readonly HashSet<Key> _blurWaiters = new();

        // 뒤에서 하는 그리기 일 (WPF 그리기는 STA 스레드에서만 됨) — 한 줄로 차례차례
        static readonly System.Collections.Concurrent.BlockingCollection<Action> _bgJobs = new();
        static System.Threading.Thread _bgWorker;
        internal static void BgWork(Action job)
        {
            lock (_bgJobs)
                if (_bgWorker == null)
                {
                    _bgWorker = new System.Threading.Thread(() => { foreach (var j in _bgJobs.GetConsumingEnumerable()) try { j(); } catch { } })
                    { IsBackground = true, Priority = System.Threading.ThreadPriority.BelowNormal };
                    _bgWorker.SetApartmentState(System.Threading.ApartmentState.STA);
                    _bgWorker.Start();
                }
            _bgJobs.Add(job);
        }

        internal static System.Windows.Media.Imaging.BitmapSource MakeBlur(ImageSource src, Size size, int blur, System.Numerics.Vector3 fit = default)
        {
            long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
            try
            {
                double sc = blur >= 12 ? 0.25 : blur >= 6 ? 0.5 : 1;   // 약한 흐림·굴절은 온전한 크기로 (뒤에서 만들어서 화면은 안 멈춤)
                int w = Math.Max(8, (int)(size.Width * sc)), h = Math.Max(8, (int)(size.Height * sc));
                var fill = new ImageBrush(src) { Stretch = Stretch.UniformToFill };
                if (fit.X > 1.001f || (fit.X > 0 && (Math.Abs(fit.Y - .5f) > .001f || Math.Abs(fit.Z - .5f) > .001f)))
                {
                    // 배경 위치·크기: 그림 중 보이는 부분만 잘라서 꽉 채움 (버튼판 그리기와 같은 계산)
                    double s = Math.Max(size.Width / src.Width, size.Height / src.Height) * Math.Max(1, fit.X), dw = src.Width * s, dh = src.Height * s;
                    double dx = (size.Width - dw) * fit.Y, dy = (size.Height - dh) * fit.Z;
                    fill = new ImageBrush(src) { Stretch = Stretch.Fill, ViewboxUnits = BrushMappingMode.RelativeToBoundingBox,
                        Viewbox = new Rect(-dx / dw, -dy / dh, size.Width / dw, size.Height / dh) };
                }
                var host = new Grid { Width = w, Height = h, ClipToBounds = true };
                // 밑에 선명한 것을 깔아 가장자리가 비지 않게
                host.Children.Add(new System.Windows.Shapes.Rectangle { Fill = fill });
                // 흐림 정도는 가로 1280 화면 기준
                host.Children.Add(new System.Windows.Shapes.Rectangle
                {
                    Fill = fill,
                    Effect = new System.Windows.Media.Effects.BlurEffect { Radius = Math.Max(1, blur * sc * 1.6 * size.Width / 1280), KernelType = System.Windows.Media.Effects.KernelType.Gaussian, RenderingBias = System.Windows.Media.Effects.RenderingBias.Quality },
                });
                host.Measure(new Size(w, h)); host.Arrange(new Rect(0, 0, w, h)); host.UpdateLayout();
                var rtb = new System.Windows.Media.Imaging.RenderTargetBitmap(w, h, 96, 96, PixelFormats.Pbgra32);
                rtb.Render(host);
                // 채도 1.5배 (윈도우 아크릴처럼 색이 살아 보이게)
                int stride = w * 4;
                var px = new byte[stride * h];
                rtb.CopyPixels(px, stride, 0);
                for (int i = 0; i < px.Length; i += 4)
                {
                    double bl = px[i], gr = px[i + 1], rd = px[i + 2], al = px[i + 3];
                    double l = 0.2126 * rd + 0.7152 * gr + 0.0722 * bl;
                    px[i] = (byte)Math.Clamp(l + (bl - l) * 1.5, 0, al);
                    px[i + 1] = (byte)Math.Clamp(l + (gr - l) * 1.5, 0, al);
                    px[i + 2] = (byte)Math.Clamp(l + (rd - l) * 1.5, 0, al);
                }
                var bmp = System.Windows.Media.Imaging.BitmapSource.Create(w, h, 96, 96, PixelFormats.Pbgra32, null, px, stride);
                bmp.Freeze();
                Slow($"흐린 배경 {w}x{h} (뒤에서)", t0);
                return bmp;
            }
            catch { return null; }
        }

        // 리퀴드 글래스 (웹 app.js 의 lgDisp 와 같은 계산)
        // 둥근 네모 가장자리(크기의 22%)를 볼록한 곡면 h(t) = (1-(1-t)^4)^(1/4) 로 보고, 수직으로 들어온 빛이
        // 그 기울기에서 꺾이는 정도를 스넬의 법칙(유리 1.5)으로 구해 픽셀마다 '안쪽 어디를 보여 줄지'(0~1, 최대 크기의 12%)를 정함
        // 리퀴드 굴절 (docs\리퀴드 시안.html, 웹 lqMap과 같은 식): 가장자리 29%가 볼록한 유리, 가장자리로 갈수록 바깥쪽을 끌어옴
        // 휘는 양 = 크기 × 0.29 × 0.33 × k^2.2 (k: 가장자리 1, 가운데 0) — 사용자가 시안에서 맞춘 값: 두께 29, 세기 33, 테두리 빛 100
        internal const double LgBezel = 0.29, LgMax = 0.29 * 0.33;
        static readonly Dictionary<(int, int), float[]> _lgDisp = new();
        internal static float[] LgDisp(int n, int radPct)
        {
            if (_lgDisp.TryGetValue((n, radPct), out var hit)) return hit;
            if (_lgDisp.Count > 16) _lgDisp.Clear();
            double r = Math.Min(.5, radPct / 100.0) * n, h = n / 2.0, bez = n * LgBezel;
            var o = new float[n * n * 2];
            for (int y = 0; y < n; y++)
                for (int x = 0; x < n; x++)
                {
                    double px = x + .5 - h, py = y + .5 - h, qx = Math.Abs(px) - (h - r), qy = Math.Abs(py) - (h - r);
                    double ox = Math.Max(qx, 0), oy = Math.Max(qy, 0), ol = Math.Sqrt(ox * ox + oy * oy);
                    double d = -(ol + Math.Min(Math.Max(qx, qy), 0) - r);
                    if (d <= 0 || d >= bez) continue;
                    double nx, ny;
                    if (ol > 0) { nx = ox / ol; ny = oy / ol; } else if (qx > qy) { nx = 1; ny = 0; } else { nx = 0; ny = 1; }
                    double m = Math.Pow(1 - d / bez, 2.2);   // 0~1: 가장자리일수록 크게
                    o[(y * n + x) * 2] = (float)(nx * Math.Sign(px) * m);   // 바깥쪽을 끌어옴 (버튼 주변 배경이 가장자리에 휘어 비침)
                    o[(y * n + x) * 2 + 1] = (float)(ny * Math.Sign(py) * m);
                }
            _lgDisp[(n, radPct)] = o;
            return o;
        }
        static readonly System.Runtime.CompilerServices.ConditionalWeakTable<System.Windows.Media.Imaging.BitmapSource, byte[]> _px = new();
        internal static byte[] PixelsOf(System.Windows.Media.Imaging.BitmapSource b)
        {
            if (_px.TryGetValue(b, out var hit)) return hit;
            var a = new byte[b.PixelWidth * b.PixelHeight * 4];
            b.CopyPixels(a, b.PixelWidth * 4, 0);
            _px.AddOrUpdate(b, a);
            return a;
        }
        /// 흐린 배경의 at 자리를 굴절시켜 n×n 그림으로 (가장자리는 안쪽을 끌어와 휘어 보임)
        internal static void Refract(System.Windows.Media.Imaging.BitmapSource src, Rect at, int n, int radPct, System.Windows.Media.Imaging.WriteableBitmap dst)
            => dst.WritePixels(new Int32Rect(0, 0, n, n), RefractPx(src, at, n, radPct), n * 4, 0);
        internal static byte[] RefractPx(System.Windows.Media.Imaging.BitmapSource src, Rect at, int n, int radPct)
        {
            var sp = PixelsOf(src);
            int sw = src.PixelWidth, shh = src.PixelHeight;
            var d = LgDisp(n, radPct);
            var o = new byte[n * n * 4];
            System.Threading.Tasks.Parallel.For(0, n, y =>
            {
                for (int x = 0; x < n; x++)
                {
                    int i = y * n + x;
                    double u = (x + .5) / n + d[i * 2] * LgMax, v = (y + .5) / n + d[i * 2 + 1] * LgMax;
                    double fx = Math.Clamp(at.X + u * at.Width - .5, 0, sw - 1.001), fy = Math.Clamp(at.Y + v * at.Height - .5, 0, shh - 1.001);
                    int x0 = (int)fx, y0 = (int)fy, x1 = Math.Min(x0 + 1, sw - 1), y1 = Math.Min(y0 + 1, shh - 1);
                    double ax = fx - x0, ay = fy - y0;
                    int p00 = (y0 * sw + x0) * 4, p10 = (y0 * sw + x1) * 4, p01 = (y1 * sw + x0) * 4, p11 = (y1 * sw + x1) * 4;
                    for (int c = 0; c < 4; c++)
                        o[i * 4 + c] = (byte)((sp[p00 + c] * (1 - ax) + sp[p10 + c] * ax) * (1 - ay) + (sp[p01 + c] * (1 - ax) + sp[p11 + c] * ax) * ay + .5);
                }
            });
            return o;
        }
        /// 유리·흐림 위에 까는 아주 옅은 입자 (흐림의 줄무늬를 없애고 재질 느낌)
        static Brush _noise;
        internal static Brush Noise
        {
            get
            {
                if (_noise != null) return _noise;
                const int n = 128;
                var px = new byte[n * n * 4];
                var rnd = new Random(7);
                for (int i = 0; i < px.Length; i += 4)
                {
                    byte a = (byte)rnd.Next(0, 22);
                    px[i] = px[i + 1] = px[i + 2] = a; px[i + 3] = a;   // 흰 점 (미리 곱한 알파)
                }
                var bmp = System.Windows.Media.Imaging.BitmapSource.Create(n, n, 96, 96, PixelFormats.Pbgra32, null, px, n * 4);
                bmp.Freeze();
                var b = new ImageBrush(bmp) { TileMode = TileMode.Tile, Viewport = new Rect(0, 0, n, n), ViewportUnits = BrushMappingMode.Absolute, Stretch = Stretch.None };
                b.Freeze();
                return _noise = b;
            }
        }
        const double Corner = 8;   // 창 모서리 둥글기 (윈도우 11 창과 같은 8)
        readonly Border _frame = new Border { CornerRadius = new CornerRadius(Corner), BorderThickness = new Thickness(1) };
        readonly List<FrameworkElement> _slots = new();
        readonly Border _toast;
        readonly TextBlock _toastText;
        readonly Border _pinBtn;
        readonly DispatcherTimer _saveSize;
        JsonObject _cfg, _dev;
        HwndSource _src;
        WinState _ws;
        const double GapRatio = 4.0 / 76.0, BarH = 30;   // 칸 사이 간격: 칸 크기의 약 5%
        static double GapFor(double size) => Math.Max(2, Math.Floor(size * GapRatio + 1e-6));
        public bool AllowClose { get; set; }
        string WsPath => Path.Combine(Paths.Data, $"window-{DeviceId}.json");

        class WinState
        {
            public double Left { get; set; } = double.NaN;
            public double Top { get; set; } = double.NaN;
            public double Width { get; set; } = double.NaN;
            public double Height { get; set; } = double.NaN;
            public bool Topmost { get; set; } = true;
            public int KeySize { get; set; }
        }

        JsonObject Vsd => _dev?["vsd"] as JsonObject ?? Model.DefaultVsd();
        /// 화면 설정의 아이콘(icon)·폰트(text)·그림(image)·버튼(key) 불투명도 0~1. 모든 버튼에 곱함
        double Op(string kind) => Math.Clamp((_dev?["op"] as JsonObject)?.Int(kind, 100) ?? 100, 0, 100) / 100.0;

        public DeckWindow(string deviceId)
        {
            DeviceId = deviceId;
            Title = "My Deck";
            WindowStyle = WindowStyle.None;
            // 투명 창(AllowsTransparency)은 매번 창 전체를 CPU로 다시 그려서 크기 조절이 떨리고 늦게 따라옴 →
            // 보통 창으로 그리고, 둥근 모서리는 윈도우 11에 맡기고, 창 불투명도는 창 전체 알파(SetLayeredWindowAttributes)로
            AllowsTransparency = false;
            ResizeMode = ResizeMode.CanResize;
            System.Windows.Shell.WindowChrome.SetWindowChrome(this, new System.Windows.Shell.WindowChrome
            {
                CaptionHeight = 0, ResizeBorderThickness = new Thickness(6), GlassFrameThickness = new Thickness(0),
                CornerRadius = new CornerRadius(0), UseAeroCaptionButtons = false,
            });
            MinWidth = 100;
            ShowInTaskbar = true;
            ShowActivated = false;
            try { Icon = System.Windows.Media.Imaging.BitmapFrame.Create(new Uri("pack://application:,,,/app.ico")); } catch { }
            // 모서리: 윈도우 11 창처럼 둥글게 (창 자체는 투명, 안쪽 _frame이 둥근 테두리와 배경)
            Background = Bg;
            _frame.Background = Bg;
            _frame.BorderBrush = Line;
            UseLayoutRounding = true;
            SnapsToDevicePixels = true;
            FontFamily = new FontFamily("Segoe UI Variable Text, Segoe UI, Malgun Gothic");
            TextOptions.SetTextFormattingMode(this, TextFormattingMode.Display);

            // 창 위치·크기: 기기마다 (예전 window.json은 첫 버튼판이 이어받음)
            try
            {
                var p = File.Exists(WsPath) ? WsPath : deviceId == "pc" && File.Exists(Paths.Window) ? Paths.Window : null;
                if (p != null) _ws = JsonSerializer.Deserialize<WinState>(File.ReadAllText(p));
            }
            catch { }
            _ws ??= new WinState();
            Topmost = _ws.Topmost;
            _saveSize = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(600) };
            _saveSize.Tick += (s, e) =>
            {
                _saveSize.Stop();
                if (WindowState != WindowState.Normal) return;
                _ws.Width = Width; _ws.Height = Height;
                if (!_popupMode) { _ws.Left = Left; _ws.Top = Top; }
                SaveWs();
            };
            SizeChanged += (s, e) => { if (IsVisible && WindowState == WindowState.Normal) { _saveSize.Stop(); _saveSize.Start(); } };
            StateChanged += (s, e) =>
            {
                if (WindowState == WindowState.Normal) { Layout(); FitHeight(); }
                HiddenChanged?.Invoke();
            };
            Closing += (s, e) => { if (!AllowClose) { e.Cancel = true; HideDeck(); } };

            // 위 막대: 프로필 · 페이지 · 폴더 위치 / 도구. 빈 곳을 끌면 창 이동.
            var top = new DockPanel { Background = Bar, Height = BarH, LastChildFill = true };
            var tools = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 4, 0) };
            _pinBtn = ToolButton("pin", "항상 위에", () => IsTop = !IsTop);
            _lockBtn = ToolButton("unlock", "배치 잠그기 (꾹 눌러도 안 옮겨지게)", ToggleLock);
            tools.Children.Add(_lockBtn);
            tools.Children.Add(_pinBtn);
            tools.Children.Add(ToolButton("pencil", "편집", () => OpenEditor?.Invoke(EditorHash())));
            tools.Children.Add(ToolButton("minus", "최소화", MinimizeDeck));
            DockPanel.SetDock(tools, Dock.Right);
            top.Children.Add(tools);
            _bar.Margin = new Thickness(6, 0, 0, 0);
            top.Children.Add(_bar);
            top.MouseLeftButtonDown += BarDown;
            top.MouseMove += BarMove;
            top.MouseLeftButtonUp += (s, e) => { if (_drag) { _drag = false; top.ReleaseMouseCapture(); if (WindowState == WindowState.Normal) { _ws.Left = Left; _ws.Top = Top; SaveWs(); } } };

            _toastText = new TextBlock { Foreground = Text, FontSize = 12, TextTrimming = TextTrimming.CharacterEllipsis };
            _toast = new Border
            {
                Background = Hex("#202020"), BorderBrush = Line, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(4),
                Padding = new Thickness(10, 5, 10, 5), Margin = new Thickness(10, 0, 10, 10), Child = _toastText,
                VerticalAlignment = VerticalAlignment.Bottom, HorizontalAlignment = HorizontalAlignment.Center, Opacity = 0, IsHitTestVisible = false,
            };

            var body = new Grid();
            _area.Children.Add(_bgImage);
            _area.Children.Add(_grid);
            InitCarry();
            _area.SizeChanged += (s, e) => Layout();
            _area.Background = Brushes.Transparent;
            // 휠: 슬라이더 위가 아니면 페이지(또는 폴더 화면) 넘기기
            _area.MouseWheel += (s, e) =>
            {
                if (_arrKey != null || _carry != null)
                {
                    e.Handled = true;
                    var t = Environment.TickCount64;
                    if (t - _wheelAt < 300) return;
                    _wheelAt = t;
                    StopDwell();
                    CarryFlip(e.Delta < 0 ? 1 : -1);
                    return;
                }
                if (e.Handled) return;
                e.Handled = true;
                if (_swiping || _swSettling) return;
                var now = Environment.TickCount64;
                if (now - _wheelAt < 250) return;
                _wheelAt = now;
                Flip(e.Delta < 0 ? 1 : -1);
            };
            // 마우스로 옆으로 끌면 페이지 넘기기 (화면이 마우스를 따라옴)
            _area.PreviewMouseLeftButtonDown += SwDown;
            _area.MouseLeftButtonDown += (s, e) => { if (_arrange && !e.Handled) ExitArrange(); };
            _area.PreviewMouseMove += SwMove;
            _area.PreviewMouseLeftButtonUp += (s, e) => { if (_swiping) { e.Handled = true; SwEnd(); } else _swStart = null; };
            _area.LostMouseCapture += (s, e) => { if (_swiping) SwEnd(); };
            body.Children.Add(_area);
            body.Children.Add(_toast);

            var root = new DockPanel();
            DockPanel.SetDock(top, Dock.Top);
            root.Children.Add(top);
            root.Children.Add(body);
            _frame.Child = root;
            _frame.SizeChanged += (s, e) =>
            {
                var t = _frame.BorderThickness;
                double w = Math.Max(0, _frame.ActualWidth - t.Left - t.Right), h = Math.Max(0, _frame.ActualHeight - t.Top - t.Bottom);
                root.Clip = new RectangleGeometry(new Rect(0, 0, w, h), Corner - 1, Corner - 1);
            };
            Content = _frame;

            UpdatePin();
            Store.I.Changed += _ => Dispatcher.BeginInvoke(new Action(Rebuild));
            State.Changed += _ => Dispatcher.BeginInvoke(new Action(OnState));
            SourceInitialized += OnSourceInitialized;
            ContentRendered += (s, e) => Log.Write($"첫 화면 {(DateTime.Now - System.Diagnostics.Process.GetCurrentProcess().StartTime).TotalMilliseconds:0}ms");
            IsVisibleChanged += (s, e) => UpdateAnim();
            _coverTimer.Tick += (s, e) => UpdateAnim();
            // 뒤에서 준비된 GIF가 붙으면 지금 상태(가려짐·숨김)대로 멈추거나 움직이게
            Action<FrameworkElement> onAnim = el => { if (Window.GetWindow(el) == this) { _animOn = null; UpdateAnim(); } };
            Icons.AnimAttached += onAnim;
            Closed += (s, e) => Icons.AnimAttached -= onAnim;
            _coverTimer.Start();
            Rebuild();
            var ks = Math.Clamp(Vsd.Int("keySize", 76), 30, 240);
            Width = double.IsNaN(_ws.Width) ? WidthFor(ks) : _ws.Width;
            Height = HeightFor(Width);
        }

        public static SolidColorBrush Hex(string h)
        {
            try { var b = (SolidColorBrush)new BrushConverter().ConvertFromString(h); b.Freeze(); return b; }
            catch { return Hex(Defaults.KeyColor); }
        }

        // ---------- 창 테두리: 윈도우처럼 '쓰는 중'이면 강조색 ----------
        bool _deckActive;   // 마지막으로 누른 곳이 버튼판(또는 이 프로그램 창)인지
        void SetDeckActive(bool on) { if (!on) StopGuard(); if (_deckActive == on) return; _deckActive = on; UpdateFrame(); }

        // ---- 누른 버튼판은 앞에 그대로 ----
        // 버튼판은 포커스를 안 가져가서, 쓰던 창(포커스 가진 창)이 단축키를 받거나 다시 그려지면서 버튼판 위로 올라올 때가 있음.
        // 버튼판을 누른 뒤엔, 사용자가 다른 창을 누르거나 Alt+Tab 등으로 창을 바꾸기 전까지 그 창이 버튼판을 덮으면 다시 올림
        [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] static extern IntPtr GetWindow(IntPtr h, uint cmd);
        [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr h, out GRECT r);
        [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr h);
        [StructLayout(LayoutKind.Sequential)] struct GRECT { public int L, T, R, B; }
        /// GIF 움직임: 버튼판이 숨었거나 최소화됐거나, 다른 창(전체 화면 게임 등)이 완전히 덮고 있으면 멈춤 (1초마다 확인)
        readonly DispatcherTimer _coverTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        bool? _animOn;
        void UpdateAnim()
        {
            bool on = !_frozen && IsVisible && WindowState != WindowState.Minimized && !Covered();
            if (on == _animOn) return;
            _animOn = on;
            Icons.SetAnimating(this, on);
        }
        // 창 크기를 끄는 동안엔 앱을 통째로 멈춤: 움짤·흐림 따라가기·상태 갱신·다시 만들기 다 쉼, 화면도 안 그림 (사진 창만 보임).
        // 그 사이 온 상태 변화·다시 만들기는 기억해 뒀다가 놓으면 한 번에 반영
        bool _frozen, _pendState, _pendRebuild;
        void Freeze()
        {
            if (_frozen) return;
            _frozen = true;
            Icons.HoldTime(true);
            _animOn = null; UpdateAnim();
            FollowBlur(false);
            _frame.Visibility = Visibility.Hidden;
        }
        void Unfreeze()
        {
            if (!_frozen) return;
            _frozen = false;
            Icons.HoldTime(false);
            _frame.Visibility = Visibility.Visible;
            if (_pendRebuild) Rebuild(); else if (_pendState) OnState();
            _pendRebuild = _pendState = false;
            _animOn = null; UpdateAnim();
        }
        bool Covered()
        {
            if (Topmost || _src == null) return false;
            var fg = GetForegroundWindow();
            if (fg == IntPtr.Zero || fg == _src.Handle) return false;
            GetWindowThreadProcessId(fg, out var pid);
            if (pid == (uint)Environment.ProcessId) return false;
            var cls = new System.Text.StringBuilder(64);
            GetClassName(fg, cls, 64);
            if (cls.ToString() is "Progman" or "WorkerW" or "Shell_TrayWnd") return false;   // 바탕화면·작업 표시줄은 뒤에 있음
            if (!GetWindowRect(fg, out var f) || !GetWindowRect(_src.Handle, out var me)) return false;
            return f.L <= me.L && f.T <= me.T && f.R >= me.R && f.B >= me.B;
        }

        System.Windows.Threading.DispatcherTimer _guard;
        IntPtr _guardFg;
        void StartGuard()
        {
            if (Topmost || _src == null) return;
            _guardFg = GetForegroundWindow();
            if (_guard == null)
            {
                _guard = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(120) };
                _guard.Tick += (o, a) => GuardTick();
            }
            _guard.Start();
        }
        void StopGuard() => _guard?.Stop();
        void GuardTick()
        {
            if (Topmost || _src == null || !IsVisible || WindowState == WindowState.Minimized) { StopGuard(); return; }
            var me = _src.Handle;
            var fg = GetForegroundWindow();
            if (fg == IntPtr.Zero || fg == me) return;
            GetWindowThreadProcessId(fg, out var pid);
            if (pid == (uint)Environment.ProcessId) { StopGuard(); return; }   // 내 메뉴·편집 창
            if (fg != _guardFg) { SetDeckActive(false); return; }   // 사용자가 다른 창으로 바꿈 (새로 켠 프로그램 포함) → 그 창이 앞에
            // 쓰던 창이 버튼판보다 위에 있고 겹치면 다시 올림
            bool above = false;
            for (var h = GetWindow(me, 3); h != IntPtr.Zero; h = GetWindow(h, 3))   // GW_HWNDPREV
                if (h == fg) { above = true; break; }
            if (!above || !IsWindowVisible(fg)) return;
            if (!GetWindowRect(fg, out var a) || !GetWindowRect(me, out var b)) return;
            if (a.L < b.R && b.L < a.R && a.T < b.B && b.T < a.B) BringUp();
        }

        void UpdateFrame()
        {
            // 평소엔 설정한 테두리 색, 버튼판을 누르면(윈도우의 '쓰는 중인 창'처럼) 윈도우 강조색
            var v = Vsd;
            var acc = _deckActive && v["frameAccent"]?.GetValue<bool>() != false ? WinAccent() : null;
            _frame.BorderBrush = acc ?? HexOr(v.Str("frame"), (SolidColorBrush)Line);
        }

        /// 윈도우 설정 '제목 표시줄 및 창 테두리에 강조색 표시'가 켜져 있으면 그 강조색, 아니면 null
        internal static SolidColorBrush WinAccent()
        {
            try
            {
                using var k = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\DWM");
                if (k == null || Convert.ToInt32(k.GetValue("ColorPrevalence", 0)) != 1) return null;
                if (k.GetValue("AccentColor") is not int abgr) return null;
                var b = new SolidColorBrush(Color.FromRgb((byte)(abgr & 0xff), (byte)((abgr >> 8) & 0xff), (byte)((abgr >> 16) & 0xff)));
                b.Freeze();
                return b;
            }
            catch { return null; }
        }

        static readonly Dictionary<string, FontFamily> _fontCache = new();
        internal static FontFamily KeyFont(string name)
        {
            if (!_fontCache.TryGetValue(name, out var f)) _fontCache[name] = f = new FontFamily(name + ", Segoe UI Variable Text, Segoe UI, Malgun Gothic");
            return f;
        }

        internal static SolidColorBrush HexOr(string h, SolidColorBrush fallback) => string.IsNullOrWhiteSpace(h) ? fallback : Hex(h);

        void SaveWs() { try { File.WriteAllText(WsPath, JsonSerializer.Serialize(_ws)); } catch { } }

        void UpdatePin()
        {
            if (_pinBtn == null) return;
            var host = (Viewbox)((Border)_pinBtn).Child;
            ((System.Windows.Shapes.Path)((Canvas)host.Child).Children[0]).Stroke = Topmost ? Accent : Dim;
        }

        Border ToolButton(string icon, string tip, Action click)
        {
            var b = new Border { Width = 28, Height = 26, Background = Brushes.Transparent, CornerRadius = new CornerRadius(4), ToolTip = tip, Cursor = Cursors.Hand };
            var ic = Icons.Make(icon, Dim, 14, 2.2);
            if (ic != null) { ic.HorizontalAlignment = HorizontalAlignment.Center; ic.VerticalAlignment = VerticalAlignment.Center; }
            b.Child = ic;
            b.MouseEnter += (s, e) => b.Background = Hex("#222222");
            b.MouseLeave += (s, e) => b.Background = Brushes.Transparent;
            b.MouseLeftButtonDown += (s, e) => e.Handled = true;
            b.MouseLeftButtonUp += (s, e) => { e.Handled = true; click(); };
            return b;
        }

        TextBlock BarText(string text, bool strong, Action click = null, string tip = null)
        {
            var t = new TextBlock
            {
                Text = text, FontSize = 12, Foreground = strong ? Text : Dim, FontWeight = strong ? FontWeights.SemiBold : FontWeights.Normal,
                Padding = new Thickness(6, 0, 6, 0), VerticalAlignment = VerticalAlignment.Center, Background = Brushes.Transparent, ToolTip = tip,
            };
            if (click != null)
            {
                t.Cursor = Cursors.Hand;
                t.MouseLeftButtonDown += (o, e) => e.Handled = true;
                t.MouseLeftButtonUp += (o, e) => { e.Handled = true; click(); };
            }
            return t;
        }

        // ---------- 창 끌기 (활성화 없이) ----------
        bool _drag; Point _dragStart; double _l0, _t0;
        void BarDown(object s, MouseButtonEventArgs e)
        {
            _drag = true; _dragStart = PointToScreen(e.GetPosition(this)); _l0 = Left; _t0 = Top;
            ((UIElement)s).CaptureMouse();
        }
        void BarMove(object s, MouseEventArgs e)
        {
            if (!_drag) return;
            var p = PointToScreen(e.GetPosition(this));
            var m = PresentationSource.FromVisual(this)?.CompositionTarget?.TransformFromDevice ?? Matrix.Identity;
            var d = m.Transform(new Vector(p.X - _dragStart.X, p.Y - _dragStart.Y));
            Left = _l0 + d.X; Top = _t0 + d.Y;
        }

        // ---------- 지금 보는 곳: 프로필 → 페이지 → 폴더 ----------
        JsonObject Profile(JsonObject cfg) => Model.Profile(cfg, _profileId) ?? Model.Profiles(cfg, DeviceId).FirstOrDefault();
        JsonObject PageOf(JsonObject cfg)
        {
            var pages = Profile(cfg)?.Objs("pages").ToList() ?? new List<JsonObject>();
            if (pages.Count == 0) return null;
            _pageIdx = Math.Clamp(_pageIdx, 0, pages.Count - 1);
            return pages[_pageIdx];
        }
        /// 지금 보고 있는 키 묶음 (페이지 또는 가장 안쪽 폴더 키)
        JsonObject Container(JsonObject cfg)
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

        void GoPage(int idx)
        {
            _folders.Clear(); _sub = 0;
            _pageIdx = Math.Clamp(idx, 0, Math.Max(0, PageCount - 1));
            Rebuild();
        }
        void OpenFolder(string keyId) { _folders.Add(keyId); _sub = 0; Rebuild(); }
        void FolderUp(bool toTop) { if (toTop) _folders.Clear(); else if (_folders.Count > 0) _folders.RemoveAt(_folders.Count - 1); _sub = 0; Rebuild(); }

        // 오래 걸린 일은 로그에 (켤 때 버벅임 원인 찾기용)
        static void Slow(string what, long t0) { long ms = (System.Diagnostics.Stopwatch.GetTimestamp() - t0) * 1000 / System.Diagnostics.Stopwatch.Frequency; if (ms >= 40) Log.Write($"느림 {what} {ms}ms"); }
        void Rebuild() { if (_frozen) { _pendRebuild = true; return; } long t0 = System.Diagnostics.Stopwatch.GetTimestamp(); RebuildCore(); Slow("버튼판 다시 만들기", t0); }
        void RebuildCore()
        {
            _cfg = Store.I.Get();
            _dev = Model.Device(_cfg, DeviceId);
            if (_dev == null) return;
            var active = State.Current["active"].Str(DeviceId);
            if (active != "" && active != _activeSeen) { _activeSeen = active; if (_profileId != active) { _profileId = active; _pageIdx = 0; _folders.Clear(); _sub = 0; } }
            if (Profile(_cfg) == null) return;
            _profileId = Profile(_cfg).Str("id");
            // 없어진 폴더는 닫음
            var c = PageOf(_cfg);
            for (int i = 0; i < _folders.Count; i++)
            {
                var k = Model.Keys(c).Select(x => x.key).FirstOrDefault(x => x.Str("id") == _folders[i]);
                if (k == null) { _folders.RemoveRange(i, _folders.Count - i); break; }
                c = k;
            }
            ApplyVsd();
            BuildBar();
            BuildView();
            Layout(force: true);
            FitHeight();
            RegisterHotkey();
        }

        void ApplyVsd()
        {
            var v = Vsd;
            UpdateLock();
            if (v["topmost"] is JsonValue tv && tv.TryGetValue<bool>(out var top)) SetTop(top);   // 설정 화면에서 바꾼 '항상 위'
            _winAlpha = Math.Clamp(v.Int("opacity", 100), 20, 100) / 100.0;
            ApplyAlpha();
            UpdateFrame();
            // 키 크기 설정을 바꾸면 창 너비를 거기에 맞춤
            int ks = Math.Clamp(v.Int("keySize", 76), 30, 240);
            if (_ws.KeySize != ks && IsLoaded) { _ws.KeySize = ks; Width = WidthFor(ks); SaveWs(); }
            else if (_ws.KeySize == 0) _ws.KeySize = ks;
        }

        void BuildBar()
        {
            _bar.Children.Clear();
            if (_arrange)
            {
                _bar.Children.Add(BarText("완료", true, ExitArrange, "옮기기 끝내기"));
                _bar.Children.Add(BarText("끌어서 이동", false));
                return;
            }
            var prof = Profile(_cfg);
            _bar.Children.Add(BarText(prof.Str("name", "프로필"), true, ProfileMenu, "프로필 바꾸기"));
            // 폴더 안이면 폴더의 장 수, 아니면 페이지 수
            int pc = InFolder ? _subPages : PageCount, cur = InFolder ? _sub : _pageIdx;
            if (pc > 1)
            {
                _bar.Children.Add(BarText("‹", false, () => Flip(-1), "이전 페이지"));
                _bar.Children.Add(BarText($"{cur + 1}/{pc}", false));
                _bar.Children.Add(BarText("›", false, () => Flip(1), "다음 페이지"));
            }
            if (InFolder)
            {
                var c = PageOf(_cfg);
                foreach (var fid in _folders)
                {
                    var k = Model.Keys(c).Select(x => x.key).FirstOrDefault(x => x.Str("id") == fid);
                    if (k == null) break;
                    var name = k.Str("label").Trim();
                    _bar.Children.Add(BarText("› " + (name == "" ? "폴더" : name), true));
                    c = k;
                }
            }
        }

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

        // ---------- 화면 구성 ----------
        // 폴더(특히 자동 폴더)는 칸이 넘치면 화면을 나눠 오른쪽 아래 두 칸이 이전·다음
        int _sub, _subPages = 1;
        List<(int pos, JsonObject key)> _items = new();
        string _autoSig;
        int Cols => Math.Clamp(_dev?.Int("cols", 5) ?? 5, 1, 12);
        int Rows => Math.Clamp(_dev?.Int("rows", 3) ?? 3, 1, 12);
        internal const int CellBack = -1, CellPrev = -2, CellNext = -3;

        void BuildView()
        {
            BuildItems();
            SetBg(_bgImage, BgNow());
            _bgImage.Opacity = Op("bg");
        }

        void BuildItems()
        {
            _items.Clear();
            var c = Container(_cfg);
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
                // 고정 키: 페이지의 빈 칸에만
                if (!InFolder && Profile(_cfg)["pinned"] is JsonObject pin)
                    foreach (var kv in pin)
                        if (int.TryParse(kv.Key, out var pp) && kv.Value is JsonObject pk && !_items.Any(x => x.pos == pp))
                            _items.Add((pp, pk));
            }
        }

        /// 배경: 프로필이 '하나로'(bgMode=one)면 모든 장 같은 배경(넘겨도 가만히), 아니면 페이지마다 (폴더는 없음)
        bool BgFixed => Profile(_cfg).Str("bgMode") == "one";
        string BgNow() => BgFixed ? Profile(_cfg).Str("background") : InFolder ? "" : PageOf(_cfg)?.Str("background") ?? "";

        // 배경 그림은 한 번만 읽어 둠 (장을 넘길 때마다 다시 읽지 않게)
        static readonly Dictionary<string, (DateTime at, ImageSource img)> _bgFiles = new();
        internal static ImageSource LoadBg(string bg)
        {
            var f = Paths.IconFile(bg);
            if (f == null) return null;
            try
            {
                var at = File.GetLastWriteTimeUtc(f);
                if (_bgFiles.TryGetValue(f, out var hit) && hit.at == at) return hit.img;
                var bi = new System.Windows.Media.Imaging.BitmapImage();
                bi.BeginInit();
                bi.CacheOption = System.Windows.Media.Imaging.BitmapCacheOption.OnLoad;
                bi.UriSource = new Uri(f);
                bi.EndInit();
                bi.Freeze();
                if (_bgFiles.Count > 12) _bgFiles.Clear();
                _bgFiles[f] = (at, bi);
                return bi;
            }
            catch { return null; }
        }
        static void SetBg(Image im, string bg)
        {
            var src = LoadBg(bg);
            if (!ReferenceEquals(im.Source, src)) im.Source = src;
            im.Visibility = src != null ? Visibility.Visible : Visibility.Collapsed;
        }

        internal static List<int> PageCells(int n, int c, bool folder, ref int k, out int pages)
        {
            int start = folder ? 1 : 0;
            var cells = new List<int>();
            if (n <= c || c < start + 1)
            {
                pages = 1; k = 0;
                for (int i = 0; i < c; i++) cells.Add(folder && i == 0 ? CellBack : i);
                return cells;
            }
            // 폴더가 넘치면 여러 장으로 (위 막대의 ‹ n/N ›, 마우스 휠로 넘김. 이전/다음 칸은 두지 않음)
            int per = c - start;
            pages = (n - start + per - 1) / per;
            k = Math.Clamp(k, 0, pages - 1);
            for (int s = 0; s < c; s++)
            {
                if (folder && s == 0) cells.Add(CellBack);
                else cells.Add(start + k * per + (s - start));
            }
            return cells;
        }

        internal static JsonObject Synthetic(string id, string label, string icon, string color = "#1f1f1f", bool dim = false) => new JsonObject
        {
            ["id"] = id, ["label"] = label, ["icon"] = icon, ["color"] = dim ? "#161616" : color,
            ["iconColor"] = dim ? "#4a4a4a" : "", ["labelColor"] = dim ? "#4a4a4a" : "", ["action"] = new JsonObject { ["type"] = "none" },
        };

        long _wheelAt;
        /// 다음/이전: 폴더 화면이 나뉘어 있으면 그 안에서, 아니면 페이지
        void Flip(int d)
        {
            if (_swiping || _swSettling) return;
            if (_subPages > 1)
            {
                int k = Math.Clamp(_sub + d, 0, _subPages - 1);
                if (k == _sub) return;
                _sub = k;
                BuildBar();
            }
            else if (!InFolder && PageCount > 1)
            {
                int k = Math.Clamp(_pageIdx + d, 0, PageCount - 1);
                if (k == _pageIdx) return;
                _pageIdx = k; BuildBar(); BuildView();
            }
            else return;
            Layout(force: true);
            var tt = new TranslateTransform(d * Math.Max(40, _area.ActualWidth * 0.4), 0);
            _grid.RenderTransform = tt;
            var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
            var fa = new DoubleAnimation(0, TimeSpan.FromMilliseconds(200)) { EasingFunction = ease };
            fa.Completed += (s, e) => { if (!_swiping && !_swSettling) { FollowBlur(false); CacheKeys(false); foreach (var k in _slots.OfType<Key>()) k.UpdateBlur(); } };
            tt.BeginAnimation(TranslateTransform.XProperty, fa);
            CacheKeys(true);
            // 배경은 가만히 있고 키만 미끄러지니 흐림 자리를 매 화면 다시 자름 (안 하면 끝날 때 툭 맞춰짐).
            // 판 전체 투명→불투명 애니메이션은 뺌 (넘길 때마다 불투명도가 다시 들어가는 것처럼 보여서)
            FollowBlur(true, always: true);
        }

        // ---------- 끌어서 넘기기 ----------
        // 옆으로 8px 넘게 먼저 움직이면 시작. 지금 장은 그대로, 옆 장은 실제 키로 만들어 나란히 놓고 같이 움직임
        // (사진을 찍지 않아서 끌기 시작할 때 멈칫하지 않음). 배경이 '하나로'면 배경은 가만히 있고 키만 움직임.
        // 놓았을 때 4분의 1 넘게 끌었거나 빠르게 던지면 넘어가고, 아니면 제자리로. 처음·끝 장에서는 고무줄처럼 조금만.
        Point? _swStart;
        bool _swiping, _swSettling, _swSub, _swHasPrev, _swHasNext;
        int _swCur;
        double _swDist;
        readonly List<FrameworkElement> _swPreviews = new();
        readonly List<Key> _swKeys = new();
        TranslateTransform _swTr;
        readonly List<(double x, long t)> _swHist = new();
        static readonly System.Diagnostics.Stopwatch _clock = System.Diagnostics.Stopwatch.StartNew();

        /// 지금 넘길 수 있는 장: 폴더가 여러 장이면 그 안, 아니면 페이지
        (int total, int cur, bool sub) PagesInfo() =>
            _subPages > 1 ? (_subPages, _sub, true) : !InFolder ? (PageCount, _pageIdx, false) : (1, 0, false);

        void SwDown(object s, MouseButtonEventArgs e)
        {
            if (_swSettling || _swiping || _arrange) return;
            _swStart = e.GetPosition(_area);
        }

        void SwMove(object s, MouseEventArgs e)
        {
            if (_swStart == null || _swSettling || _arrKey != null) return;
            if (e.LeftButton != MouseButtonState.Pressed) { if (_swiping) SwEnd(); else _swStart = null; return; }
            var p = e.GetPosition(_area);
            double dx = p.X - _swStart.Value.X, dy = p.Y - _swStart.Value.Y;
            if (!_swiping)
            {
                if (Math.Abs(dx) < 8 && Math.Abs(dy) < 8) return;
                var info = PagesInfo();
                // 위아래로 먼저 움직였거나(슬라이더 조절) 넘길 장이 없으면 안 함
                if (Math.Abs(dx) < Math.Abs(dy) || info.total < 2 || _slots.OfType<Key>().Any(k => k.Sliding)) { _swStart = null; return; }
                SwBegin(info.cur, info.total, info.sub);
                _swStart = new Point(p.X, p.Y);   // 잠긴 지점부터 따라가야 툭 튀지 않음
                dx = 0;
            }
            e.Handled = true;
            if ((dx > 0 && !_swHasPrev) || (dx < 0 && !_swHasNext)) dx *= 0.3;   // 끝 장: 고무줄
            _swTr.X = dx;
            _swHist.Add((p.X, _clock.ElapsedMilliseconds));
            if (_swHist.Count > 8) _swHist.RemoveAt(0);
        }

        void SwBegin(int cur, int total, bool sub)
        {
            foreach (var k in _slots.OfType<Key>()) k.CancelPress();
            _swCur = cur; _swSub = sub;
            _grid.BeginAnimation(OpacityProperty, null);
            double W = _area.ActualWidth, H = _area.ActualHeight;
            _swDist = W;
            _swTr = new TranslateTransform();
            _swHasPrev = cur > 0; _swHasNext = cur < total - 1;
            if (_swHasPrev) SwAddPreview(cur - 1, -W, W, H);
            if (_swHasNext) SwAddPreview(cur + 1, W, W, H);
            _grid.RenderTransform = _swTr;
            if (!BgFixed) _bgImage.RenderTransform = _swTr;   // 페이지마다 배경: 배경도 같이 넘어감
            CacheKeys(true);
            FollowBlur(true);
            _swHist.Clear();
            _swiping = true;
            _area.CaptureMouse();
        }

        /// i번째 장을 실제 키로 만들어 x만큼 옆에 둠 (누를 수는 없음)
        void SwAddPreview(int i, double x, double W, double H)
        {
            int savePage = _pageIdx, saveSub = _sub, saveSubPages = _subPages;
            var saveItems = _items; var saveSig = _autoSig;
            try
            {
                if (_swSub) _sub = i;
                else { _pageIdx = i; _items = new(); BuildItems(); }
                var (size, gap) = Metrics(W, H);
                int n = _items.Count == 0 ? 0 : _items.Max(t => t.pos) + 1;
                int k = _sub;
                var cells = PageCells(n, Cols * Rows, InFolder, ref k, out var pages);
                _sub = k; _subPages = pages;
                var slots = MakeSlots(cells);
                var host = new Grid { IsHitTestVisible = false, RenderTransform = new TransformGroup { Children = { new TranslateTransform(x, 0), _swTr } } };
                Image bgi = null;
                if (!BgFixed)
                {
                    // 페이지마다 배경: 그 장의 배경을 같이 (없으면 빈 그림 → 흐림 버튼도 배경 없이)
                    bgi = new Image { Stretch = Stretch.UniformToFill, IsHitTestVisible = false };
                    SetBg(bgi, BgNow());
                    bgi.Opacity = Op("bg");
                    host.Children.Add(bgi);
                }
                foreach (var key in slots.OfType<Key>()) { key.BgRef = bgi; _swKeys.Add(key); }
                var g = new Grid { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Top };
                FillGrid(g, slots, size, gap);
                host.Children.Add(g);
                _area.Children.Add(host);
                _swPreviews.Add(host);
            }
            finally
            {
                _pageIdx = savePage; _sub = saveSub; _subPages = saveSubPages; _items = saveItems; _autoSig = saveSig;
            }
        }

        /// 움직이는 동안 키를 한 번 그린 그림으로 들고 다님 (그림자를 매 화면 다시 그리면 초당 30장 정도로 떨어짐)
        void CacheKeys(bool on)
        {
            foreach (var k in _slots.OfType<Key>().Concat(_swKeys))
                k.CacheMode = on ? new BitmapCache() : null;
        }

        /// 배경이 '하나로'일 때: 키가 움직이는 동안 흐림 버튼이 자기 자리 배경을 매 화면 다시 잘라 씀
        EventHandler _blurFollow;
        void FollowBlur(bool on, bool always = false)
        {
            if (_blurFollow != null) { CompositionTarget.Rendering -= _blurFollow; _blurFollow = null; }
            if (!on || !(BgFixed || always) || _bgImage.Source == null) return;
            var keys = _slots.OfType<Key>().Concat(_swKeys).Where(k => k.HasBlur).ToList();
            if (keys.Count == 0) return;
            _blurFollow = (s, e) => { foreach (var k in keys) k.UpdateBlur(); };
            CompositionTarget.Rendering += _blurFollow;
        }

        void SwEnd()
        {
            _swStart = null;
            if (!_swiping) return;
            _swiping = false; _swSettling = true;
            if (_area.IsMouseCaptured) _area.ReleaseMouseCapture();
            // 마지막 0.1초 동안의 속도 (px/ms)
            double v = 0;
            if (_swHist.Count >= 2)
            {
                var b = _swHist[^1];
                var a = _swHist.FirstOrDefault(h => b.t - h.t <= 100);
                if (b.t > a.t) v = (b.x - a.x) / (b.t - a.t);
            }
            double x = _swTr.X;
            int dir = 0;
            if ((x < -_swDist * 0.25 || v < -0.45) && _swHasNext) dir = 1;
            else if ((x > _swDist * 0.25 || v > 0.45) && _swHasPrev) dir = -1;
            var anim = new DoubleAnimation(dir == 0 ? 0 : -dir * _swDist, TimeSpan.FromMilliseconds(240)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } };
            anim.Completed += (s, e) => SwFinish(dir);
            _swTr.BeginAnimation(TranslateTransform.XProperty, anim);
        }

        void SwFinish(int dir)
        {
            FollowBlur(false);
            CacheKeys(false);
            if (dir != 0)
            {
                if (_swSub) _sub = _swCur + dir;
                else { _pageIdx = _swCur + dir; BuildView(); }
                BuildBar();
                Layout(force: true);
            }
            _grid.RenderTransform = Transform.Identity;
            _bgImage.RenderTransform = Transform.Identity;
            foreach (var p in _swPreviews) _area.Children.Remove(p);
            _swPreviews.Clear(); _swKeys.Clear();
            _swSettling = false;
        }

        double Chrome => BarH + _area.Margin.Top + _frame.BorderThickness.Top + _frame.BorderThickness.Bottom;
        double SideChrome => _frame.BorderThickness.Left + _frame.BorderThickness.Right;
        double WidthFor(double keySize) => SideChrome + Cols * keySize + (Cols + 1) * GapFor(keySize);

        void OnState()
        {
            if (_frozen) { _pendState = true; return; }
            if (_cfg == null) return;
            var active = State.Current["active"].Str(DeviceId);
            if (active != "" && active != _activeSeen) { Rebuild(); return; }   // 스마트 프로필 등으로 프로필이 바뀜
            if (_autoSig != null)
            {
                var c = Container(_cfg);
                var sig = (State.Current["dyn"]?[c.Str("id")]?.ToJsonString() ?? "") + "|" + Cols;
                if (sig != _autoSig) { BuildView(); Layout(force: true); return; }
            }
            foreach (var k in _slots.OfType<Key>()) k.RefreshState();
        }

        double HeightFor(double windowWidth)
        {
            if (_dev == null) return Height;
            double w = Math.Max(0, windowWidth - SideChrome);
            double size = Math.Max(24, w / (Cols + (Cols + 1) * GapRatio));
            return Chrome + Rows * size + (Rows + 1) * size * GapRatio;   // 위·아래 간격 같게
        }

        void FitHeight()
        {
            if (!IsLoaded || WindowState != WindowState.Normal) return;
            MinWidth = SideChrome + Cols * 24 + (Cols + 1) * GapFor(24);
            var h = HeightFor(ActualWidth);
            if (Math.Abs(h - ActualHeight) > 0.5) Height = h;
        }

        (double size, double gap) Metrics(double W, double H)
        {
            int cols = Cols, rows = Rows;
            double size = Math.Floor(Math.Max(24, Math.Min(W / (cols + (cols + 1) * GapRatio), H / (rows + (rows + 1) * GapRatio))));
            return (size, GapFor(size));
        }

        /// 칸 목록 → 키·빈 칸 (지금 _items, _sub 기준)
        List<FrameworkElement> MakeSlots(List<int> cells)
        {
            bool hideEmpty = Vsd.Bool("hideEmpty");
            var slots = new List<FrameworkElement>();
            foreach (var cell in cells)
            {
                if (cell == CellBack) slots.Add(new Key(this, Synthetic("__back", "뒤로", "arrow-left"), -1));
                else if (cell == CellPrev) slots.Add(new Key(this, Synthetic("__prev", "이전", "arrow-left", dim: _sub <= 0), -1));
                else if (cell == CellNext) slots.Add(new Key(this, Synthetic("__next", $"다음 {_sub + 1}/{_subPages}", "arrow-right", dim: _sub >= _subPages - 1), -1));
                else
                {
                    var it = _items.FirstOrDefault(x => x.pos == cell);
                    slots.Add(it.key != null ? new Key(this, it.key, cell) : new EmptySlot(this, cell, hideEmpty));
                }
            }
            return slots;
        }

        /// 있는 버튼 그대로 칸 크기·간격만 바꿈
        bool _relayout;
        void ResizeGrid(double size, double gap)
        {
            _relayout = true;
            Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(() =>
            {
                _relayout = false;
                foreach (var k in _slots.OfType<Key>()) k.UpdateBlur();   // 자리가 거의 그대로면 만들어 둔 그림을 그대로 씀
            }));
            int cols = Cols, rows = Rows;
            _grid.Margin = new Thickness(gap, gap, gap, gap);
            for (int c = 0; c < _grid.ColumnDefinitions.Count; c++) _grid.ColumnDefinitions[c].Width = new GridLength(size + (c < cols - 1 ? gap : 0));
            for (int r = 0; r < _grid.RowDefinitions.Count; r++) _grid.RowDefinitions[r].Height = new GridLength(size + (r < rows - 1 ? gap : 0));
            foreach (var el in _slots)
            {
                if (el is Key k) k.SetSize(size);
                if (el is EmptySlot es) es.SetSize(size);
                el.Width = size; el.Height = size;
            }
        }

        void FillGrid(Grid g, List<FrameworkElement> slots, double size, double gap)
        {
            int cols = Cols, rows = Rows;
            g.Margin = new Thickness(gap, gap, gap, gap);
            g.Children.Clear();
            g.RowDefinitions.Clear();
            g.ColumnDefinitions.Clear();
            for (int c = 0; c < cols; c++) g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(size + (c < cols - 1 ? gap : 0)) });
            for (int r = 0; r < rows; r++) g.RowDefinitions.Add(new RowDefinition { Height = new GridLength(size + (r < rows - 1 ? gap : 0)) });
            for (int i = 0; i < cols * rows && i < slots.Count; i++)
            {
                var el = slots[i];
                if (el is Key k) k.SetSize(size);
                if (el is EmptySlot es) es.SetSize(size);
                el.Width = size; el.Height = size;
                el.HorizontalAlignment = HorizontalAlignment.Left; el.VerticalAlignment = VerticalAlignment.Top;
                Grid.SetColumn(el, i % cols); Grid.SetRow(el, i / cols);
                g.Children.Add(el);
            }
        }

        string _layoutSig;
        ResizeGhost _ghost; RECT _ghostRc;   // 창 크기 끄는 동안 위에 띄우는 사진 창 / 놓을 때 옮길 크기·위치
        bool _sizing, _scaled; double _builtSize;   // 창 크기 끄는 중 / 버튼을 늘려 보이는 중 / 버튼을 마지막으로 만든 크기
        Image _snap; Visibility _snapBgVis;
        /// 지금 버튼판(배경+버튼)을 사진으로 찍어서 그 자리에 깔고, 진짜는 숨김
        void TakeSnap()
        {
            double w = _area.ActualWidth, h = _area.ActualHeight;
            if (w < 4 || h < 4) return;
            var dpi = VisualTreeHelper.GetDpi(this);
            var dv = new DrawingVisual();
            using (var dc = dv.RenderOpen()) dc.DrawRectangle(new VisualBrush(_area) { Stretch = Stretch.None, AlignmentX = AlignmentX.Left, AlignmentY = AlignmentY.Top }, null, new Rect(0, 0, w, h));
            var rtb = new System.Windows.Media.Imaging.RenderTargetBitmap((int)Math.Ceiling(w * dpi.DpiScaleX), (int)Math.Ceiling(h * dpi.DpiScaleY), 96 * dpi.DpiScaleX, 96 * dpi.DpiScaleY, PixelFormats.Pbgra32);
            rtb.Render(dv); rtb.Freeze();
            _snap = new Image { Source = rtb, Stretch = Stretch.Fill, IsHitTestVisible = false };
            RenderOptions.SetBitmapScalingMode(_snap, BitmapScalingMode.Linear);
            _snapBgVis = _bgImage.Visibility;
            _area.Children.Add(_snap);
            _grid.Visibility = Visibility.Hidden;
            _bgImage.Visibility = Visibility.Hidden;
        }
        void DropSnap()
        {
            if (_snap == null) return;
            _area.Children.Remove(_snap); _snap = null;
            _grid.Visibility = Visibility.Visible;
            _bgImage.Visibility = _snapBgVis;
        }
        void Layout(bool force = false, bool sizeOnly = false) { long t0 = System.Diagnostics.Stopwatch.GetTimestamp(); LayoutCore(force, sizeOnly); Slow("배치", t0); }
        /// sizeOnly: 창 크기만 바뀐 경우(칸 수·페이지 그대로) 버튼을 새로 만들지 않고 있는 버튼의 크기·자리만 바꿈 (훨씬 빠름)
        void LayoutCore(bool force, bool sizeOnly = false)
        {
            if (_cfg == null || _dev == null || WindowState == WindowState.Minimized) return;
            double W = _area.ActualWidth, H = _area.ActualHeight;
            if (W <= 0 || H <= 0) return;
            int cols = Cols, rows = Rows;
            var (size, gap) = Metrics(W, H);
            _step = size + gap;
            var sig = $"{cols}|{rows}|{size}|{gap}|{_sub}";
            if (!force && sig == _layoutSig) return;
            // 창 크기를 끄는 동안: 끌기 시작할 때 버튼판을 사진 한 장으로 찍어 두고 그 사진만 늘림 (버튼 36개를 매번 다시 그리면 늦고 떨림).
            // 창 비율은 버튼 칸에 맞춰 고정되므로 사진을 늘려도 놓았을 때 모습과 거의 같음. 놓으면 진짜 버튼으로 다시 만듦
            if (_sizing && !force && _builtSize > 0 && _layoutSig != null && _layoutSig.StartsWith($"{cols}|{rows}|") && _layoutSig.EndsWith($"|{_sub}"))
            {
                if (_snap == null) TakeSnap();
                _scaled = true;
                return;
            }
            bool sameShape = _layoutSig != null && _layoutSig.StartsWith($"{cols}|{rows}|") && _layoutSig.EndsWith($"|{_sub}") && _slots.Count > 0;
            _scaled = false;
            _builtSize = size;
            _layoutSig = sig;
            if ((sizeOnly || !force) && sameShape) { ResizeGrid(size, gap); return; }   // 창 크기만 바뀜 (내용이 바뀌면 force로 불림)

            int n = _items.Count == 0 ? 0 : _items.Max(x => x.pos) + 1;
            int oldSub = _sub, oldPages = _subPages;
            var cells = PageCells(n, cols * rows, InFolder, ref _sub, out _subPages);
            if (InFolder && (oldSub != _sub || oldPages != _subPages)) BuildBar();
            _slots.Clear();
            _slots.AddRange(MakeSlots(cells));
            FillGrid(_grid, _slots, size, gap);
            _animOn = null; UpdateAnim();   // 새로 만든 GIF도 지금 상태(덮임·숨김)대로
            ApplyWiggle();
            HideCarrySource();
        }

        // ---------- 꾹 눌러서 옮기기 (아이폰 홈 화면처럼) ----------
        bool _arrange;
        Key _arrKey;
        Point _arrFrom;
        int _arrTo = -1;          // 지금 들고 있는 키가 들어갈 칸 (-1 = 없음)
        bool _arrToEmpty;         // 그 칸이 빈 칸이면 다른 키는 안 움직임
        bool _arrDropping;        // 놓는 애니메이션 중
        double _step;             // 칸 하나 + 간격 (Layout에서 정함)
        Border _lockBtn;
        internal bool Arranging => _arrange;
        Key ArrKey => _arrKey;
        bool LayoutLocked => _dev?.Bool("layoutLocked") ?? false;

        /// 옮길 수 있는 키: 이 페이지(폴더)에 실제로 있는 키. 고정 키·뒤로/이전/다음·자동 폴더 안은 안 됨
        bool Movable(Key k)
        {
            if (k.Pos < 0) return false;
            var c = Container(_cfg);
            if (InFolder && c.Str("auto") != "") return true;   // 자동 폴더(멀티뷰 등) 안: 그 폴더 안에서 자리만 바꿈
            if (k.Data.Str("id").StartsWith("__")) return false;
            var id = k.Data.Str("id");
            return Model.Keys(c).Any(x => x.key.Str("id") == id);
        }
        bool CanArrange(Key k) => !_arrange && !LayoutLocked && Movable(k);

        internal void EnterArrange()
        {
            if (_arrange) return;
            _arrange = true;
            foreach (var k in _slots.OfType<Key>()) k.CancelPress();
            BuildBar();
            ApplyWiggle();
        }
        internal void ExitArrangePublic() => ExitArrange();
        void ExitArrange()
        {
            if (!_arrange) return;
            if (_carry != null) { _arrTo = -1; CarryDrop(); }
            if (_arrKey != null) DragEnd(false);
            _arrange = false;
            BuildBar();
            ApplyWiggle();
        }

        const double ArrScale = 0.9;   // 옮기기 중 버튼 크기 (커서 아래 버튼만 원래 크기)

        /// 옮기기 중: 모든 버튼이 조금 작아짐(+ 자리 비켜 주기 이동). 끝나면 원래대로
        void ApplyWiggle(Key only = null)
        {
            if (only == null)
                foreach (var slot in _slots.OfType<EmptySlot>()) slot.ShowGuide(_arrange);
            foreach (var k in _slots.OfType<Key>())
            {
                if (k == _arrKey || (only != null && k != only)) continue;
                if (_arrange)
                {
                    var sc = new ScaleTransform(1, 1);
                    var tg = new TransformGroup();
                    tg.Children.Add(sc);
                    tg.Children.Add(new TranslateTransform());
                    k.RenderTransformOrigin = new Point(0.5, 0.5);
                    k.RenderTransform = tg;
                    ScaleTo(k, k.IsMouseOver ? 1 : ArrScale);
                }
                else k.RenderTransform = Transform.Identity;
            }
        }

        static void ScaleTo(UIElement k, double v)
        {
            if (k.RenderTransform is not TransformGroup g || g.Children.Count != 2 || g.Children[0] is not ScaleTransform sc) return;
            var a = new DoubleAnimation(v, TimeSpan.FromMilliseconds(150)) { EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseOut } };
            sc.BeginAnimation(ScaleTransform.ScaleXProperty, a);
            sc.BeginAnimation(ScaleTransform.ScaleYProperty, a);
        }

        /// 옮기기 중 커서가 올라간 버튼만 원래 크기로
        internal void ArrHover(UIElement k, bool over)
        {
            if (!_arrange || _arrKey != null || k == _arrKey) return;
            ScaleTo(k, over ? 1 : ArrScale);
        }

        static TranslateTransform ShiftOf(UIElement k) =>
            k.RenderTransform is TransformGroup g && g.Children.Count == 2 && g.Children[1] is TranslateTransform t ? t : null;

        static int PosOf(UIElement el) => el is Key k ? k.Pos : el is EmptySlot e ? e.Pos : -1;
        int SlotIndex(int pos) => pos < 0 ? -1 : _slots.FindIndex(el => PosOf(el) == pos);
        Vector CellOffset(int fromIdx, int toIdx) =>
            new Vector((toIdx % Cols - fromIdx % Cols) * _step, (toIdx / Cols - fromIdx / Cols) * _step);

        void StartDrag(Key k)
        {
            _srcAuto = InFolder && Container(_cfg).Str("auto") != "";
            _arrKey = k;
            _arrTo = -1;
            _arrFrom = Mouse.GetPosition(_grid);
            Panel.SetZIndex(k, 100);
            k.RenderTransformOrigin = new Point(0.5, 0.5);
            var tg = new TransformGroup();
            tg.Children.Add(new ScaleTransform(1, 1));
            tg.Children.Add(new TranslateTransform());
            k.RenderTransform = tg;
            k.Opacity = 0.92;
            k.CaptureMouse();
        }

        internal void DragMove(MouseEventArgs e)
        {
            if (_arrKey == null || _arrDropping) return;
            DwellCheck(e.GetPosition(_area));
            if (_arrKey == null) return;   // 넘어가면서 들고 다니기로 바뀜
            var p = e.GetPosition(_grid);
            if (_arrKey.RenderTransform is TransformGroup tg && tg.Children[1] is TranslateTransform tt) { tt.X = p.X - _arrFrom.X; tt.Y = p.Y - _arrFrom.Y; }
            // 마우스가 있는 칸 (원래 칸 배치 기준이라 비켜 준 키 때문에 흔들리지 않음). 칸 사이 틈이면 그대로
            if (_step <= 0 || p.X < 0 || p.Y < 0) return;
            int col = (int)(p.X / _step), row = (int)(p.Y / _step);
            if (col >= Cols || p.X - col * _step > _arrKey.Width || p.Y - row * _step > _arrKey.Height) return;
            int idx = row * Cols + col;
            if (idx < 0 || idx >= _slots.Count) return;
            var el = _slots[idx];
            int to;
            if (el == _arrKey) to = _arrKey.Pos;
            else if (el is EmptySlot es) to = es.Pos;
            else if (el is Key ok && Movable(ok)) to = ok.Pos;
            else return;   // 고정 키·이전/다음 칸 위
            if (to == _arrTo) return;
            _arrTo = to;
            _arrToEmpty = el is EmptySlot;
            Reflow();
        }

        /// 들고 있는 키가 들어갈 자리를 비워 주도록 사이에 있는 키들을 한 칸씩 밀어 줌 (부드럽게)
        void Reflow()
        {
            int from = _arrKey.Pos, to = _arrTo;
            var ease = new QuadraticEase { EasingMode = EasingMode.EaseOut };
            foreach (var k in _slots.OfType<Key>())
            {
                if (k == _arrKey) continue;
                var t = ShiftOf(k);
                if (t == null) continue;
                int np = NewPos(k.Pos, from, to, _arrToEmpty);
                var off = new Vector();
                if (np != k.Pos)
                {
                    int a = SlotIndex(k.Pos), b = SlotIndex(np);
                    if (a >= 0 && b >= 0) off = CellOffset(a, b);
                }
                var dur = TimeSpan.FromMilliseconds(220);
                t.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(off.X, dur) { EasingFunction = ease });
                t.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(off.Y, dur) { EasingFunction = ease });
            }
        }

        /// from 칸의 키를 to 칸에 넣을 때 pos 칸의 키가 갈 자리. 빈 칸에 넣으면 아무도 안 움직임
        internal static int NewPos(int pos, int from, int to, bool toEmpty)
        {
            if (to < 0 || to == from || toEmpty) return pos;
            if (from < to && pos > from && pos <= to) return pos - 1;
            if (from > to && pos >= to && pos < from) return pos + 1;
            return pos;
        }

        internal void DragEnd(bool drop = true)
        {
            StopDwell();
            var k = _arrKey;
            if (k == null || _arrDropping) return;
            if (k.IsMouseCaptured) k.ReleaseMouseCapture();
            int from = k.Pos, to = _arrTo;
            bool toEmpty = _arrToEmpty;
            if (!drop || to < 0 || to == from)
            {
                _arrTo = -1;
                if (drop && to == from) Reflow();   // 다른 키들 제자리로
                _arrKey = null;
                k.Opacity = 1;
                Panel.SetZIndex(k, 0);
                ApplyWiggle(k);   // 이 키만 다시 흔들기 (다른 키는 제자리로 돌아가는 애니메이션 중)
                return;
            }
            // 놓은 칸으로 쏙 들어가는 애니메이션 뒤에 저장
            int a = SlotIndex(from), b = SlotIndex(to);
            var off = a >= 0 && b >= 0 ? CellOffset(a, b) : new Vector();
            var dur = TimeSpan.FromMilliseconds(150);
            var ease = new QuadraticEase { EasingMode = EasingMode.EaseOut };
            _arrDropping = true;
            void Commit()
            {
                _arrDropping = false;
                _arrKey = null;
                _arrTo = -1;
                try
                {
                    var mid = k.Data.Str("id");
                    Store.I.Mutate(cfg => ReorderIn(Container(cfg), from, to, toEmpty, mid));
                }
                catch (Exception e) { Toast(e.Message, true); k.Opacity = 1; Panel.SetZIndex(k, 0); ApplyWiggle(); }
            }
            if (k.RenderTransform is TransformGroup tg && tg.Children.Count == 2 && tg.Children[0] is ScaleTransform sc && tg.Children[1] is TranslateTransform tt)
            {
                sc.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(1, dur) { EasingFunction = ease });
                sc.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(1, dur) { EasingFunction = ease });
                tt.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(off.Y, dur) { EasingFunction = ease });
                var ax = new DoubleAnimation(off.X, dur) { EasingFunction = ease };
                ax.Completed += (s, e) => Commit();
                tt.BeginAnimation(TranslateTransform.XProperty, ax);
            }
            else Commit();
        }


        // ---------- 들고 다른 페이지·폴더로 ----------
        // 끄는 중에 왼쪽·오른쪽 끝이나 뒤로·이전·다음 칸에 잠깐 대고 있거나 휠을 돌리면 그쪽으로 넘어감.
        // 넘어가는 순간 키는 화면에서 사라지므로, 그때부터는 키 그림(유령)을 들고 다님.
        sealed class Carry { public int Page; public List<string> Folders; public int From; public string Id; public Image Ghost; public Point Grab; }
        Carry _carry;
        bool _srcAuto;            // 자동 폴더(멀티뷰 등) 안에서 든 키: 그 폴더 밖으로는 못 나감
        Canvas _carryLayer;
        Border _dwellMark;
        DispatcherTimer _dwellTimer;
        string _dwellKind;
        Action _dwellRun;

        void InitCarry()
        {
            _carryLayer = new Canvas { IsHitTestVisible = false };
            _area.Children.Add(_carryLayer);
            _dwellMark = new Border { BorderBrush = Accent, Background = Brushes.Transparent, CornerRadius = new CornerRadius(6), Visibility = Visibility.Collapsed, IsHitTestVisible = false };
            _carryLayer.Children.Add(_dwellMark);
            _dwellTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(600) };
            _dwellTimer.Tick += (s, e) =>
            {
                _dwellTimer.Stop();
                var run = _dwellRun; var kind = _dwellKind;
                _dwellKind = null; _dwellRun = null; ShowDwell(null, null);
                run?.Invoke();
                // 끝에 계속 대고 있으면 또 넘어감
                if ((kind == "L" || kind == "R") && (_carry != null || _arrKey != null)) DwellCheck(Mouse.GetPosition(_area));
            };
            _area.PreviewMouseMove += (s, e) => { if (_carry != null) { e.Handled = true; CarryMove(e.GetPosition(_area)); } };
            _area.PreviewMouseLeftButtonUp += (s, e) => { if (_carry != null) { e.Handled = true; CarryDrop(); } };
            _area.LostMouseCapture += (s, e) => { if (_carry != null && !_carryClosing) CarryDrop(); };
        }
        bool _carryClosing;

        bool SameCtx(Carry c) => c.Page == _pageIdx && c.Folders.SequenceEqual(_folders);

        JsonObject ContainerAt(JsonObject cfg, int page, List<string> folders)
        {
            var pages = Profile(cfg)?.Objs("pages").ToList();
            if (pages == null || page < 0 || page >= pages.Count) return null;
            JsonObject c = pages[page];
            foreach (var fid in folders)
            {
                var next = Model.Keys(c).Select(x => x.key).FirstOrDefault(k => k.Str("id") == fid);
                if (next == null) return null;
                c = next;
            }
            return c;
        }

        /// 끄는 중이던 키를 그림으로 바꿔 들기
        void BeginCarry()
        {
            if (_carry != null) return;
            var k = _arrKey;
            if (k == null) return;
            var grab = Mouse.GetPosition(k);
            double w = Math.Max(1, k.ActualWidth), h = Math.Max(1, k.ActualHeight);
            var rt = k.RenderTransform; var op = k.Opacity;
            k.RenderTransform = Transform.Identity; k.Opacity = 1;
            var dpi = VisualTreeHelper.GetDpi(this);
            var rtb = new System.Windows.Media.Imaging.RenderTargetBitmap(Math.Max(1, (int)Math.Ceiling(w * dpi.DpiScaleX)), Math.Max(1, (int)Math.Ceiling(h * dpi.DpiScaleY)), 96 * dpi.DpiScaleX, 96 * dpi.DpiScaleY, PixelFormats.Pbgra32);
            var dv = new DrawingVisual();
            using (var dc = dv.RenderOpen()) dc.DrawRectangle(new VisualBrush(k) { Stretch = Stretch.None }, null, new Rect(0, 0, w, h));
            rtb.Render(dv);
            rtb.Freeze();
            k.RenderTransform = rt; k.Opacity = op;
            var img = new Image { Source = rtb, Width = w, Height = h, Opacity = 0.92, IsHitTestVisible = false };
            _carryLayer.Children.Add(img);
            _carry = new Carry { Page = _pageIdx, Folders = _folders.ToList(), From = k.Pos, Id = k.Data.Str("id"), Ghost = img, Grab = grab };
            PlaceGhost(Mouse.GetPosition(_area));
            if (k.IsMouseCaptured) k.ReleaseMouseCapture();
            _arrKey = null;
            _arrTo = -1;
            _area.CaptureMouse();
        }

        void PlaceGhost(Point pa)
        {
            if (_carry == null) return;
            Canvas.SetLeft(_carry.Ghost, pa.X - _carry.Grab.X);
            Canvas.SetTop(_carry.Ghost, pa.Y - _carry.Grab.Y);
        }

        /// 들고 있는 채로 넘기기 (d: +1 다음, -1 이전)
        void CarryFlip(int d)
        {
            if (_arrKey == null && _carry == null) return;
            int p0 = _pageIdx, s0 = _sub;
            // 자동 폴더 안이면 폴더 안의 장만, 아니면 페이지도
            if (_srcAuto && !(_subPages > 1)) return;
            BeginCarry();
            Flip(d);
            if (p0 != _pageIdx || s0 != _sub) AfterCarryNav();
        }
        void CarryBack()
        {
            if (_srcAuto || !InFolder) return;
            BeginCarry();
            _folders.RemoveAt(_folders.Count - 1); _sub = 0;
            Rebuild();
            AfterCarryNav();
        }
        void AfterCarryNav()
        {
            _arrTo = -1;
            HideCarrySource();
        }
        /// 원래 자리(같은 화면으로 돌아왔을 때)의 키는 안 보이게
        void HideCarrySource()
        {
            if (_carry == null || !SameCtx(_carry)) return;
            foreach (var k in _slots.OfType<Key>()) if (k.Pos == _carry.From && k.Data.Str("id") == _carry.Id) k.Opacity = 0;
        }

        Key NavAt(Point pg)
        {
            if (_step <= 0 || pg.X < 0 || pg.Y < 0) return null;
            int col = (int)(pg.X / _step), row = (int)(pg.Y / _step);
            if (col >= Cols) return null;
            int idx = row * Cols + col;
            if (idx < 0 || idx >= _slots.Count) return null;
            return _slots[idx] is Key k && k.Pos < 0 ? k : null;
        }

        /// 끝·뒤로·이전·다음 위에 잠깐 대고 있는지
        void DwellCheck(Point pa)
        {
            string kind = null; Action run = null; Key nav = NavAt(_area.TranslatePoint(pa, _grid));
            if (nav != null)
            {
                var id = nav.Data.Str("id");
                if (id == "__back" && !_srcAuto) { kind = "back"; run = CarryBack; }
                else if (id == "__next") { kind = "next"; run = () => CarryFlip(1); }
                else if (id == "__prev") { kind = "prev"; run = () => CarryFlip(-1); }
                else nav = null;
            }
            double W = _area.ActualWidth, edge = Math.Clamp(W * 0.07, 14, 36);
            if (kind == null && pa.X < edge) { kind = "L"; run = () => CarryFlip(-1); }
            else if (kind == null && pa.X > W - edge) { kind = "R"; run = () => CarryFlip(1); }
            if (kind == _dwellKind) return;
            _dwellTimer.Stop();
            _dwellKind = kind; _dwellRun = run;
            ShowDwell(kind, nav);
            if (kind != null) _dwellTimer.Start();
        }
        void StopDwell() { _dwellTimer?.Stop(); _dwellKind = null; _dwellRun = null; ShowDwell(null, null); }

        void ShowDwell(string kind, Key nav)
        {
            if (_dwellMark == null) return;
            _dwellMark.BeginAnimation(OpacityProperty, null);
            if (kind == null) { _dwellMark.Visibility = Visibility.Collapsed; return; }
            double W = _area.ActualWidth, H = _area.ActualHeight;
            if (kind == "L" || kind == "R")
            {
                _dwellMark.BorderThickness = new Thickness(0); _dwellMark.Background = Accent;
                _dwellMark.Width = 4; _dwellMark.Height = H;
                Canvas.SetLeft(_dwellMark, kind == "L" ? 0 : W - 4); Canvas.SetTop(_dwellMark, 0);
            }
            else if (nav != null)
            {
                var p = nav.TranslatePoint(new Point(0, 0), _area);
                _dwellMark.BorderThickness = new Thickness(2); _dwellMark.Background = Brushes.Transparent;
                _dwellMark.Width = nav.ActualWidth + 6; _dwellMark.Height = nav.ActualHeight + 6;
                Canvas.SetLeft(_dwellMark, p.X - 3); Canvas.SetTop(_dwellMark, p.Y - 3);
            }
            _dwellMark.Visibility = Visibility.Visible;
            _dwellMark.BeginAnimation(OpacityProperty, new DoubleAnimation(0.35, 1, TimeSpan.FromMilliseconds(300)) { AutoReverse = true, RepeatBehavior = RepeatBehavior.Forever });
        }

        /// 다른 화면에 놓을 때: 놓은 칸부터 다음 빈 칸까지 한 칸씩 밀림 (빈 칸이 없으면 null → 맞바꿈)
        List<int> Chain(int to)
        {
            var ps = _slots.Select(PosOf).Where(p => p >= 0).OrderBy(p => p).ToList();
            int i = ps.IndexOf(to);
            if (i < 0) return null;
            for (int j = i + 1; j < ps.Count; j++) if (_slots[SlotIndex(ps[j])] is EmptySlot) return ps.GetRange(i, j - i + 1);
            return null;
        }

        void CarryMove(Point pa)
        {
            PlaceGhost(pa);
            DwellCheck(pa);
            var p = _area.TranslatePoint(pa, _grid);
            if (_step <= 0 || p.X < 0 || p.Y < 0) return;
            int col = (int)(p.X / _step), row = (int)(p.Y / _step);
            if (col >= Cols || p.X - col * _step > _step * 0.9 || p.Y - row * _step > _step * 0.9) return;
            int idx = row * Cols + col;
            if (idx < 0 || idx >= _slots.Count) return;
            var el = _slots[idx];
            bool same = SameCtx(_carry);
            int to; bool empty;
            if (el is EmptySlot es) { to = es.Pos; empty = true; }
            else if (el is Key k && k.Pos >= 0 && same && k.Data.Str("id") == _carry.Id) { to = k.Pos; empty = false; }
            else if (el is Key k2 && k2.Pos >= 0 && Movable(k2)) { to = k2.Pos; empty = false; }
            else return;
            if (to == _arrTo) return;
            _arrTo = to; _arrToEmpty = empty;
            CarryReflow();
        }

        void CarryReflow()
        {
            bool same = SameCtx(_carry);
            int from = _carry.From, to = _arrTo;
            var ch = same || to < 0 || _arrToEmpty ? null : Chain(to);
            var ease = new QuadraticEase { EasingMode = EasingMode.EaseOut };
            foreach (var k in _slots.OfType<Key>())
            {
                if (k.Pos < 0 || (same && k.Pos == from)) continue;
                var t = ShiftOf(k);
                if (t == null) continue;
                int np = k.Pos;
                if (to >= 0 && !_arrToEmpty)
                {
                    if (same) np = NewPos(k.Pos, from, to, false);
                    else if (ch != null) { int i = ch.IndexOf(k.Pos); if (i >= 0 && i < ch.Count - 1) np = ch[i + 1]; }
                }
                var off = new Vector();
                if (np != k.Pos) { int a = SlotIndex(k.Pos), b = SlotIndex(np); if (a >= 0 && b >= 0) off = CellOffset(a, b); }
                var dur = TimeSpan.FromMilliseconds(220);
                t.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(off.X, dur) { EasingFunction = ease });
                t.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(off.Y, dur) { EasingFunction = ease });
            }
        }

        void CarryDrop()
        {
            var c = _carry;
            if (c == null) return;
            StopDwell();
            _carryClosing = true;
            if (_area.IsMouseCaptured) _area.ReleaseMouseCapture();
            _carryClosing = false;
            _carry = null;
            _carryLayer.Children.Remove(c.Ghost);
            int to = _arrTo; bool empty = _arrToEmpty;
            _arrTo = -1;
            bool same = SameCtx(c);
            if (to < 0 || (same && to == c.From))
            {
                // 놓을 곳이 없으면 원래 화면으로
                if (!same) { _pageIdx = c.Page; _folders.Clear(); _folders.AddRange(c.Folders); _sub = 0; }
                Rebuild();
                return;
            }
            var ch = same || empty ? null : Chain(to);
            try
            {
                Store.I.Mutate(cfg =>
                {
                    var tc = Container(cfg);
                    if (same) { ReorderIn(tc, c.From, to, empty, c.Id); return; }
                    var sc = ContainerAt(cfg, c.Page, c.Folders);
                    if (sc == null) return;
                    var sm = KeysOf(sc);
                    if (sm[c.From.ToString()] is not JsonObject mv || mv.Str("id") != c.Id) return;
                    sm.Remove(c.From.ToString());
                    var tm = KeysOf(tc);
                    if (!empty && tm[to.ToString()] != null)
                    {
                        if (ch != null)
                            for (int i = ch.Count - 1; i > 0; i--)
                            {
                                var prev = tm[ch[i - 1].ToString()];
                                if (prev != null) { tm.Remove(ch[i - 1].ToString()); tm[ch[i].ToString()] = prev; }
                            }
                        else { var other = tm[to.ToString()]; tm.Remove(to.ToString()); sm[c.From.ToString()] = other; }   // 빈 칸이 없으면 맞바꿈
                    }
                    tm[to.ToString()] = mv;
                });
            }
            catch (Exception e) { Toast(e.Message, true); }
            Rebuild();
        }

        /// 같은 화면 안에서 from 칸의 키를 to 칸으로 (사이 키는 한 칸씩 밀림). 자동 폴더면 자리 기억(place)으로
        void ReorderIn(JsonObject c, int from, int to, bool toEmpty, string id)
        {
            if (InFolder && c.Str("auto") != "")
            {
                var dyn = State.Current["dyn"]?[c.Str("id")];
                var place = new JsonObject();
                foreach (var b in Dyn.Place(c, dyn, Cols))
                {
                    var bid = b.Str("id");
                    if (bid == "") continue;
                    place[bid] = bid == id ? to : NewPos(b.Int("pos"), from, to, toEmpty);
                }
                c["place"] = place;
                return;
            }
            var m = KeysOf(c);
            if (m[from.ToString()] is not JsonObject moving) return;
            m.Remove(from.ToString());
            if (!toEmpty && m[to.ToString()] != null)
            {
                if (from < to)
                    for (int q = from + 1; q <= to; q++) { if (m[q.ToString()] is JsonNode n) { m.Remove(q.ToString()); m[(q - 1).ToString()] = n; } }
                else
                    for (int q = from - 1; q >= to; q--) { if (m[q.ToString()] is JsonNode n) { m.Remove(q.ToString()); m[(q + 1).ToString()] = n; } }
            }
            m[to.ToString()] = moving;
        }

        void ToggleLock()
        {
            bool now = !LayoutLocked;
            try { Store.I.Mutate(cfg => { if (Model.Device(cfg, DeviceId) is JsonObject d) d["layoutLocked"] = now; }); }
            catch (Exception e) { Toast(e.Message, true); return; }
            if (_dev != null) _dev["layoutLocked"] = now;
            if (now) ExitArrange();
            UpdateLock();
            Toast(now ? "배치 잠금" : "배치 잠금 해제", false);
        }

        void UpdateLock()
        {
            if (_lockBtn == null) return;
            bool lk = LayoutLocked;
            var ic = Icons.Make(lk ? "lock" : "unlock", lk ? Accent : Dim, 14, 2.2);
            if (ic != null) { ic.HorizontalAlignment = HorizontalAlignment.Center; ic.VerticalAlignment = VerticalAlignment.Center; }
            _lockBtn.Child = ic;
            _lockBtn.ToolTip = lk ? "배치 잠김: 눌러서 풀기" : "배치 잠그기 (꾹 눌러도 안 옮겨지게)";
        }

        public void Toast(string msg, bool err)
        {
            _toastText.Text = msg;
            _toast.BorderBrush = err ? Err : Line;
            _toast.BeginAnimation(OpacityProperty, null);
            var a = new DoubleAnimationUsingKeyFrames();
            a.KeyFrames.Add(new DiscreteDoubleKeyFrame(1, KeyTime.FromTimeSpan(TimeSpan.Zero)));
            a.KeyFrames.Add(new DiscreteDoubleKeyFrame(1, KeyTime.FromTimeSpan(TimeSpan.FromSeconds(err ? 3 : 1.6))));
            a.KeyFrames.Add(new LinearDoubleKeyFrame(0, KeyTime.FromTimeSpan(TimeSpan.FromSeconds(err ? 3.3 : 1.9))));
            _toast.BeginAnimation(OpacityProperty, a);
        }

        // ---------- 누르기 ----------
        async void Press(Key k, string how, int secs = 0)
        {
            var b = k.Data;
            var id = b.Str("id");
            if (id == "__prev") { Flip(-1); return; }
            if (id == "__next") { Flip(1); return; }
            if (id == "__back") { FolderUp(how == "hold"); return; }   // 뒤로를 길게 누르면 맨 위로
            if (State.IsOff(b)) { Toast("연결 안 됨", true); return; }
            JsonNode a = b["action"];
            if (how == "press" && State.IsOn(b) && b["state"]?["action"] is JsonObject a2 && a2.Str("type", "none") != "none") a = a2;
            if (how != "press") a = b["logic"]?[how] ?? (how == "hold" ? a : null);
            if (a == null) return;
            var t = a.Str("type", "none");
            if (how == "press" || b["logic"]?[how] != null)
            {
                if (t == "folder") { OpenFolder(id); return; }
                if (t == "nav")
                {
                    var to = a.Str("to");
                    if (to == "next") Flip(1); else if (to == "prev") Flip(-1); else GoPage(a.Int("page", 0));
                    return;
                }
                if (t == "pageIndicator" || t == "none") return;
                if (t == "rgb" && a.Str("mode") == "pick") { ColorPick.Show(this); return; }
                if (t == "deck" && (a.Str("device") == "" || a.Str("device") == DeviceId)) { HideDeck(); return; }
                if (t == "timer" && how == "press" && secs == 0 && Timers.Pick(a) && Timers.IsIdle(id)) { TimerPick.Show(this, Labels.TimerName(b), Timers.Default(id, a), v => Press(k, "press", v)); return; }
            }
            var folder = InFolder ? _folders[^1] : "";
            k.Busy(true);
            var res = await Task.Run(() => Runner.Press(id, how, folder, DeviceId, "PC", secs));
            k.Busy(false);
            k.Flash(res.ok);
            if (!res.ok) Toast(res.message, true);
            else if (_popupMode || Vsd.Bool("autoHide")) HideDeck();
            if (t == "profile") Rebuild();
        }

        int _quietBusy;
        void PressQuiet(Key k)
        {
            if (System.Threading.Interlocked.Exchange(ref _quietBusy, 1) == 1) return;
            var id = k.Data.Str("id"); var folder = InFolder ? _folders[^1] : "";
            Task.Run(() => { try { Runner.Press(id, "press", folder, DeviceId, "PC"); } finally { _quietBusy = 0; } });
        }

        /// 슬라이더: 끄는 동안 마지막 값만 적용
        readonly object _lvLock = new();
        (JsonObject a, int v)? _lvPending;
        bool _lvRunning;
        void QueueLevel(JsonObject action, int v)
        {
            lock (_lvLock)
            {
                _lvPending = (action, v);
                if (_lvRunning) return;
                _lvRunning = true;
            }
            Task.Run(() =>
            {
                while (true)
                {
                    (JsonObject a, int v) job;
                    lock (_lvLock)
                    {
                        if (_lvPending == null) { _lvRunning = false; break; }
                        job = _lvPending.Value; _lvPending = null;
                    }
                    try { SetLevel(job.a, job.v); }
                    catch (Exception ex) { Log.Write("값 설정 실패: " + ex.Message); }
                }
                State.Poke();
            });
        }

        public static void SetLevel(JsonNode a, int v)
        {
            var tg = a.Str("target", "output");
            switch (tg)
            {
                case "brightness": case "contrast": Display.Set(a.Str("monitor", "all"), Display.Code(tg), v); break;
                case "site": Site.Command(a.Str("site", "all"), "set", 0, v); break;
                case "mvTile": Mv.Send(new JsonObject { ["cmd"] = "vol", ["slot"] = a.Int("slot", 0), ["value"] = v }); break;
                default: Audio.SetVolume(v, tg == "mic"); break;
            }
        }

        public static int LevelOf(JsonNode a)
        {
            var tg = a.Str("target", "output");
            return tg switch
            {
                "brightness" or "contrast" => State.MonValue(a.Str("monitor", "all"), tg),
                "mic" => State.Current.Int("micVol", -1),
                "site" => Site.Vol(a.Str("site", "all")),
                "mvTile" => Mv.VolOf(a.Int("slot", 0)),
                _ => State.Current.Int("vol", -1),
            };
        }

        // ---------- 바로 편집 (오른쪽 클릭, 이미지 끌어다 놓기) ----------
        void Change(Action<JsonObject> f)
        {
            try { Store.I.Mutate(c => f(Container(c))); }
            catch (Exception e) { Toast(e.Message, true); }
        }

        internal static JsonObject KeysOf(JsonObject container)
        {
            if (container["keys"] is not JsonObject m) { m = new JsonObject(); container["keys"] = m; }
            return m;
        }

        void ImageTo(int pos, string file)
        {
            try
            {
                var cur = Container(_cfg);
                if (KeysOf(cur)[pos.ToString()] is not JsonObject) { Toast("기능이 없는 빈 칸에는 이미지를 넣을 수 없습니다", true); return; }
                var url = Icons.Import(file);
                Store.I.Mutate(cfg =>
                {
                    var m = KeysOf(Container(cfg));
                    var gs = cfg["settings"] as JsonObject ?? new JsonObject();   // 설정 > 이미지의 기본값
                    int op = 100; string fit = gs.Str("imageFit", "cover");
                    if (m[pos.ToString()] is JsonObject k)
                    {
                        k["image"] = url;
                        if (k["imageOpacity"] == null) k["imageOpacity"] = op;
                        if (k["imageFit"] == null) k["imageFit"] = fit;
                    }
                });
            }
            catch (Exception e) { Toast(e.Message, true); }
        }

        string PickImage()
        {
            var dlg = new Microsoft.Win32.OpenFileDialog { Title = "키 이미지 선택", Filter = "이미지|*.png;*.jpg;*.jpeg;*.gif;*.webp;*.bmp" };
            return dlg.ShowDialog() == true ? dlg.FileName : null;
        }

        void ShowMenu(int pos, JsonObject key)
        {
            if (pos < 0) return;
            if (key != null && key.Str("id").StartsWith("__")) { Toast("자동 생성 키", false); return; }
            var cont = Container(_cfg);
            if (key == null && InFolder && cont.Str("auto") != "") { Toast("자동 폴더 (편집 화면에서 추가한 키는 아래 줄에 배치)", false); return; }
            bool pinned = key != null && Model.Keys(cont).All(x => x.key.Str("id") != key.Str("id"));
            var m = new WF.ContextMenuStrip { ShowImageMargin = false, Font = new System.Drawing.Font("Segoe UI", 9f) };
            void Add(string text, Action a, bool enabled = true) => m.Items.Add(new WF.ToolStripMenuItem(text, null, (s, e) => a()) { Enabled = enabled });
            var p = pos.ToString();
            if (key != null)
            {
                if (pinned) { Add("(고정 키 · 편집 화면의 고정 페이지에서 수정)", () => { }, false); }
                else
                {
                    Add("이미지 바꾸기…", () => { var f = PickImage(); if (f != null) ImageTo(pos, f); });
                    if (key.Str("image") != "") Add("이미지 빼기", () => Change(c => { if (KeysOf(c)[p] is JsonObject k) k["image"] = ""; }));
                    m.Items.Add(new WF.ToolStripSeparator());
                    Add("삭제", () =>
                    {
                        var name = key.Str("label");
                        var msg = Model.IsFolderKey(key) ? $"'{name}' 폴더와 안의 키를 모두 삭제하시겠습니까?" : $"'{(name == "" ? "이름 없는 키" : name)}' 키를 삭제하시겠습니까?";
                        if (MessageBox.Show(msg, "My Deck", MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes)
                            Change(c => KeysOf(c).Remove(p));
                    });
                }
            }
            else
            {
                Add("새 키…", () => OpenEditor?.Invoke(EditorHash("&new=" + pos)));
                Add("폴더 만들기", () => Change(c => KeysOf(c)[p] = new JsonObject
                {
                    ["id"] = Defaults.NewId(), ["label"] = "폴더", ["icon"] = "folder", ["image"] = "", ["color"] = Defaults.KeyColor,
                    ["action"] = new JsonObject { ["type"] = "folder" }, ["keys"] = new JsonObject(),
                }));
            }
            ShowStrip(m);
        }

        // ---------- 보이기 / 숨기기 / 최소화 ----------
        public void MinimizeDeck()
        {
            if (!_popupMode && IsVisible && WindowState == WindowState.Normal) { _ws.Left = Left; _ws.Top = Top; SaveWs(); }
            _popupMode = false;
            WindowState = WindowState.Minimized;
        }

        public void ShowDeck(bool atCursor = false)
        {
            _popupMode = atCursor;
            if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
            if (atCursor)
            {
                GetCursorPos(out var pt);
                Show();
                if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
                UpdateLayout();
                var m = PresentationSource.FromVisual(this)?.CompositionTarget?.TransformFromDevice ?? Matrix.Identity;
                var p = m.Transform(new Point(pt.X, pt.Y));
                var wa = SystemParameters.WorkArea;
                Left = Math.Clamp(p.X - ActualWidth / 2, wa.Left, Math.Max(wa.Left, wa.Right - ActualWidth));
                Top = Math.Clamp(p.Y - ActualHeight / 2, wa.Top, Math.Max(wa.Top, wa.Bottom - ActualHeight));
            }
            else
            {
                if (double.IsNaN(_ws.Left) || !OnScreen(_ws.Left, _ws.Top))
                {
                    Show();
                    if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
                    UpdateLayout();
                    var wa = SystemParameters.WorkArea;
                    Left = wa.Right - ActualWidth - 16; Top = wa.Bottom - ActualHeight - 16;
                }
                else
                {
                    Left = _ws.Left; Top = _ws.Top;
                    Show();
                    if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
                }
            }
            FitHeight();
            // 숨었다 다시 뜰 때 포커스를 안 가져가서 지금 앞 창 밑에 깔릴 수 있음 → 맨 앞으로
            BringUp(); StartGuard();
            HiddenChanged?.Invoke();
        }

        static bool OnScreen(double l, double t) =>
            l >= SystemParameters.VirtualScreenLeft - 50 && t >= SystemParameters.VirtualScreenTop - 10 &&
            l < SystemParameters.VirtualScreenLeft + SystemParameters.VirtualScreenWidth - 50 &&
            t < SystemParameters.VirtualScreenTop + SystemParameters.VirtualScreenHeight - 30;

        public void HideDeck()
        {
            if (!_popupMode && IsVisible && WindowState == WindowState.Normal) { _ws.Left = Left; _ws.Top = Top; SaveWs(); }
            _popupMode = false;
            Hide();
            HiddenChanged?.Invoke();
        }

        /// 단축키(Ctrl+Alt+D 등)·버튼판 보이기 버튼: 보이면 숨기고, 숨었으면 보임.
        /// 떠 있어도 다른 창 뒤에 가려져 있으면 숨기지 않고 앞으로 (전엔 이때 숨겨져서 '안 눌린' 것처럼 보였음)
        public void ToggleDeck()
        {
            bool dynamic = Vsd.Str("mode") == "dynamic";
            if (IsVisible && WindowState != WindowState.Minimized && (_popupMode || !dynamic))
            {
                if (!_popupMode && BehindOthers()) { BringUp(); StartGuard(); }
                else HideDeck();
            }
            else ShowDeck(dynamic);
        }

        /// 버튼판 위(창 순서)에 겹치는 다른 창이 있음 = 버튼판이 그 밑에 깔려 있음.
        /// '앞 창(포커스)과 겹치나'로 보면 안 됨: 버튼판은 포커스를 안 가져가서, 앞으로 올려도 계속 가려진 걸로 보여 끄기가 안 됐음
        bool BehindOthers()
        {
            if (Topmost || _src == null || !GetWindowRect(_src.Handle, out var me)) return false;
            int n = 0;
            for (var h = GetWindow(_src.Handle, 3 /*GW_HWNDPREV*/); h != IntPtr.Zero && n < 500; h = GetWindow(h, 3), n++)
            {
                if (!IsWindowVisible(h) || IsIconic(h)) continue;
                int ex = GetWindowLong(h, GWL_EXSTYLE);
                // 항상 위 창(작업 표시줄·게임 오버레이 등)은 올려도 못 넘으니 빼고, 클릭이 통과하는 투명 창도 뺌
                if ((ex & 0x8 /*WS_EX_TOPMOST*/) != 0 || (ex & 0x20 /*WS_EX_TRANSPARENT*/) != 0) continue;
                if (DwmGetWindowAttribute(h, 14 /*DWMWA_CLOAKED*/, out int cloaked, 4) == 0 && cloaked != 0) continue;   // 다른 가상 데스크톱·숨은 앱 창
                GetWindowThreadProcessId(h, out var pid);
                if (pid == (uint)Environment.ProcessId) continue;
                if (!GetWindowRect(h, out var f) || f.R - f.L < 2 || f.B - f.T < 2) continue;
                if (f.L < me.R && f.R > me.L && f.T < me.B && f.B > me.T) return true;
            }
            return false;
        }
        [DllImport("dwmapi.dll")] static extern int DwmGetWindowAttribute(IntPtr h, int attr, out int v, int size);

        public bool IsTop
        {
            get => Topmost;
            set
            {
                SetTop(value);
                // 설정 화면에도 같은 값이 보이게 버튼판 설정에도 적음
                try { Store.I.Mutate(cfg => { if (Model.Device(cfg, DeviceId) is JsonObject d) { if (d["vsd"] is not JsonObject v) d["vsd"] = v = new JsonObject(); v["topmost"] = value; } }); }
                catch (Exception e) { Log.Write("항상 위 저장 실패: " + e.Message); }
            }
        }
        void SetTop(bool on) { if (Topmost == on && _ws.Topmost == on) return; Topmost = on; _ws.Topmost = on; SaveWs(); UpdatePin(); }

        // ---------- Win32 ----------
        const int GWL_STYLE = -16, WS_MINIMIZEBOX = 0x00020000, WS_MAXIMIZEBOX = 0x00010000, WS_SYSMENU = 0x00080000;
        const int GWL_EXSTYLE = -20, WS_EX_NOACTIVATE = 0x08000000, WS_EX_APPWINDOW = 0x00040000, WS_EX_TOOLWINDOW = 0x80;
        const int WM_MOUSEACTIVATE = 0x21, MA_NOACTIVATE = 3, WM_HOTKEY = 0x312;

        [DllImport("user32.dll")] static extern int GetWindowLong(IntPtr h, int i);
        [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr h, int attr, ref int v, int size);
        [DllImport("user32.dll")] static extern bool SetLayeredWindowAttributes(IntPtr h, uint key, byte alpha, uint flags);
        double _winAlpha = 1;
        /// 창 불투명도: 100%면 보통 창, 그보다 낮으면 창 전체를 그 알파로 (윈도우가 합성)
        void ApplyAlpha()
        {
            var h = new WindowInteropHelper(this).Handle;
            if (h == IntPtr.Zero) return;
            const int WS_EX_LAYERED = 0x80000;
            int ex = GetWindowLong(h, GWL_EXSTYLE);
            if (_winAlpha >= 0.999) { if ((ex & WS_EX_LAYERED) != 0) SetWindowLong(h, GWL_EXSTYLE, ex & ~WS_EX_LAYERED); return; }
            if ((ex & WS_EX_LAYERED) == 0) SetWindowLong(h, GWL_EXSTYLE, ex | WS_EX_LAYERED);
            SetLayeredWindowAttributes(h, 0, (byte)Math.Round(_winAlpha * 255), 2);   // LWA_ALPHA
        }
        [DllImport("user32.dll")] static extern int SetWindowLong(IntPtr h, int i, int v);
        [DllImport("user32.dll")] static extern bool IsIconic(IntPtr h);
        [DllImport("user32.dll")] static extern bool RegisterHotKey(IntPtr h, int id, uint mods, uint vk);
        [DllImport("user32.dll")] static extern bool UnregisterHotKey(IntPtr h, int id);
        [DllImport("user32.dll")] static extern bool GetCursorPos(out POINT p);
        [DllImport("user32.dll")] static extern short GetAsyncKeyState(int vk);
        struct POINT { public int X, Y; }
        const uint SWP_NOSIZE = 0x1, SWP_NOMOVE = 0x2, SWP_NOACTIVATE = 0x10;
        delegate IntPtr LowLevelProc(int code, IntPtr w, IntPtr l);
        [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int cx, int cy, uint flags);
        [DllImport("user32.dll")] static extern IntPtr SetWindowsHookEx(int id, LowLevelProc proc, IntPtr mod, uint thread);
        [DllImport("user32.dll")] static extern bool UnhookWindowsHookEx(IntPtr h);
        [DllImport("user32.dll")] static extern IntPtr CallNextHookEx(IntPtr h, int code, IntPtr w, IntPtr l);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern IntPtr GetModuleHandle(string name);
        [DllImport("user32.dll")] static extern IntPtr WindowFromPoint(POINT p);
        [DllImport("user32.dll")] static extern IntPtr GetAncestor(IntPtr h, uint flags);
        [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetClassName(IntPtr h, System.Text.StringBuilder s, int n);
        [StructLayout(LayoutKind.Sequential)]
        struct WINDOWPOS { public IntPtr hwnd, hwndInsertAfter; public int x, y, cx, cy; public uint flags; }
        struct RECT { public int left, top, right, bottom; }

        /// 창 높이 → 그 높이에 맞는 창 너비 (HeightFor의 반대)
        double WidthForHeight(double windowHeight)
        {
            double size = Math.Max(24, (windowHeight - Chrome) / (Rows + (Rows + 1) * GapRatio));
            return SideChrome + Cols * size + (Cols + 1) * size * GapRatio;
        }

        void OnSourceInitialized(object s, EventArgs e)
        {
            var h = new WindowInteropHelper(this).Handle;
            SetWindowLong(h, GWL_STYLE, (GetWindowLong(h, GWL_STYLE) & ~WS_MAXIMIZEBOX) | WS_MINIMIZEBOX | WS_SYSMENU);
            SetWindowLong(h, GWL_EXSTYLE, (GetWindowLong(h, GWL_EXSTYLE) & ~WS_EX_TOOLWINDOW) | WS_EX_NOACTIVATE | WS_EX_APPWINDOW);
            _src = HwndSource.FromHwnd(h);
            _src.AddHook(Hook);
            // 윈도우 11 둥근 모서리 + 윈도우가 그리는 테두리는 끔 (안쪽 테두리를 직접 그림)
            int round = 2; DwmSetWindowAttribute(h, 33, ref round, 4);
            int noBorder = unchecked((int)0xFFFFFFFE); DwmSetWindowAttribute(h, 34, ref noBorder, 4);
            ApplyAlpha();
            RegisterHotkey();
            // 고정을 끈 상태에서 다른 창을 누르면 버튼판이 그 창 밑으로 내려가게.
            // 버튼판은 포커스를 안 가져가서, 원래 쓰던 창을 다시 눌러도 윈도우가 그 창을 앞으로 올려 주지 않음 → 직접 내림
            _mouseProc = MouseLL;
            _mouseHook = SetWindowsHookEx(14, _mouseProc, GetModuleHandle(null), 0);   // WH_MOUSE_LL
            Closed += (o, a) => { if (_mouseHook != IntPtr.Zero) UnhookWindowsHookEx(_mouseHook); _mouseHook = IntPtr.Zero; };
        }

        IntPtr _mouseHook;
        LowLevelProc _mouseProc;   // GC에 안 지워지게 붙잡아 둠
        WF.ContextMenuStrip _menu;
        /// 우클릭 메뉴 띄우기. 버튼판은 포커스를 가져가지 않아서 메뉴가 바깥 클릭에 스스로 닫히지 않음 → 마우스 감시로 닫음
        void ShowStrip(WF.ContextMenuStrip m)
        {
            _menu?.Close();
            _menu = m;
            m.Closed += (s, e) => { if (_menu == m) _menu = null; Dispatcher.BeginInvoke(new Action(m.Dispose)); };
            m.Show(WF.Cursor.Position);
        }
        void CloseMenuOutside(POINT pt)
        {
            var m = _menu;
            if (m == null || m.IsDisposed || !m.Visible) return;
            if (!m.Bounds.Contains(pt.X, pt.Y)) m.Close();
        }

        IntPtr MouseLL(int code, IntPtr w, IntPtr l)
        {
            int m = w.ToInt32();
            if (code >= 0 && (m == 0x201 || m == 0x204 || m == 0x207) && IsVisible)   // 왼쪽·오른쪽·가운데 버튼 누름
            {
                var pt = Marshal.PtrToStructure<POINT>(l);
                Dispatcher.BeginInvoke(new Action(() => { CloseMenuOutside(pt); MarkActive(pt); SinkBelowClicked(pt); }));
            }
            return CallNextHookEx(IntPtr.Zero, code, w, l);
        }

        /// 포커스 없이 맨 앞으로. 포커스 없는 창에 그냥 '맨 앞'을 시키면 윈도우가 무시해서,
        /// 잠깐 항상 위로 올렸다가 바로 푸는 방법을 씀 (그러면 일반 창들 중 맨 앞에 남음)
        void BringUp()
        {
            if (Topmost || _src == null) return;
            var me = _src.Handle;
            SetWindowPos(me, new IntPtr(-1), 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE);   // HWND_TOPMOST
            SetWindowPos(me, new IntPtr(-2), 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE);   // HWND_NOTOPMOST
        }

        void MarkActive(POINT pt)
        {
            if (_src == null) return;
            var root = GetAncestor(WindowFromPoint(pt), 2);
            if (root == IntPtr.Zero) return;
            GetWindowThreadProcessId(root, out var pid);
            SetDeckActive(root == _src.Handle || pid == (uint)Environment.ProcessId);
        }

        void SinkBelowClicked(POINT pt)
        {
            if (Topmost || _src == null) return;
            var me = _src.Handle;
            var root = GetAncestor(WindowFromPoint(pt), 2);   // GA_ROOT
            if (root == me) { BringUp(); return; }
            if (root == IntPtr.Zero) return;
            if (root == App.ActiveEditor)
            {
                StopGuard();
                SetWindowPos(root, IntPtr.Zero, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE);
                return;
            }
            GetWindowThreadProcessId(root, out var pid);
            if (pid == (uint)Environment.ProcessId) return;   // 내 프로그램의 메뉴·편집 창
            if ((GetWindowLong(root, GWL_EXSTYLE) & 0x8) != 0) return;   // 작업 표시줄 같은 항상 위 창 (그 밑에 넣으면 버튼판도 항상 위가 돼 버림)
            var cls = new System.Text.StringBuilder(64);
            GetClassName(root, cls, 64);
            if (cls.ToString() is "Progman" or "WorkerW") return;   // 바탕화면을 눌렀을 때는 그대로
            // 버튼판이 누른 창을 가리고 있을 때만: 누른 창만 버튼판 위로 올림.
            // 버튼판을 그 창 밑으로 내리면 사이에 있던 다른 창(편집 창 등)까지 버튼판 위로 올라와 버려서, 버튼판 자리는 그대로 둠
            if (!IsBelowMe(me, root)) return;
            SetWindowPos(root, IntPtr.Zero, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE);   // HWND_TOP
            if (IsBelowMe(me, root)) SetWindowPos(me, root, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE);   // 못 올리는 창(관리자 권한 등)이면 예전처럼 버튼판을 내림
        }

        static bool IsBelowMe(IntPtr me, IntPtr w)
        {
            for (var h = GetWindow(me, 2); h != IntPtr.Zero; h = GetWindow(h, 2))   // GW_HWNDNEXT: 버튼판 밑의 창들
                if (h == w) return true;
            return false;
        }

        string _hotkey;
        void RegisterHotkey()
        {
            if (_src == null) return;
            var hk = Vsd.Str("hotkey").Trim();
            if (hk == _hotkey) return;
            UnregisterHotKey(_src.Handle, 1);
            _hotkey = hk;
            if (hk == "") return;
            try
            {
                uint mods = 0x4000;
                int vk = 0;
                foreach (var part in hk.Split('+').Select(x => x.Trim().ToLowerInvariant()).Where(x => x != ""))
                {
                    switch (part)
                    {
                        case "ctrl": case "control": mods |= 2; break;
                        case "alt": mods |= 1; break;
                        case "shift": mods |= 4; break;
                        case "win": mods |= 8; break;
                        default: vk = Input.VkOf(part); break;
                    }
                }
                if (vk == 0 || !RegisterHotKey(_src.Handle, 1, mods, (uint)vk))
                {
                    Log.Write("단축키 등록 실패: " + hk);
                    Dispatcher.BeginInvoke(new Action(() => App.Notify($"단축키 {hk} 등록 실패 (다른 프로그램이 사용 중일 수 있음)")));
                }
            }
            catch (Exception ex) { Log.Write("단축키 해석 실패: " + ex.Message); }
        }

        IntPtr Hook(IntPtr hwnd, int msg, IntPtr w, IntPtr l, ref bool handled)
        {
            if (msg == 0x0231) _sizing = true;   // 크기 조절·이동 시작
            if (msg == 0x0232 && _sizing)        // 끝: 새 크기로 버튼을 한 번 다시 만듦
            {
                _sizing = false;
                var gh = _ghost; _ghost = null;
                // 끄는 동안 진짜 창은 그대로 묶어 뒀으니, 놓은 크기·위치로 한 번에 옮김
                if (gh != null && (GetAsyncKeyState(0x1B) & 0x8000) == 0)
                {
                    int fw = _ghostRc.right - _ghostRc.left, fh = _ghostRc.bottom - _ghostRc.top;
                    SetWindowPos(hwnd, IntPtr.Zero, _ghostRc.left, _ghostRc.top, fw, fh, 0x0014);   // NOZORDER|NOACTIVATE
                    // 새 크기로 바로 배치(있는 버튼 그대로 크기만 → 빠름)하고, 그 화면이 그려질 때 늘린 화면도 새 크기 그대로(1:1)로 바꿈
                    UpdateLayout();
                    int gx = _ghostRc.left, gy = _ghostRc.top;
                    EventHandler onFrame = null;
                    onFrame = (s2, e2) => { CompositionTarget.Rendering -= onFrame; gh.Resized(gx, gy, fw, fh); };
                    CompositionTarget.Rendering += onFrame;
                }
                Dispatcher.BeginInvoke(new Action(() =>
                {
                    Unfreeze();
                    DropSnap(); if (_scaled) Layout(force: true, sizeOnly: true);
                    // 진짜 창이 새 크기로 그려진 뒤에 다시 보이게 하고 사진 창을 치움
                    if (gh != null) Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(async () =>
                    {
                        // 버튼 효과(흐린 배경·굴절)가 다 다시 그려질 때까지 사진 창으로 가려 둠 (최대 0.8초)
                        for (int i = 0; i < 40 && (_blurPending.Count > 0 || _blurWaiters.Count > 0); i++) await Task.Delay(20);
                        await Task.Delay(80);
                        int off = 0; DwmSetWindowAttribute(hwnd, 13, ref off, 4);   // 숨김 풀기
                        await Task.Delay(40);
                        gh.Dispose();
                    }));
                }));
            }
            if (msg == 0x001A || msg == 0x0320)   // 설정 바뀜 / 강조색 바뀜
                Dispatcher.BeginInvoke(new Action(UpdateFrame));
            if (msg == WM_MOUSEACTIVATE)
            {
                SetDeckActive(true);
                // 포커스는 안 가져가되(단축키가 쓰던 창으로 가게), 고정이 꺼져 있으면 누른 버튼판은 맨 앞으로
                if (!Topmost) { BringUp(); StartGuard(); }
                handled = true; return (IntPtr)MA_NOACTIVATE;
            }
            // 크기 조절 중: 잡은 가장자리 반대쪽은 그대로 두고, 버튼 칸 비율에 맞게 나머지 한 변을 맞춤
            // (안 하면 위쪽 가장자리를 끌 때 높이가 되돌려지면서 창이 위아래로 움직임)
            if (msg == 0x0214 && _dev != null)
            {
                var rc = Marshal.PtrToStructure<RECT>(l);
                var dpi = VisualTreeHelper.GetDpi(this);
                int edge = w.ToInt32();
                if (edge == 3 || edge == 6)   // 위·아래 가장자리만: 높이로 너비를 정함 (왼쪽 고정)
                {
                    double wd = Math.Max(MinWidth, WidthForHeight((rc.bottom - rc.top) / dpi.DpiScaleY));
                    rc.right = rc.left + (int)Math.Round(wd * dpi.DpiScaleX);
                }
                int cy = (int)Math.Round(HeightFor((rc.right - rc.left) / dpi.DpiScaleX) * dpi.DpiScaleY);
                if (edge == 3 || edge == 4 || edge == 5) rc.top = rc.bottom - cy;   // 위쪽을 잡았으면 아래 고정
                else rc.bottom = rc.top + cy;
                Marshal.StructureToPtr(rc, l, false);
                // 끄는 동안엔 사진 창을 새 크기로 늘려 보여 줌 (위치·크기·그림이 한 번에 바뀌어 안 떨림)
                if (_sizing)
                {
                    if (_ghost == null)
                    {
                        _ghost = ResizeGhost.Start(hwnd, Topmost, (int)Math.Round((BarH + _frame.BorderThickness.Top) * VisualTreeHelper.GetDpi(this).DpiScaleY));
                        if (_ghost != null) { int on = 1; DwmSetWindowAttribute(hwnd, 13, ref on, 4); }   // 진짜 창은 원래 크기로 계속 움직임 (움짤도) — 늘린 화면은 그래픽카드가 보여 줌   // 진짜 창은 안 보이게 (DWMWA_CLOAK)
                    }
                    _ghostRc = rc;
                    _ghost?.Move(rc.left, rc.top, rc.right - rc.left, rc.bottom - rc.top);
                }
                handled = true; return (IntPtr)1;
            }
            if (msg == 0x0046)
            {
                var wp = Marshal.PtrToStructure<WINDOWPOS>(l);
                // 끄는 동안엔 진짜 창의 크기·위치를 아예 못 바꾸게 묶음 (사진 창만 움직임 → 창이 흔들릴 일이 없음)
                if (_ghost != null) { wp.flags |= 0x0003; Marshal.StructureToPtr(wp, l, false); }
                bool movingOffscreen = (wp.flags & 0x0002) == 0 && wp.x <= -30000 && wp.y <= -30000;
                if (WindowState == WindowState.Normal && !IsIconic(hwnd) && !movingOffscreen && (wp.flags & 0x0001) == 0 && wp.cx > 0)
                {
                    var dpi = VisualTreeHelper.GetDpi(this);
                    int cy = (int)Math.Round(HeightFor(wp.cx / dpi.DpiScaleX) * dpi.DpiScaleY);
                    if (wp.cy != cy) { wp.cy = cy; Marshal.StructureToPtr(wp, l, false); }
                }
            }
            if (msg == WM_HOTKEY && w.ToInt32() == 1)
            {
                handled = true;
                ToggleDeck();
            }
            return IntPtr.Zero;
        }

        // ---------- 빈 칸 ----------
        class EmptySlot : Border
        {
            readonly DeckWindow _w;
            readonly int _pos;

            public int Pos => _pos;
            public void ShowGuide(bool show)
            {
                Child = show ? new System.Windows.Shapes.Rectangle
                {
                    Margin = new Thickness(2), RadiusX = CornerRadius.TopLeft, RadiusY = CornerRadius.TopLeft,
                    Stroke = Brushes.White, StrokeThickness = 1.6, StrokeDashArray = new DoubleCollection { 3, 2 },
                    Fill = new SolidColorBrush(Color.FromArgb(75, 0, 0, 0)), Opacity = 0.85, IsHitTestVisible = false
                } : null;
            }
            public EmptySlot(DeckWindow w, int pos, bool hidden)
            {
                _w = w; _pos = pos;
                Background = hidden ? Brushes.Transparent : Empty;
                CornerRadius = new CornerRadius(8);
                ToolTip = hidden ? null : "오른쪽 클릭: 새 키·폴더·붙여넣기";
                MouseLeftButtonDown += (s, e) => { e.Handled = true; if (_w.Arranging) _w.ExitArrangePublic(); };
                MouseLeftButtonUp += (s, e) => e.Handled = true;
                MouseRightButtonUp += (s, e) => { e.Handled = true; _w.ShowMenu(_pos, null); };
            }

            public void SetSize(double size) => CornerRadius = new CornerRadius(Math.Clamp(size * 0.1, 4, 12));
        }

        static string ImageFile(DragEventArgs e) =>
            e.Data.GetData(DataFormats.FileDrop) is string[] files && files.Length > 0 && Icons.IsImageFile(files[0]) ? files[0] : null;

        // ---------- 키 하나 ----------
        class Key : Border
        {
            public JsonObject Data;
            readonly DeckWindow _w;
            readonly int _pos;
            double _size = 0;
            readonly Grid _root = new Grid { ClipToBounds = true };
            // 그림자·빛남은 안쪽 층에: 넘기는 동안 키를 그림으로 담아 둘 때(BitmapCache) 그림자까지 같이 담기게
            readonly Border _shell = new Border();
            // 움직이는 GIF 버튼: 배경·빛남은 한 번 그린 그림(_cacheBox)으로 두고, 그림·글자는 위 층(_top)에서만 바뀜.
            // (같은 층에 두면 GIF 한 장 바뀔 때마다 빛남 효과를 버튼 전체에 다시 계산함)
            readonly Grid _stack = new Grid();
            readonly Border _cacheBox = new Border();
            readonly Grid _top = new Grid { IsHitTestVisible = false };
            bool _split;
            /// 그림으로 꽉 찬 버튼: 효과의 빛 층을 그림 위로 (네온의 어두운 바탕은 그림을 가리므로 아래에)
            string _fxPlace = "";
            void PlaceFx(bool up, bool keepBg)
            {
                var sig = $"{up}{keepBg}{_split}";
                if (sig == _fxPlace) return;
                _fxPlace = sig;
                var fxs = new FrameworkElement[] { _fxLayer, _fxTop, _inner };
                foreach (var e in fxs) ((Panel)VisualTreeHelper.GetParent(e))?.Children.Remove(e);
                int at = _root.Children.IndexOf(_noiseLayer) + 1;
                var host = (Panel)VisualTreeHelper.GetParent(_content);
                int ci = host.Children.IndexOf(_content) + 1;
                foreach (var e in fxs)
                {
                    if (up && !(keepBg && e == _fxLayer)) host.Children.Insert(ci++, e);
                    else _root.Children.Insert(at++, e);
                }
            }
            void Split(bool on)
            {
                if (on == _split) return;
                _split = on;
                UIElement[] upper = { _fill, _content, _runDot, _edge, _shade, _ring };
                foreach (var e in upper) ((Panel)VisualTreeHelper.GetParent(e))?.Children.Remove(e);
                foreach (var e in upper) (on ? _top : _root).Children.Add(e);
                _top.Clip = _root.Clip;
                _cacheBox.CacheMode = on ? new BitmapCache(VisualTreeHelper.GetDpi(this).DpiScaleX) : null;
            }
            // 꾸미기 층: 흐린 배경 → 색 → 효과(유리·입체) → ... → 테두리
            readonly System.Windows.Shapes.Rectangle _blurLayer = new() { IsHitTestVisible = false, Visibility = Visibility.Collapsed };
            readonly Border _bgLayer = new Border { IsHitTestVisible = false };
            readonly Border _fxLayer = new Border { IsHitTestVisible = false };
            readonly Border _fxTop = new Border { IsHitTestVisible = false };      // 윗면 반사·윗변 하이라이트
            readonly Border _inner = new Border { IsHitTestVisible = false };      // 빛남의 안쪽 빛
            readonly System.Windows.Shapes.Rectangle _noiseLayer = new() { IsHitTestVisible = false, Visibility = Visibility.Collapsed };
            System.Windows.Media.Imaging.BitmapSource _blurUsed;
            readonly Border _edge = new Border { IsHitTestVisible = false, Background = Brushes.Transparent };
            double _rad = 8, _blur; Rect _blurAt = Rect.Empty; string _decorSig;
            bool _liquid; System.Windows.Media.Imaging.WriteableBitmap _lgBmp;
            long _lgLast; DispatcherTimer _lgLater;
            readonly Border _shade = new Border { CornerRadius = new CornerRadius(8), Background = Brushes.Transparent, IsHitTestVisible = false };
            readonly Border _ring = new Border { CornerRadius = new CornerRadius(8), BorderThickness = new Thickness(2), IsHitTestVisible = false, Opacity = 0 };
            readonly Grid _content = new Grid { IsHitTestVisible = false };
            readonly Border _fill = new Border { VerticalAlignment = VerticalAlignment.Bottom, IsHitTestVisible = false, Height = 0 };
            readonly System.Windows.Shapes.Ellipse _runDot = new() { Width = 7, Height = 7, Fill = Hex("#3fbf6a"), HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top, Visibility = Visibility.Collapsed, IsHitTestVisible = false };
            readonly DispatcherTimer _repeat = new DispatcherTimer();
            readonly DispatcherTimer _holdTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
            readonly DispatcherTimer _dblTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(280) };
            readonly DispatcherTimer _arrTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(550) };   // 꾹 누르면 옮기기
            public int Pos => _pos;
            bool _down, _moved, _repeated, _held, _waitDouble;
            double _startY, _startX; int _startVol, _localVol = -1;

            /// 슬라이더를 위아래로 끄는 중
            public bool Sliding => _down && _moved && IsSlider;
            /// 끌어서 넘기기가 시작되면 누르기를 취소 (길게 누르기·계속 누르기·슬라이더 모두)
            public void CancelPress()
            {
                _down = false; _moved = false;
                _repeat.Stop(); _holdTimer.Stop(); _arrTimer.Stop();
                if (IsMouseCaptured) ReleaseMouseCapture();
                _shade.Background = Brushes.Transparent;
            }

            JsonNode A => Data["action"];
            bool IsSlider => A.Str("type") == "slider";
            bool Repeats => Data.Bool("repeat") && !IsSlider && !HasHold;
            bool HasDouble => Data["logic"]?["double"] is JsonObject;
            bool HasHold => Data["logic"]?["hold"] is JsonObject || Data.Str("id") == "__back"
                         || (A.Str("type") == "program" && A.Str("hold", "none") != "none");
            int Step => Math.Clamp(A.Int("step", 2), 1, 20);
            int CurVol => _localVol >= 0 ? _localVol : LevelOf(A);

            public void SetSize(double size)
            {
                if (Math.Abs(size - _size) < 0.5) return;
                _size = size;
                _rad = -1;
                _runDot.Margin = new Thickness(0, size * 0.08, size * 0.08, 0);
                Refresh();
            }

            public Key(DeckWindow w, JsonObject data, int pos)
            {
                _w = w; Data = data; _pos = pos;
                CornerRadius = new CornerRadius(8);
                Cursor = Cursors.Hand;
                _root.Children.Add(_blurLayer);
                _root.Children.Add(_bgLayer);
                _root.Children.Add(_noiseLayer);
                _root.Children.Add(_fxLayer);
                _root.Children.Add(_fxTop);
                _root.Children.Add(_inner);
                RenderOptions.SetBitmapScalingMode(_blurLayer, BitmapScalingMode.HighQuality);
                _root.Children.Add(_fill);
                _root.Children.Add(_content);
                _root.Children.Add(_runDot);
                _root.Children.Add(_edge);
                _root.Children.Add(_shade);
                _root.Children.Add(_ring);
                LayoutUpdated += (s, e) => UpdateBlur();
                _shell.Child = _root;
                _cacheBox.Child = _shell;
                _stack.Children.Add(_cacheBox);
                _stack.Children.Add(_top);
                Child = _stack;
                if (IsSlider) Cursor = Cursors.SizeNS;
                AllowDrop = pos >= 0;

                Unloaded += (s, e) => { _repeat.Stop(); _holdTimer.Stop(); _dblTimer.Stop(); _arrTimer.Stop(); _down = false; };
                _arrTimer.Tick += (s, e) =>
                {
                    _arrTimer.Stop();
                    if (!_down || (GetAsyncKeyState(0x01) & 0x8000) == 0) return;
                    _down = false; _repeat.Stop(); _holdTimer.Stop();
                    if (IsMouseCaptured) ReleaseMouseCapture();
                    _shade.Background = Brushes.Transparent;
                    _w.EnterArrange();
                    _w.StartDrag(this);
                };
                _repeat.Tick += (s, e) =>
                {
                    if (!_down || !IsLoaded || (GetAsyncKeyState(0x01) & 0x8000) == 0) { _repeat.Stop(); _down = false; return; }
                    _repeated = true;
                    _repeat.Interval = TimeSpan.FromMilliseconds(Math.Clamp(_repeat.Interval.TotalMilliseconds * 0.8, 45, 130));
                    _w.PressQuiet(this);
                };
                // 길게 누르기 (Key Logic)
                _holdTimer.Tick += (s, e) =>
                {
                    _holdTimer.Stop();
                    if (!_down || (GetAsyncKeyState(0x01) & 0x8000) == 0) return;
                    _held = true;
                    _w.Press(this, "hold");
                };
                // 두 번 누르기를 기다렸는데 안 옴 → 한 번 누르기
                _dblTimer.Tick += (s, e) => { _dblTimer.Stop(); if (_waitDouble) { _waitDouble = false; _w.Press(this, "press"); } };

                MouseEnter += (s, e) => { _w.ArrHover(this, true); if (!State.IsOff(Data)) _shade.Background = new SolidColorBrush(Color.FromArgb(18, 255, 255, 255)); };
                MouseLeave += (s, e) => { _w.ArrHover(this, false); if (IsMouseCaptured) return; _down = false; _repeat.Stop(); _holdTimer.Stop(); _arrTimer.Stop(); _shade.Background = Brushes.Transparent; };
                MouseLeftButtonDown += (s, e) =>
                {
                    e.Handled = true;
                    // 옮기는 중: 누르면 바로 끌기 (누르기 동작은 안 함)
                    if (_w.Arranging) { if (_w.Movable(this)) _w.StartDrag(this); else _w.ExitArrangePublic(); return; }
                    if (State.IsOff(Data)) return;
                    if (_w.CanArrange(this) && !HasHold && !Repeats)
                    {
                        var ap = e.GetPosition(this); _startX = ap.X; _startY = ap.Y;
                        _arrTimer.Start();
                    }
                    _down = true; _moved = false; _repeated = false; _held = false;
                    _shade.Background = new SolidColorBrush(Color.FromArgb(70, 0, 0, 0));
                    if (IsSlider) { CaptureMouse(); var sp = e.GetPosition(this); _startY = sp.Y; _startX = sp.X; _startVol = Math.Max(0, CurVol); }
                    else if (HasHold) _holdTimer.Start();
                    else if (Repeats) { _repeat.Interval = TimeSpan.FromMilliseconds(400); _repeat.Start(); }
                };
                MouseMove += (s, e) =>
                {
                    if (_w.ArrKey == this) { _w.DragMove(e); return; }
                    if (_down && _arrTimer.IsEnabled)
                    {
                        var am = e.GetPosition(this);
                        if (Math.Abs(am.X - _startX) > 8 || Math.Abs(am.Y - _startY) > 8) _arrTimer.Stop();
                    }
                    if (!_down || !IsSlider || !IsMouseCaptured) return;
                    var mp = e.GetPosition(this);
                    double dy = _startY - mp.Y, dx = mp.X - _startX;
                    if (!_moved)
                    {
                        // 방향을 먼저 봄: 위아래면 슬라이더 조절, 옆이면 페이지 넘기기에 양보
                        if (Math.Abs(dx) < 8 && Math.Abs(dy) < 8) return;
                        if (Math.Abs(dx) >= Math.Abs(dy)) { CancelPress(); return; }
                    }
                    _moved = true;
                    var v = Math.Clamp((int)Math.Round(_startVol + dy * 100 / (_size * 2)), 0, 100);
                    if (v != _localVol) { _localVol = v; Refresh(); _w.QueueLevel((JsonObject)A, v); }
                };
                MouseLeftButtonUp += (s, e) =>
                {
                    e.Handled = true;
                    if (_w.ArrKey == this) { _w.DragEnd(); return; }
                    _repeat.Stop(); _holdTimer.Stop(); _arrTimer.Stop();
                    if (IsMouseCaptured) ReleaseMouseCapture();
                    _shade.Background = new SolidColorBrush(Color.FromArgb(18, 255, 255, 255));
                    var wasDown = _down; _down = false;
                    if (!wasDown) return;
                    if (IsSlider && _moved) { ResetLocalSoon(); return; }
                    if (_repeated || _held) return;
                    if (HasDouble)
                    {
                        if (_waitDouble) { _waitDouble = false; _dblTimer.Stop(); _w.Press(this, "double"); }
                        else { _waitDouble = true; _dblTimer.Start(); }
                        return;
                    }
                    _w.Press(this, "press");
                };
                MouseRightButtonUp += (s, e) => { e.Handled = true; _w.ShowMenu(_pos, _pos >= 0 ? Data : null); };
                MouseWheel += (s, e) =>
                {
                    if (!IsSlider || State.IsOff(Data) || _w.ArrKey == this) return;
                    e.Handled = true;
                    var v = Math.Clamp(Math.Max(0, CurVol) + (e.Delta > 0 ? Step : -Step), 0, 100);
                    _localVol = v; Refresh(); _w.QueueLevel((JsonObject)A, v);
                    ResetLocalSoon();
                };
                DragOver += (s, e) => { e.Effects = _pos >= 0 && ImageFile(e) != null ? DragDropEffects.Copy : DragDropEffects.None; e.Handled = true; };
                Drop += (s, e) => { var f = ImageFile(e); if (f != null && _pos >= 0) _w.ImageTo(_pos, f); e.Handled = true; };
            }

            /// 한글은 WPF가 아무 글자 사이에서나 줄을 바꿔서 '해/제'처럼 잘림 → 띄어쓰기에서만 줄을 바꾸고,
            /// 한 단어가 칸보다 길면 줄 바꾸지 않고 글자를 조금 줄임 (최대 2줄)
            void FitLabel(TextBlock t)
            {
                var text = t.Text ?? "";
                if (text == "") return;
                double maxW = t.MaxWidth, fs = t.FontSize;
                double ppd = VisualTreeHelper.GetDpi(_w).PixelsPerDip;
                var tf = new Typeface(t.FontFamily ?? _w.FontFamily, t.FontStyle, t.FontWeight, FontStretches.Normal);
                double W(string x, double size) =>
                    new FormattedText(x, System.Globalization.CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, tf, size, Brushes.White, ppd).WidthIncludingTrailingWhitespace;
                List<string> Wrap(double size)
                {
                    var lines = new List<string>();
                    foreach (var para in text.Replace("\r", "").Split('\n'))
                    {
                        var cur = "";
                        foreach (var word in para.Split(' ', StringSplitOptions.RemoveEmptyEntries))
                        {
                            var tryLine = cur == "" ? word : cur + " " + word;
                            if (cur != "" && W(tryLine, size) > maxW) { lines.Add(cur); cur = word; }
                            else cur = tryLine;
                        }
                        lines.Add(cur);
                    }
                    return lines;
                }
                for (double size = fs; size >= 8; size -= 0.5)
                {
                    var lines = Wrap(size);
                    if (lines.Count <= 2 && lines.All(l => W(l, size) <= maxW))
                    {
                        t.FontSize = size;
                        t.Text = string.Join("\n", lines);
                        t.TextWrapping = TextWrapping.NoWrap;
                        return;
                    }
                }
                t.FontSize = 8;   // 그래도 안 맞으면 예전처럼 (글자 단위로 줄바꿈)
            }

            static string MonitorName(JsonNode a)
            {
                if (a.Str("type") == "stat" && a.Str("show") is "output" or "input") return a.Str("show") == "output" ? "출력 장치" : "입력 장치";
                if (a.Str("type") == "slider" && a.Str("target") is "" or "output") return KeyItem.DevShort(State.Current["output"]?.GetValue<string>());
                if (a.Str("type") == "slider" && a.Str("target") == "mic") return KeyItem.DevShort(State.Current["input"]?.GetValue<string>());
                if (a.Str("type") != "slider" || (a.Str("target") != "brightness" && a.Str("target") != "contrast")) return "";
                var mon = a.Str("monitor", "all");
                if (mon == "all" || mon == "") return "";
                return State.Current["monNames"]?[mon]?.GetValue<string>() ?? "";
            }

            DispatcherTimer _localReset;
            void ResetLocalSoon()
            {
                _localReset?.Stop();
                _localReset = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(800) };
                _localReset.Tick += (o, a) => { _localReset.Stop(); if (!_down) { _localVol = -1; Refresh(); } };
                _localReset.Start();
            }

            static bool Light(Color c) => (0.299 * c.R + 0.587 * c.G + 0.114 * c.B) / 255 > 0.62;

            static Color WithA(Color c, double a) => Color.FromArgb((byte)Math.Clamp(a * 255, 0, 255), c.R, c.G, c.B);

            /// 버튼 꾸미기: 전체 투명도, 둥글기, 두 색, 유리·입체·빛남·흐린 반투명, 그림자, 테두리
            void ApplyDecor(JsonObject b, bool transparent, Color bg, int bgA)
            {
                string fx = b.Str("fx"); if (fx == "shine") fx = "soft";   // 반짝임은 없앰 → 부드러움으로
                fx = fx switch { "glassin" or "lens" or "ice" or "gem" => "glass", "gel" or "acrylic" => "soft", _ => fx };   // 새 효과는 그래픽카드 창에서만, 예비 창은 비슷한 것으로
                _liquid = fx == "liquid";
                if (!_liquid && _lgBmp != null) { _lgBmp = null; _blurUsed = null; }   // 굴절 그림을 쓰던 층은 새로 깔게
                int sh = Math.Clamp(b.Int("shadow", 0), 0, 100), bw = Math.Clamp(b.Int("border", 0), 0, 8);
                _blur = Math.Clamp(b.Int("blur", 0), 0, 40);
                double a = bgA / 100.0;
                // 둥글기
                var rv = b["radius"];
                double rad = rv != null && rv.ToString() != "" ? _size * Math.Clamp(b.Int("radius", 9), 0, 50) / 100.0 : Math.Clamp(_size * 0.1, 4, 12);
                if (Math.Abs(rad - _rad) > 0.01)
                {
                    _rad = rad;
                    var r = new CornerRadius(rad);
                    CornerRadius = r; _shade.CornerRadius = r; _ring.CornerRadius = r; _bgLayer.CornerRadius = r; _fxLayer.CornerRadius = r; _edge.CornerRadius = r; _fxTop.CornerRadius = r; _inner.CornerRadius = r;
                    _root.Clip = new RectangleGeometry(new Rect(0, 0, _size, _size), rad, rad);
                    _top.Clip = _root.Clip;
                }
                // 색
                if (transparent) _bgLayer.Background = null;
                else _bgLayer.Background = new SolidColorBrush(WithA(bg, a));
                static LinearGradientBrush Grad(Point a, Point b, params (Color c, double at)[] stops)
                {
                    var g = new LinearGradientBrush { StartPoint = a, EndPoint = b };
                    foreach (var (c, at) in stops) g.GradientStops.Add(new GradientStop(c, at));
                    g.Freeze();
                    return g;
                }
                static Color W(double al) => Color.FromArgb((byte)(al * 255), 255, 255, 255);
                static Color K(double al) => Color.FromArgb((byte)(al * 255), 0, 0, 0);
                Point top = new(0.5, 0), bottom = new(0.5, 1);
                _fxLayer.Background = null; _fxLayer.BorderThickness = new Thickness(0);
                _fxTop.Background = null; _fxTop.BorderBrush = null; _fxTop.BorderThickness = new Thickness(0);
                _inner.Background = null; _inner.BorderThickness = new Thickness(0); _inner.BorderBrush = null;
                _noiseLayer.Visibility = fx == "frost" ? Visibility.Visible : Visibility.Collapsed;
                if (_noiseLayer.Visibility == Visibility.Visible) _noiseLayer.Fill = Noise;
                // 효과 덧칠 (웹과 같은 모양)
                if (fx == "glass")
                {
                    // 왼쪽 위에서 비추는 부드러운 빛 + 아래쪽 그늘 + 가장자리 빛 (줄무늬 없이)
                    var rg = new RadialGradientBrush { GradientOrigin = new Point(0.15, 0), Center = new Point(0.15, 0), RadiusX = 1.3, RadiusY = 0.9 };
                    rg.GradientStops.Add(new GradientStop(W(.30), 0)); rg.GradientStops.Add(new GradientStop(W(.06), .45)); rg.GradientStops.Add(new GradientStop(W(0), .6));
                    rg.Freeze();
                    _fxLayer.Background = rg;
                    _fxTop.Background = Grad(top, bottom, (W(0), .55), (K(.14), 1));
                    _fxTop.BorderThickness = new Thickness(1);
                    _fxTop.BorderBrush = Grad(top, bottom, (W(.55), 0), (W(.14), .12), (W(.12), 1));
                    _inner.Background = Grad(top, bottom, (K(0), .72), (K(.22), 1));
                }
                else if (fx == "liquid")
                {
                    // 리퀴드 글래스: 위쪽 넓은 반사 + 왼쪽 위(강)·오른쪽 아래(약) 가장자리 반짝임 + 가장자리 안쪽 빛 + 아래 옅은 그늘
                    var sheen = new RadialGradientBrush { GradientOrigin = new Point(0.3, -0.08), Center = new Point(0.3, -0.08), RadiusX = 1.2, RadiusY = 0.75 };
                    sheen.GradientStops.Add(new GradientStop(W(.26), 0)); sheen.GradientStops.Add(new GradientStop(W(.05), .5)); sheen.GradientStops.Add(new GradientStop(W(0), .62));
                    sheen.Freeze();
                    _fxLayer.Background = sheen;
                    _fxTop.Background = Grad(top, bottom, (K(0), .6), (K(.12), 1));
                    _fxTop.BorderThickness = new Thickness(1.5);
                    _fxTop.BorderBrush = Grad(new Point(0, 0), new Point(1, 1), (W(.8), 0), (W(.2), .28), (W(.06), .6), (W(.42), 1));
                    var rim = new RadialGradientBrush { RadiusX = 0.72, RadiusY = 0.72 };
                    rim.GradientStops.Add(new GradientStop(W(0), .62)); rim.GradientStops.Add(new GradientStop(W(.14), 1));
                    rim.Freeze();
                    _inner.Background = rim;
                }
                else if (fx == "frost")
                {
                    _fxTop.Background = Grad(top, bottom, (W(.08), 0), (W(0), .6));
                    _fxTop.BorderThickness = new Thickness(1);
                    _fxTop.BorderBrush = Grad(top, bottom, (W(.22), 0), (W(.07), .12), (W(.07), 1));
                }
                else if (fx == "bevel")
                {
                    // 위가 밝고 아래가 어두운 매끈한 곡면 (가운데 끊김 없이)
                    _fxLayer.Background = Grad(top, bottom, (W(.22), 0), (W(.05), .4), (K(.06), .7), (K(.24), 1));
                    _fxTop.BorderThickness = new Thickness(1, 1, 1, 3);
                    _fxTop.BorderBrush = Grad(top, bottom, (W(.38), 0), (K(.18), .5), (K(.28), 1));
                }
                else if (fx == "soft")
                {
                    // 말랑하게 볼록: 왼쪽 위 빛, 오른쪽 아래 그늘
                    _fxLayer.Background = Grad(new Point(0, 0), new Point(1, 1), (W(.16), 0), (W(0), .45), (K(0), .55), (K(.22), 1));
                    _fxTop.BorderThickness = new Thickness(2, 2, 0, 0);
                    _fxTop.BorderBrush = new SolidColorBrush(W(.12));
                    _inner.BorderThickness = new Thickness(0, 0, 3, 3);
                    _inner.BorderBrush = new SolidColorBrush(K(.18));
                }
                else if (fx == "metal")
                {
                    // 빛 띠가 위아래로 지나가는 매끈한 금속 + 윗변 반사 + 얇은 테
                    _fxLayer.Background = Grad(top, bottom, (W(.42), 0), (W(.08), .3), (K(.12), .48), (W(.14), .68), (K(.24), 1));
                    _fxTop.BorderThickness = new Thickness(1);
                    _fxTop.BorderBrush = Grad(top, bottom, (W(.7), 0), (K(.35), .06), (K(.35), .94), (K(.45), 1));
                }
                else if (fx == "neon")
                {
                    _fxLayer.Background = new SolidColorBrush(Color.FromArgb(184, 8, 8, 10));
                }
                else if (fx == "shine")
                {
                    // 살짝 볼록한 바탕 + 빛줄기가 4.5초마다 한 번 훑고 지나감
                    _fxLayer.Background = Grad(top, bottom, (W(.14), 0), (W(0), .5), (K(.14), 1));
                    var sweep = new TranslateTransform(-1.3, 0);
                    var sb = new LinearGradientBrush { StartPoint = new Point(0, 0.3), EndPoint = new Point(1, 0.7), RelativeTransform = sweep };
                    sb.GradientStops.Add(new GradientStop(W(0), .35)); sb.GradientStops.Add(new GradientStop(W(.28), .48));
                    sb.GradientStops.Add(new GradientStop(W(.05), .55)); sb.GradientStops.Add(new GradientStop(W(0), .62));
                    _fxTop.Background = sb;
                    _fxTop.BorderThickness = new Thickness(0, 1, 0, 0);
                    _fxTop.BorderBrush = new SolidColorBrush(W(.35));
                    var an = new DoubleAnimationUsingKeyFrames { RepeatBehavior = RepeatBehavior.Forever, Duration = TimeSpan.FromSeconds(4.5) };
                    an.KeyFrames.Add(new DiscreteDoubleKeyFrame(-1.3, KeyTime.FromTimeSpan(TimeSpan.Zero)));
                    an.KeyFrames.Add(new DiscreteDoubleKeyFrame(-1.3, KeyTime.FromTimeSpan(TimeSpan.FromSeconds(2.4))));
                    an.KeyFrames.Add(new EasingDoubleKeyFrame(1.3, KeyTime.FromTimeSpan(TimeSpan.FromSeconds(3.8)), new SineEase { EasingMode = EasingMode.EaseInOut }));
                    an.KeyFrames.Add(new DiscreteDoubleKeyFrame(1.3, KeyTime.FromTimeSpan(TimeSpan.FromSeconds(4.5))));
                    sweep.BeginAnimation(TranslateTransform.XProperty, an);
                }
                // 테두리: 유리·흐림은 빛 받는 쪽이 밝은 그라데이션, 나머지는 한 색
                var bc = HexOr(b.Str("borderColor"), Brushes.White).Color;
                // 빛남·네온 색: 정한 색 → 버튼 색 → 흰색
                var gc = b.Str("borderColor") != "" ? bc : transparent ? Colors.White : bg;
                _edge.BorderThickness = new Thickness(fx == "neon" ? Math.Max(bw, 2) : bw);
                _edge.BorderBrush = fx == "neon" ? new SolidColorBrush(gc)
                    : bw <= 0 ? null
                    : fx is "glass" or "frost" ? Grad(new Point(0.3, 0), new Point(0.7, 1), (WithA(bc, .65), 0), (WithA(bc, .14), .42), (WithA(bc, .05), .62), (WithA(bc, .32), 1))
                    : new SolidColorBrush(bc);
                // 전체 투명도: 바탕 층에만 (아이콘·글씨는 그대로). Key.Opacity는 꺼짐·옮기기에서 따로 씀
                double ko = _w.Op("key");   // 버튼 투명도는 버튼판 설정(불투명도 → 버튼) 하나로
                _blurLayer.Opacity = _bgLayer.Opacity = _fxLayer.Opacity = _edge.Opacity = _fxTop.Opacity = _inner.Opacity = _noiseLayer.Opacity = ko;
                _blurLayer.Opacity = ko * _w.Op("bg");   // 흐림은 배경을 잘라 쓰니 배경 불투명도도 따라감
                // 그림자 / 빛남
                if (fx is "glow" or "neon")
                {
                    bool neon = fx == "neon";
                    _shell.Effect = new System.Windows.Media.Effects.DropShadowEffect { Color = gc, ShadowDepth = 0, BlurRadius = (neon ? 10 : 8) + sh * (neon ? 0.3 : 0.3), Opacity = (neon ? 0.9 : 0.8) * ko, RenderingBias = System.Windows.Media.Effects.RenderingBias.Quality };
                    var rg = new RadialGradientBrush { RadiusX = 0.62, RadiusY = 0.62 };
                    rg.GradientStops.Add(new GradientStop(WithA(gc, 0), neon ? 0.45 : 0.55));
                    rg.GradientStops.Add(new GradientStop(WithA(gc, neon ? .55 : .3), 1));
                    _inner.Background = rg;
                    if (!neon) { _fxTop.BorderThickness = new Thickness(0, 1, 0, 0); _fxTop.BorderBrush = new SolidColorBrush(W(.25)); }
                }
                else if (sh > 0)
                    _shell.Effect = new System.Windows.Media.Effects.DropShadowEffect { Color = Colors.Black, Direction = 270, ShadowDepth = sh * 0.08, BlurRadius = sh * 0.3, Opacity = sh / 100.0 * 0.7 * ko, RenderingBias = System.Windows.Media.Effects.RenderingBias.Quality };
                else _shell.Effect = null;
                // 효과 종류·흐림·둥글기가 바뀐 때만 흐림·굴절을 새로 (창 크기만 바뀌면 만들어 둔 그림을 늘려 씀)
                var ds = $"{fx}|{_blur}|{(int)Math.Round(Math.Clamp(_rad / _size * 100, 0, 50))}";
                if (ds != _decorSig) { _decorSig = ds; _blurAt = Rect.Empty; }
                UpdateBlur();
            }

            /// 넘길 때 미리 보이는 옆 장의 키는 그 장의 배경을 씀 (null이면 창 배경)
            public Image BgRef;
            public bool HasBlur => _blur > 0 || _liquid;

            /// 흐림: 미리 흐려 둔 배경에서 이 버튼 자리만 잘라 깔기 (웹의 backdrop-filter 대신)
            static bool Near(Rect a, Rect b, double tol) => !b.IsEmpty && Math.Abs(a.X - b.X) < tol && Math.Abs(a.Y - b.Y) < tol && Math.Abs(a.Width - b.Width) < tol && Math.Abs(a.Height - b.Height) < tol;
            public void UpdateBlur()
            {
                if (_w._sizing || _w._relayout) return;   // 크기 바꾸는 중(버튼·배경 자리가 아직 엇갈림)엔 안 함 — 다 놓인 뒤 한 번   // 창 크기 끄는 중엔 흐림·굴절 다시 계산 안 함 (놓으면 다시 그림)
                var bgi = BgRef ?? _w._bgImage;
                // IsLoaded는 첫 화면을 그린 뒤에야 켜져서, 그걸 기다리면 새로 만든 버튼이 한 번 흐림 없이 보였다가 바뀜 → 크기만 정해지면 바로
                if ((_blur <= 0 && !_liquid) || _size <= 0 || bgi.Visibility != Visibility.Visible || bgi.Source == null || bgi.ActualWidth <= 0 || bgi.ActualHeight <= 0)
                {
                    if (_blurLayer.Visibility != Visibility.Collapsed) _blurLayer.Visibility = Visibility.Collapsed;
                    return;
                }
                var src = _w.BlurredBg(bgi, Math.Max(_liquid ? 1 : 0, (int)_blur));
                if (src == null) { _w._blurWaiters.Add(this); return; }
                Point p;
                try { p = TranslatePoint(new Point(0, 0), bgi); } catch { return; }
                double sx = src.PixelWidth / bgi.ActualWidth, sy = src.PixelHeight / bgi.ActualHeight;
                var at = new Rect(p.X * sx, p.Y * sy, _size * sx, _size * sy);
                if (ReferenceEquals(src, _blurUsed) && _blurLayer.Visibility == Visibility.Visible
                    && Near(at, _blurAt, Math.Max(2, _blurAt.Width * 0.03))) return;   // 창 크기만 바뀜: 만들어 둔 그림 그대로 늘려 씀
                if (_liquid)
                {
                    // 넘기는 동안 매 화면마다 불림 → 초당 30번까지만 새로 그리고, 멈추면 마지막 자리로 한 번 더
                    long now = Environment.TickCount64;
                    if (now - _lgLast < 33)
                    {
                        _lgLater ??= new DispatcherTimer(TimeSpan.FromMilliseconds(40), DispatcherPriority.Render, (s, e) => { _lgLater.Stop(); UpdateBlur(); }, Dispatcher);
                        _lgLater.Stop(); _lgLater.Start();
                        return;
                    }
                    _lgLast = now;
                    _blurAt = at;
                    // 굴절: 버튼 크기와 상관없이 512로 한 번 그려 두고 늘려 씀 (창 크기를 바꿔도 다시 안 그림)
                    const int n = 512;
                    int rp = (int)Math.Round(Math.Clamp(_rad / _size * 100, 0, 50));
                    if (_lgBmp == null || _lgBmp.PixelWidth != n) _lgBmp = new System.Windows.Media.Imaging.WriteableBitmap(n, n, 96, 96, PixelFormats.Pbgra32, null);
                    Refract(src, at, n, rp, _lgBmp);
                    if (!(_blurLayer.Fill is ImageBrush lb && ReferenceEquals(lb.ImageSource, _lgBmp)))
                    {
                        _blurLayer.Margin = new Thickness(0);
                        _blurLayer.Effect = null;
                        _blurLayer.Fill = new ImageBrush(_lgBmp) { Stretch = Stretch.Fill };
                        RenderOptions.SetBitmapScalingMode(_blurLayer, BitmapScalingMode.HighQuality);   // 512를 버튼 크기로 부드럽게 줄임
                    }
                    _blurUsed = src;
                    _blurLayer.Visibility = Visibility.Visible;
                    return;
                }
                _blurAt = at;
                // 같은 그림이면 자르는 자리만 옮김 (넘기는 동안 매 화면마다 불려도 가볍게)
                if (ReferenceEquals(src, _blurUsed) && _blurLayer.Fill is ImageBrush ib && !ib.IsFrozen) ib.Viewbox = at;
                else
                {
                    _blurLayer.Margin = new Thickness(0);
                    _blurLayer.Effect = null;
                    _blurLayer.Fill = new ImageBrush(src) { ViewboxUnits = BrushMappingMode.Absolute, Viewbox = at, Stretch = Stretch.Fill };
                }
                _blurUsed = src;
                _blurLayer.Visibility = Visibility.Visible;
            }

            /// 상태(켜짐·연결·볼륨 등)에 따라 정해지는 모양
            (bool on, bool off, string icon, string image, string color, string label) Resolve()
            {
                var b = Data;
                var st = b["state"];
                bool on = st != null && State.IsOn(b);
                bool off = State.IsOff(b);
                string icon = b.Str("icon"), image = b.Str("image"), color = b.Str("color", Defaults.KeyColor), label = b.Str("label");
                if (on)
                {
                    if (st.Str("icon") != "") icon = st.Str("icon");   // 상태 2 아이콘은 그림이 없을 때만 보임 (넣은 그림은 그대로)
                    if (st.Str("image") != "") image = st.Str("image");
                    if (st.Str("color") != "") color = st.Str("color");
                    if (st.Str("label") != "") label = st.Str("label");
                }
                if (!(on && st.Str("label") != "")) label = Labels.Auto(label, b);
                label = Labels.Fill(label, b, IsSlider ? CurVol : -1, _w.PageIndexLabel());
                // 모든 모니터를 같이 바꾸는 밝기·명암 버튼은 이름 앞에 '전체' (모니터별 버튼과 헷갈리지 않게)
                if (IsSlider && (A.Str("target") == "brightness" || A.Str("target") == "contrast") && A.Str("monitor", "all") is "all" or "" && label != "" && !label.StartsWith("전체")) label = "전체 " + label;
                return (on, off, icon, image, color, label);
            }

            string StateSig()
            {
                var r = Resolve();
                return $"{r.on}|{r.off}|{r.icon}|{r.image}|{r.color}|{r.label}|{State.Current["run"]?[Data.Str("id")] != null}|{State.StatusRing(Data)}|{(IsSlider ? CurVol : -1)}|{MonitorName(A)}";
            }
            string _stSig;

            /// 상태가 바뀌었을 때: 이 버튼 모양에 영향이 있을 때만 다시 그림
            /// (볼륨 한 칸 바뀔 때마다 모든 버튼의 효과·글자·GIF를 새로 만들면 무거움)
            public void RefreshState() { if (StateSig() != _stSig) Refresh(); }

            public void Refresh()
            {
                if (_size <= 0) return;
                _stSig = StateSig();
                var b = Data;
                var (on, off, icon, image, color, label) = Resolve();
                bool transparent = string.IsNullOrEmpty(color);
                var bg = transparent ? Hex(Defaults.KeyColor) : Hex(color);
                int bgA = Math.Clamp(b.Int("bgOpacity", 100), 0, 100);
                Background = Brushes.Transparent;   // 누를 수 있게만. 색은 _bgLayer가
                ApplyDecor(b, transparent, bg.Color, bgA);
                var bgi = _w._bgImage;
                var bsrc = bgi?.Source as System.Windows.Media.Imaging.BitmapSource;
                double bgo = _w.Op("bg");
                double bgRelX = 0, bgRelY = 0, bgW = 0, bgH = 0;
                if (bsrc != null && bgi != null && _w._area.ActualWidth > 0 && _w._area.ActualHeight > 0 && IsLoaded)
                {
                    try
                    {
                        var pt = TranslatePoint(new Point(0, 0), _w._area);
                        bgRelX = pt.X; bgRelY = pt.Y; bgW = _w._area.ActualWidth; bgH = _w._area.ActualHeight;
                    }
                    catch { }
                }
                double iz = Math.Clamp(b.Int("imageZoom", 100), 20, 500) / 100.0;
                double ix = Math.Clamp(b.Num("imageX", 0), -400, 400) / 100.0, iy = Math.Clamp(b.Num("imageY", 0), -400, 400) / 100.0;
                bool cover = b.Str("imageFit") == "cover" && image != "";
                double imgOpacity = _w.Op("image");   // 그림 불투명도는 버튼판 설정 하나로
                double textOpacity = _w.Op("text");
                var labelPos = b.Str("labelPos", "below");
                var imgFile = image != "" ? Paths.IconFile(image) : null;
                var btnBmp = imgFile != null && !imgFile.EndsWith(".svg", StringComparison.OrdinalIgnoreCase) ? Icons.StillOf(imgFile) : null;
                var bdw = Icons.Backdrop(
                    bsrc, bgRelX, bgRelY, bgW, bgH, bgo,
                    bg.Color, transparent, bgA / 100.0, _w.Op("key"), b.Str("fx") == "neon",
                    btnBmp, cover, imgOpacity, iz, ix, iy, labelPos,
                    b["labelX"]?.GetValue<double>() ?? 50, b["labelY"]?.GetValue<double>() ?? 50, Labels.IsStatPanel(A));
                var auto = Hex(Icons.AutoText(bdw).fg);
                var iconBrush = HexOr(b.Str("iconColor"), auto);
                var g = _w._cfg["settings"] as JsonObject ?? new JsonObject();   // 전체 설정 '모든 버튼 글자'
                var textBrush = HexOr(b.Str("labelColor"), HexOr(g.Str("fontColor"), auto));
                double iconScale = 1;   // 아이콘 크기는 창(버튼) 크기로만
                double labelScale = ((b["action"] as JsonObject)?.Str("type") == "pageIndicator" ? Math.Clamp(b.Int("labelSize", 100), 50, 180) / 100.0 : 1)
                    * Math.Clamp(g.Int("fontSize", 100), 60, 160) / 100.0;   // 글자 크기·굵기는 전체 설정만 (페이지 번호만 크게)
                bool showLabel = _w._cfg["settings"].Bool("showLabels", true) && !b.Bool("hideLabel") && label != "" && _size >= 40;
                Opacity = off ? 0.32 : 1;
                Cursor = off ? Cursors.Arrow : IsSlider ? Cursors.SizeNS : Cursors.Hand;
                _runDot.Visibility = State.Current["run"]?[b.Str("id")] != null ? Visibility.Visible : Visibility.Collapsed;
                var ring = State.StatusRing(b);
                if (ring != null) { _edge.BorderBrush = Hex(ring); _edge.BorderThickness = new Thickness(2.5); _edge.Opacity = 1; }

                if (IsSlider)
                {
                    // 게이지: 남은 위쪽을 어둡게 (0%면 전부 어둡고 100%면 그대로)
                    _fill.VerticalAlignment = VerticalAlignment.Top;
                    _fill.Height = CurVol >= 0 ? (100 - Math.Min(100, CurVol)) / 100.0 * _size : 0;
                    _fill.Background = new SolidColorBrush(Color.FromArgb(128, 0, 0, 0));
                    _fill.BorderBrush = new SolidColorBrush(Color.FromArgb(102, 255, 255, 255));
                    _fill.BorderThickness = new Thickness(0, 0, 0, CurVol > 0 && CurVol < 100 ? 1.5 : 0);
                }
                else { _fill.Height = 0; _fill.VerticalAlignment = VerticalAlignment.Bottom; }

                _content.Children.Clear();
                // 밝기·명암 버튼: 어느 모니터인지 위에 작게 (제품명)
                var monName = MonitorName(A);
                if (monName != "" && _size >= 48)
                    _content.Children.Add(new TextBlock
                    {
                        Text = monName, Foreground = textBrush, Opacity = 0.6 * textOpacity, FontSize = Math.Clamp(_size * 0.095, 7, 12),
                        HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Top,
                        Margin = new Thickness(4, _size * 0.045, 4, 0), TextTrimming = TextTrimming.CharacterEllipsis, MaxWidth = _size - 8,
                    });
                TextBlock MakeLabel()
                {
                    var t = new TextBlock
                    {
                        Text = label, Foreground = textBrush, FontSize = Math.Clamp(_size * 0.14 * labelScale, 8, 30), TextAlignment = TextAlignment.Center,
                        TextWrapping = TextWrapping.Wrap, MaxHeight = _size * 0.5, TextTrimming = TextTrimming.CharacterEllipsis,
                        MaxWidth = _size - 8, HorizontalAlignment = HorizontalAlignment.Center,
                        FontWeight = g.Bool("fontBold") ? FontWeights.Bold : FontWeights.Medium,
                        FontStyle = FontStyles.Normal,
                    };
                    
                    t.Opacity = textOpacity;
                    var font = g.Str("font");
                    if (font != "") t.FontFamily = KeyFont(font);
                    FitLabel(t);
                    return t;
                }

                // 이미지 크기·위치 (설정 칸의 이미지 크기 50~300%, 좌우·위아래 -50~50%)
                void Place(FrameworkElement el)
                {
                    if (iz == 1 && ix == 0 && iy == 0) return;
                    // 꽉 채우기: 네모로 잘린 그림을 옮기지 않고, 그림 붓(brush)을 옮겨서 잘렸던 부분이 보이게 (웹과 같게).
                    // 버튼을 항상 다 덮도록 확대는 100% 이상, 옮기기는 그림 끝이 버튼 안으로 안 들어오게
                    if (el is Border bd && bd.Background is ImageBrush ib && ib.ImageSource is System.Windows.Media.Imaging.BitmapSource src && src.PixelWidth > 0 && src.PixelHeight > 0)
                    {
                        // 붓을 옮기면 네모 밖으로 넘친 부분이 이미 잘려 있어서 빈 곳이 생김 → 그림에서 보여 줄 영역(Viewbox)을 고름
                        double z = Math.Max(1, iz), rw = Math.Max(1, (double)src.PixelWidth / src.PixelHeight), rh = Math.Max(1, (double)src.PixelHeight / src.PixelWidth);
                        double wf = 1 / (rw * z), hf = 1 / (rh * z);   // 버튼에 보이는 부분 = 그림의 이만큼 (0~1)
                        double cx = Math.Clamp(0.5 - ix / (rw * z), wf / 2, 1 - wf / 2), cy = Math.Clamp(0.5 - iy / (rh * z), hf / 2, 1 - hf / 2);
                        ib.Stretch = Stretch.Fill;
                        ib.ViewboxUnits = BrushMappingMode.RelativeToBoundingBox;
                        ib.Viewbox = new Rect(cx - wf / 2, cy - hf / 2, wf, hf);
                        return;
                    }
                    var tg = new TransformGroup();
                    tg.Children.Add(new ScaleTransform(iz, iz));
                    tg.Children.Add(new TranslateTransform(ix * el.Width, iy * el.Height));
                    el.RenderTransformOrigin = new Point(0.5, 0.5);
                    el.RenderTransform = tg;
                }
                if (cover)
                {
                    var img = Icons.FromImage(image, _size, cover: true);
                    if (img != null) { img.Opacity = imgOpacity; Place(img); _content.Children.Add(img); }
                }

                bool stacked = showLabel && labelPos == "below" && !cover;
                double isz = (stacked ? _size * 0.38 : _size * 0.5) * iconScale;
                FrameworkElement ic = null;
                if (!cover)
                {
                    ic = image != "" ? Icons.FromImage(image, (stacked ? _size * 0.46 : _size * 0.66) * iconScale) : null;
                    if (ic != null) { ic.Opacity = imgOpacity; Place(ic); }
                    if (ic == null)
                    {
                        ic = Icons.Make(icon, iconBrush, isz, 1.8);
                        if (ic != null) ic.Opacity = _w.Op("icon");
                        if (ic != null && (iz != 1 || ix != 0 || iy != 0))
                        {
                            var tg = new TransformGroup();
                            tg.Children.Add(new ScaleTransform(iz, iz));
                            tg.Children.Add(new TranslateTransform(ix * isz, iy * isz));
                            ic.RenderTransformOrigin = new Point(0.5, 0.5);
                            ic.RenderTransform = tg;
                        }
                    }
                }

                if (stacked)
                {
                    var sp = new StackPanel { VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center };
                    if (ic != null) { ic.HorizontalAlignment = HorizontalAlignment.Center; sp.Children.Add(ic); }
                    var t = MakeLabel(); t.Margin = new Thickness(4, ic != null ? _size * 0.06 : 0, 4, 0);
                    sp.Children.Add(t);
                    _content.Children.Add(sp);
                    return;
                }
                if (ic != null) { ic.HorizontalAlignment = HorizontalAlignment.Center; ic.VerticalAlignment = VerticalAlignment.Center; _content.Children.Add(ic); }
                if (showLabel)
                {
                    var t = MakeLabel();
                    if (labelPos == "free")
                    {
                        // 글씨 가운데를 버튼의 labelX·labelY(%) 자리에
                        double lx = (b["labelX"]?.GetValue<double>() ?? 50) / 100.0, ly = (b["labelY"]?.GetValue<double>() ?? 50) / 100.0;
                        t.HorizontalAlignment = HorizontalAlignment.Center; t.VerticalAlignment = VerticalAlignment.Center;
                        t.MaxWidth = _size * 0.88;
                        t.RenderTransform = new TranslateTransform((lx - 0.5) * _size, (ly - 0.5) * _size);
                    }
                    else
                    {
                        t.VerticalAlignment = labelPos == "top" ? VerticalAlignment.Top : labelPos == "middle" ? VerticalAlignment.Center : VerticalAlignment.Bottom;
                        t.Margin = new Thickness(4, _size * 0.07, 4, _size * 0.07);
                    }
                    _content.Children.Add(t);
                }
                Split(_shell.Effect != null && _content.Children.OfType<FrameworkElement>().Any(e => e.Tag is AnimationClock));
                PlaceFx(cover, b.Str("fx") == "neon");
                if (_w._animOn == false)   // 버튼판이 가려져 있으면 새 GIF도 멈춘 채로
                    foreach (var e in _content.Children.OfType<FrameworkElement>()) if (e.Tag is AnimationClock c) c.Controller?.Pause();
            }

            public void Busy(bool on) => Opacity = on ? 0.75 : 1;

            public void Flash(bool ok)
            {
                _ring.BorderBrush = ok ? Ok : Err;
                var a = new DoubleAnimation(1, 0, TimeSpan.FromMilliseconds(ok ? 450 : 900)) { EasingFunction = new QuadraticEase() };
                _ring.BeginAnimation(OpacityProperty, a);
            }
        }

        string PageIndexLabel() => $"{_pageIdx + 1}";

        // IDeck (트레이·설정 화면에서 씀)
        public bool Shown => IsVisible && WindowState != WindowState.Minimized;
        public Rect? ScreenRect => IsVisible ? new Rect(Left, Top, ActualWidth, ActualHeight) : null;
        public void CloseDeck() => Close();
    }

    /// 키 이름의 자리표시자 채우기 (PC 창, 서버 공용)
    static class Labels
    {
        static string N(int x) => x >= 0 ? x.ToString() : "-";

        // ---------- 시계 · 달력 (웹 clockText와 같음) ----------
        public static bool IsClock(JsonNode a) => a.Str("type") is "clock" or "calendar";
        static readonly string[] Dow = { "일", "월", "화", "수", "목", "금", "토" };
        /// 시계: show = time(시:분) · h · m · s · date · dow. 반환 (큰 글씨, 작은 글씨)
        public static (string main, string sub) ClockText(JsonNode a, DateTime d)
        {
            if (a.Str("type") == "calendar") return ($"{d.Day}", $"{d.Month}월 · {Dow[(int)d.DayOfWeek]}");
            bool h12 = a.Bool("h12"); int h = d.Hour; string ap = h < 12 ? "오전" : "오후";
            if (h12) h = h % 12 == 0 ? 12 : h % 12;
            string hh = h.ToString("00"), mm = d.Minute.ToString("00"), ss = d.Second.ToString("00");
            string date = $"{d.Month}.{d.Day}", dow = Dow[(int)d.DayOfWeek];   // 버튼 한 칸에 들어가게 짧게: "오전 · 12.12 토"
            return a.Str("show", "time") switch
            {
                "h" => (hh, h12 ? ap : ""),
                "m" => (mm, ""),
                "s" => (ss, ""),
                "date" => ($"{d.Month}.{d.Day}", ""),
                "dow" => (Dow[(int)d.DayOfWeek], ""),
                _ => (hh + ":" + mm + (a.Bool("sec") ? ":" + ss : ""), ((h12 ? ap : "") + (a.Bool("date") ? (h12 ? " · " : "") + date + " " + dow : "")).Trim()),
            };
        }
        /// 바뀔 때만 다시 그리게: 초를 보이면 초마다, 아니면 분마다 (달력은 날마다)
        public static string ClockSig(JsonNode a)
        {
            if (!IsClock(a)) return "";
            var d = DateTime.Now;
            if (a.Str("type") == "calendar") return d.ToString("yyyyMMdd");
            var (m, s) = ClockText(a, d); return m + "|" + s;
        }

        /// 값 자동 표시 (웹 autoLabel과 같음): 슬라이더 = 이름 + 지금 값, 멀티뷰 칸 = 비면 방송인, 페이지 번호
        public static readonly string[] MvSlotCmds = { "focus", "solo", "mute", "vol", "chat", "ff", "reload" };
        public static string Tok(string target) => target switch
        {
            "" or "output" => "{volume}", "mic" => "{micvolume}", "site" => "{sitevolume}", "mvTile" => "{tilevolume}",
            "brightness" => "{brightness}", "contrast" => "{contrast}", _ => null,
        };
        public static string Auto(string label, JsonNode key)
        {
            label ??= "";
            if (label.Contains('{')) return label;
            var a = key["action"];
            var type = a.Str("type");
            if (type == "pageIndicator") return label == "" ? "{page}" : label;
            if (type == "slider")
            {
                var tg = a.Str("target");
                var t = Tok(tg);
                if (t == null) return label;
                var head = label != "" ? label : tg == "mvTile" ? "{mvname}" : tg == "mic" ? "마이크 볼륨" : (tg == "" || tg == "output") ? "{outkind} 볼륨" : "";
                return (head != "" ? head + " " : "") + t + "%";
            }
            if (type == "screen")
            {
                var what = a.Str("what", "refresh");
                if (what == "refresh") return (label != "" ? label + " " : "") + "{hz}";
                if (what == "resolution") return (label != "" ? label + " " : "") + "{res}";
            }
            if (type == "mv" && MvSlotCmds.Contains(a.Str("cmd")) && label == "") return "{mvname}";
            if (type == "rgb" && a.Str("mode") == "now") return label != "" ? label + " {rgbnow}" : "{rgbnow}";
            if (type == "timer") return label != "" ? label + " {timer}" : "{timer}";
            if (type == "stat")
            {
                string With(string head, string tok) => (label != "" ? label : head) is var h && h != "" ? h + " " + tok : tok;
                return a.Str("show", "all") switch
                {
                    "output" => With("", "{output}"),
                    "input" => With("", "{input}"),
                    "cpu" => With("CPU", "{cpu}%"),
                    "gpu" => With("GPU", "{gpu}%"),
                    "gputemp" => With("GPU", "{gputemp}°"),
                    "cputemp" => With("CPU", "{cputemp}°"),
                    "cpuclock" => With("CPU", "{cpuclock}"),
                    "gpuclock" => With("GPU", "{gpuclock}"),
                    "ram" => With("RAM", "{ram}%"),
                    "net" => "↓ {down}\n↑ {up}",
                    "cpuAll" or "gpuAll" or "ramAll" => "{statall}",
                    _ => "{statall}",
                };
            }
            return label;
        }

        // ---------- 타이머·PC 상태 ----------
        static readonly string[] GenericDev = { "스피커", "Speakers", "Speaker", "마이크", "Microphone", "헤드폰", "Headphones", "헤드셋", "Headset",
            "Headset Earphone", "Headset Microphone", "이어폰", "Earphones", "라인", "Line", "디지털 오디오", "Digital Audio", "마이크 배열", "Microphone Array" };
        /// 장치 이름에서 보여 줄 부분: 윈도우에서 이름을 바꿨으면 그 이름(괄호 앞), 아니면 괄호 안 제품명. "스피커(3- FiiO KA13)" → "FiiO KA13", "1 (FiiO KA13)" → "1"
        public static string DevShort(string name)
        {
            name ??= "";
            var m = System.Text.RegularExpressions.Regex.Match(name, @"^(.*?)\s*\((?:\d+-\s*)?(.+)\)\s*$");
            if (!m.Success) return name.Trim();
            var head = m.Groups[1].Value.Trim();
            return head == "" || GenericDev.Any(g => g.Equals(head, StringComparison.OrdinalIgnoreCase)) ? m.Groups[2].Value.Trim() : head;
        }
        static JsonNode Stat => State.Current["stat"];
        static string Pct(string k) { var v = Stat.Int(k, -1); return v < 0 ? "-" : v.ToString(); }
        public static JsonNode TimerOf(JsonNode key) => State.Current["timer"]?[key.Str("id")];
        public static string TimerText(JsonNode key)
        {
            var t = TimerOf(key);
            if (t == null) return Timers.Fmt(Timers.Default(key.Str("id"), key["action"]));
            return t.Bool("done") ? "완료" : Timers.Fmt(t.Int("left", 0));
        }
        /// 시간 고르기 창 제목: 버튼 이름에서 {timer} 뺀 것
        public static string TimerName(JsonNode key) => key.Str("label").Replace("{timer}", "").Trim() is { Length: > 0 } n ? n : "타이머";
        /// 끝나서 확인 기다리는 타이머: 깜빡임 켜진 차례면 true
        public static bool TimerDone(JsonNode key, out bool lit) { var t = TimerOf(key); lit = t.Bool("blink"); return t.Bool("done"); }
        /// 버튼 아래부터 채우는 양 (0~100, 없으면 -1): 타이머 남은 시간, CPU·GPU·RAM
        public static int Meter(JsonNode key)
        {
            var a = key["action"];
            switch (a.Str("type"))
            {
                case "timer":
                    var t = TimerOf(key);
                    if (t == null) return -1;
                    if (t.Bool("done")) return t.Bool("blink") ? 100 : 0;   // 끝: 버튼 전체가 깜빡임
                    int total = Math.Max(1, t.Int("total", 1));
                    return (int)Math.Round(Math.Clamp(t.Int("left", 0) * 100.0 / total, 0, 100));
                case "stat":
                    var k = a.Str("show", "all") switch { "cpu" or "cpuAll" => "cpu", "gpu" or "gpuAll" => "gpu", "ram" or "ramAll" => "ram", "gputemp" => "gpuTemp", "cputemp" => "cpuTemp", _ => null };
                    return k == null ? -1 : Math.Clamp(Stat.Int(k, -1), -1, 100);
            }
            return -1;
        }
        /// 여러 줄로 보여 주는 PC 상태 버튼인지 (전체 · CPU · GPU · RAM)
        public static bool IsStatPanel(JsonNode a) => a.Str("type") == "stat" && a.Str("show", "all") is "all" or "cpuAll" or "gpuAll" or "ramAll" or "drives" or "power" or "mouse" or "keyboard" or "wireless";
        static string Clock(int mhz) => mhz < 0 ? "-" : mhz >= 1000 ? $"{mhz / 1000.0:0.00}GHz" : $"{mhz}MHz";
        static string Deg(string k) => Stat.Int(k, -1) < 0 ? "-" : Stat.Int(k, -1) + "°";
        public static List<(string name, string value)> StatRows(string show) => show switch
        {
            "cpuAll" => new() { ("CPU", Pct("cpu") + "%"), ("온도", Deg("cpuTemp")), ("클럭", Clock(Stat.Int("cpuMhz", -1))) },
            "gpuAll" => new() { ("GPU", Stat.Int("gpu", -1) < 0 ? "-" : Pct("gpu") + "%"), ("온도", Deg("gpuTemp")), ("클럭", Clock(Stat.Int("gpuClock", -1))) },
            "ramAll" => new() { ("RAM", Stat.Int("ram", -1) < 0 ? "-" : Pct("ram") + "%"), ("사용", Stat.Int("ram", -1) < 0 ? "-" : $"{Stat.Num("ramUsed", 0):0.#}/{Stat.Num("ramTotal", 0):0}G"),
                ("속도", Stat.Int("ramMts", -1) < 0 ? "-" : Stat.Int("ramMts", -1) + "MT") },
            "drives" => DriveRows(),
            "power" => PowerRows(),
            "mouse" or "keyboard" => DevRows(show),
            "wireless" => new() { ("연결", Stat?["wl"].Str("conn") is { Length: > 0 } wc ? wc : "-"), ("배터리", Stat?["wl"].Int("bat", -1) is var wb && wb >= 0 ? wb + "%" : "-") },
            _ => StatRows(),
        };
        /// CPU·GPU·RAM 버튼 맨 위 작은 제품 이름 (없으면 "")
        public static string StatTitle(string show) => show switch { "cpuAll" => Stat.Str("cpuName"), "gpuAll" => Stat.Str("gpuName"), "ramAll" => Stat.Str("ramName"), "drives" => "남은 / 전체", "power" => "전력", "mouse" or "keyboard" => Stat?[show == "mouse" ? "mouse" : "kbd"].Str("name") ?? "", "wireless" => Stat?["wl"].Str("name") ?? "", _ => "" };
        /// 마우스: DPI · 폴링, 키보드: 폴링. 읽을 수 없는 장치면 '지원 안 함'
        static List<(string name, string value)> DevRows(string show)
        {
            var d = Stat?[show == "mouse" ? "mouse" : "kbd"];
            string Hz(int v) => v < 0 ? "-" : v + "Hz";
            if (d == null) return new() { (show == "mouse" ? "마우스" : "키보드", "-") };
            if (d.Bool("none")) return new() { (show == "mouse" ? "마우스" : "키보드", "지원 안 함") };
            return show == "mouse" ? new() { ("DPI", d.Int("dpi", -1) < 0 ? "-" : d.Int("dpi", -1).ToString()), ("폴링", Hz(d.Int("hz", -1))) } : new() { ("폴링", Hz(d.Int("hz", -1))) };
        }
        /// 전력: 읽을 수 있는 센서만 더함 (추정 없음). 하나도 못 읽으면 '지원 안 함'
        static List<(string name, string value)> PowerRows()
        {
            int c = Stat.Int("cpuW", -1), g = Stat.Int("gpuW", -1);
            if (c < 0 && g < 0) return new() { ("전력", "지원 안 함") };
            return new() { ("측정 합계", $"{Math.Max(0, c) + Math.Max(0, g)}W"), ("CPU", c < 0 ? "-" : c + "W"), ("GPU", g < 0 ? "-" : g + "W") };
        }
        /// 드라이브마다 한 줄: "C:  412G / 1.8T"
        static string Gb(double g) => g >= 1000 ? $"{g / 1024:0.#}T" : $"{g:0}G";
        static List<(string name, string value)> DriveRows()
        {
            var l = new List<(string, string)>();
            if (Stat?["drives"] is JsonArray arr)
                foreach (var d in arr) l.Add((d.Str("n"), $"{Gb(d.Num("free", 0))} / {Gb(d.Num("total", 0))}"));
            if (l.Count == 0) l.Add(("-", "-"));
            return l;
        }
        /// PC 상태 '전체' 버튼의 줄들
        public static List<(string name, string value)> StatRows() => new()
        {
            ("출력", DevShort(State.Current.Str("output")) is var o && o != "" ? o : "-"),
            ("입력", DevShort(State.Current.Str("input")) is var i && i != "" ? i : "-"),
            ("CPU", Pct("cpu") + "%" + (Stat.Int("cpuTemp", -1) > 0 ? $" {Pct("cpuTemp")}°" : "")),
            ("GPU", Stat.Int("gpu", -1) < 0 ? "-" : Pct("gpu") + "%" + (Stat.Int("gpuTemp", -1) >= 0 ? $" {Pct("gpuTemp")}°" : "")),
            ("RAM", Stat.Int("ram", -1) < 0 ? "-" : Pct("ram") + "%"),
        };

        public static string Fill(string label, JsonNode key, int sliderValue, string page)
        {
            if (string.IsNullOrEmpty(label) || !label.Contains('{')) return label;
            var a = key["action"];
            var tg = a.Str("target");
            var mon = a.Str("monitor", "all");
            label = Mv.Fill(label, key);
            int vol = a.Str("type") == "slider" && (tg == "output" || tg == "") ? sliderValue : State.Current.Int("vol", -1);
            int bri = a.Str("type") == "slider" && tg == "brightness" ? sliderValue : State.MonValue(mon, "brightness");
            int con = a.Str("type") == "slider" && tg == "contrast" ? sliderValue : State.MonValue(mon, "contrast");
            int site = a.Str("type") == "slider" && tg == "site" ? sliderValue : Site.Vol(a.Str("site", "all"));
            int tile = a.Str("type") == "slider" && tg == "mvTile" ? sliderValue : Mv.VolOf(a.Int("slot", 0));
            int mic = a.Str("type") == "slider" && tg == "mic" ? sliderValue : State.Current.Int("micVol", -1);
            var scr = State.Current["screen"]?[mon == "all" || mon == "" ? "_default" : mon] ?? State.Current["screen"]?["_default"];
            int hz = scr.Int("hz", -1), sw = scr.Int("w", -1), sh = scr.Int("h", -1);
            return label.Replace("{volume}", N(vol)).Replace("{micvolume}", N(mic)).Replace("{brightness}", N(bri))
                .Replace("{outkind}", State.Current.Str("outKind", "스피커"))
                .Replace("{hz}", hz > 0 ? $"{hz}Hz" : "-").Replace("{res}", sw > 0 && sh > 0 ? $"{sw}×{sh}" : "-")
                .Replace("{contrast}", N(con)).Replace("{sitevolume}", N(site)).Replace("{tilevolume}", N(tile)).Replace("{page}", page ?? "")
                .Replace("{rgbnow}", State.Current.Str("rgbNow") is var rn && rn != "" ? rn : "-")
                .Replace("{timer}", a.Str("type") == "timer" && label.Contains("{timer}") ? TimerText(key) : "-")
                .Replace("{output}", DevShort(State.Current.Str("output"))).Replace("{input}", DevShort(State.Current.Str("input")))
                .Replace("{cpu}", Pct("cpu")).Replace("{gpu}", Pct("gpu")).Replace("{gputemp}", Pct("gpuTemp")).Replace("{cputemp}", Pct("cpuTemp"))
                .Replace("{cpuclock}", Clock(Stat.Int("cpuMhz", -1))).Replace("{gpuclock}", Clock(Stat.Int("gpuClock", -1))).Replace("{ram}", Pct("ram"))
                .Replace("{down}", Stats.Speed(Stat.Int("down", -1))).Replace("{up}", Stats.Speed(Stat.Int("up", -1)))
                .Replace("{statall}", label.Contains("{statall}") ? string.Join("|", StatRows(a.Str("show", "all")).Select(r => r.value)) : "");
        }
    }
}
