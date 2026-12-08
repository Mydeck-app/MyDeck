using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;

namespace MyDeck
{
    /// PC 버튼판의 타이머 '시간 고르기': 자주 쓰는 시간 + 시·분·초 위아래 + 시작.
    /// 버튼판처럼 눌러도 포커스를 가져가지 않음 (그래서 글자 입력 대신 위아래·휠)
    class TimerPick : Window
    {
        static TimerPick _open;
        static readonly Brush Bg = DeckWindow.Hex("#1b1b1b"), Line = DeckWindow.Hex("#2a2a2a"), Btn = DeckWindow.Hex("#262626"), Text = DeckWindow.Text, Dim = DeckWindow.Dim;
        static readonly (string name, int secs)[] Presets = { ("1분", 60), ("3분", 180), ("5분", 300), ("10분", 600), ("15분", 900), ("30분", 1800), ("1시간", 3600) };

        int _secs;
        readonly Action<int> _start;
        readonly TextBlock _big = new TextBlock { FontSize = 34, FontWeight = FontWeights.SemiBold, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 2, 0, 10) };
        readonly TextBlock[] _parts = new TextBlock[3];

        public static void Show(IDeck deck, string title, int secs, Action<int> start)
        {
            _open?.Close();
            _open = new TimerPick(deck, title, secs, start);
            _open.Closed += (s, e) => _open = null;
            _open.Show();
        }

        TimerPick(IDeck deck, string title, int secs, Action<int> start)
        {
            _secs = Math.Clamp(secs, 1, 24 * 3600 - 1); _start = start;
            Title = title;
            WindowStyle = WindowStyle.None; ResizeMode = ResizeMode.NoResize; ShowInTaskbar = false; ShowActivated = false; Topmost = true;
            Background = Bg; BorderBrush = Line; BorderThickness = new Thickness(1);
            Width = 300; SizeToContent = SizeToContent.Height;
            UseLayoutRounding = true; SnapsToDevicePixels = true;
            FontFamily = new FontFamily("Segoe UI Variable Text, Segoe UI, Malgun Gothic");
            TextOptions.SetTextFormattingMode(this, TextFormattingMode.Display);

            var root = new StackPanel { Margin = new Thickness(14, 10, 14, 14) };

            var head = new DockPanel { Margin = new Thickness(0, 0, 0, 4), Background = Brushes.Transparent };
            var close = Small("close", Close);
            DockPanel.SetDock(close, Dock.Right);
            head.Children.Add(close);
            head.Children.Add(new TextBlock { Text = title, FontSize = 13, FontWeight = FontWeights.SemiBold, Foreground = Text, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis });
            head.MouseLeftButtonDown += HeadDown; head.MouseMove += HeadMove; head.MouseLeftButtonUp += (s, e) => { _drag = false; head.ReleaseMouseCapture(); };
            root.Children.Add(head);

            _big.Foreground = Text;
            root.Children.Add(_big);

            // 시 · 분 · 초: 위아래 버튼, 휠
            var grid = new Grid { Margin = new Thickness(0, 0, 0, 12) };
            string[] names = { "시", "분", "초" };
            int[] steps = { 3600, 60, 5 };
            for (int i = 0; i < 3; i++)
            {
                grid.ColumnDefinitions.Add(new ColumnDefinition());
                var col = new StackPanel { Margin = new Thickness(i == 0 ? 0 : 4, 0, i == 2 ? 0 : 4, 0) };
                int step = steps[i], idx = i;
                col.Children.Add(Arrow("up", () => Add(step)));
                _parts[i] = new TextBlock { FontSize = 15, FontWeight = FontWeights.SemiBold, Foreground = Text, HorizontalAlignment = HorizontalAlignment.Center };
                var mid = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 4, 0, 4) };
                mid.Children.Add(_parts[i]);
                mid.Children.Add(new TextBlock { Text = " " + names[i], FontSize = 12, Foreground = Dim, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 0, 0, 1) });
                var midBox = new Border { Background = Brushes.Transparent, Child = mid };
                midBox.MouseWheel += (s, e) => { e.Handled = true; Add((e.Delta > 0 ? 1 : -1) * (idx == 2 ? 1 : step)); };
                col.Children.Add(midBox);
                col.Children.Add(Arrow("down", () => Add(-step)));
                Grid.SetColumn(col, i);
                grid.Children.Add(col);
            }
            root.Children.Add(grid);

            var chips = new WrapPanel { Margin = new Thickness(0, 0, 0, 8) };
            foreach (var (name, s) in Presets) chips.Children.Add(Chip(name, () => { _secs = s; Paint(); }));
            root.Children.Add(chips);

            var go = new Border
            {
                Padding = new Thickness(0, 9, 0, 9), CornerRadius = new CornerRadius(6), Background = DeckWindow.Accent, Cursor = Cursors.Hand, Margin = new Thickness(0, 4, 0, 0),
                Child = new TextBlock { Text = "시작", FontSize = 14, FontWeight = FontWeights.SemiBold, Foreground = DeckWindow.Hex("#151515"), HorizontalAlignment = HorizontalAlignment.Center, IsHitTestVisible = false },
            };
            Hover(go, null);
            go.MouseLeftButtonUp += (s, e) => { e.Handled = true; var v = _secs; Close(); _start(v); };
            root.Children.Add(go);
            Content = root;
            Paint();

            SourceInitialized += (s, e) =>
            {
                var h = new WindowInteropHelper(this).Handle;
                SetWindowLong(h, -20, GetWindowLong(h, -20) | 0x08000000 | 0x80);   // 포커스 안 뺏음, 작업 표시줄 X
                int round = 2; DwmSetWindowAttribute(h, 33, ref round, 4);
                HwndSource.FromHwnd(h).AddHook((IntPtr hw, int msg, IntPtr w, IntPtr l, ref bool handled) =>
                {
                    if (msg == 0x21) { handled = true; return (IntPtr)3; }   // WM_MOUSEACTIVATE → 활성화 안 함
                    return IntPtr.Zero;
                });
            };
            Loaded += (s, e) => Place(deck);
        }

        [DllImport("user32.dll")] static extern int GetWindowLong(IntPtr h, int i);
        [DllImport("user32.dll")] static extern int SetWindowLong(IntPtr h, int i, int v);
        [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr h, int attr, ref int v, int size);

        void Add(int d) { _secs = Math.Clamp(_secs + d, 1, 24 * 3600 - 1); Paint(); }

        void Paint()
        {
            int h = _secs / 3600, m = _secs / 60 % 60, s = _secs % 60;
            _big.Text = h > 0 ? $"{h}:{m:00}:{s:00}" : $"{m}:{s:00}";
            _parts[0].Text = h.ToString(); _parts[1].Text = m.ToString(); _parts[2].Text = s.ToString();
        }

        /// 버튼판 옆(왼쪽, 자리가 없으면 오른쪽)에 띄움
        void Place(IDeck deck)
        {
            var wa = SystemParameters.WorkArea;
            var r = deck.ScreenRect;
            double left = r != null ? r.Value.Left - ActualWidth - 8 : wa.Right - ActualWidth - 16;
            if (r != null && left < wa.Left) left = r.Value.Right + 8;
            double top = r != null ? r.Value.Top : wa.Bottom - ActualHeight - 16;
            Left = Math.Clamp(left, wa.Left, Math.Max(wa.Left, wa.Right - ActualWidth));
            Top = Math.Clamp(top, wa.Top, Math.Max(wa.Top, wa.Bottom - ActualHeight));
        }

        bool _drag; Point _d0; double _l0, _t0;
        void HeadDown(object s, MouseButtonEventArgs e)
        {
            if (e.OriginalSource is FrameworkElement fe && fe.Cursor == Cursors.Hand) return;
            _drag = true; _d0 = PointToScreen(e.GetPosition(this)); _l0 = Left; _t0 = Top; ((UIElement)s).CaptureMouse();
        }
        void HeadMove(object s, MouseEventArgs e)
        {
            if (!_drag) return;
            var p = PointToScreen(e.GetPosition(this));
            var m = PresentationSource.FromVisual(this)?.CompositionTarget?.TransformFromDevice ?? Matrix.Identity;
            var d = m.Transform(new Vector(p.X - _d0.X, p.Y - _d0.Y));
            Left = _l0 + d.X; Top = _t0 + d.Y;
        }

        static void Hover(Border b, Brush normal)
        {
            if (normal == null) { b.MouseEnter += (s, e) => b.Opacity = 0.88; b.MouseLeave += (s, e) => b.Opacity = 1; }
            else { b.MouseEnter += (s, e) => b.Background = DeckWindow.Hex("#303030"); b.MouseLeave += (s, e) => b.Background = normal; }
            b.MouseLeftButtonDown += (s, e) => e.Handled = true;
        }

        Border Small(string icon, Action click)
        {
            var b = new Border { Width = 26, Height = 24, CornerRadius = new CornerRadius(4), Background = Brushes.Transparent, Cursor = Cursors.Hand };
            var ic = Icons.Make(icon, Dim, 12, 2.2);
            if (ic != null) { ic.HorizontalAlignment = HorizontalAlignment.Center; ic.VerticalAlignment = VerticalAlignment.Center; ic.IsHitTestVisible = false; }
            b.Child = ic;
            Hover(b, Brushes.Transparent);
            b.MouseLeftButtonUp += (s, e) => { e.Handled = true; click(); };
            return b;
        }

        /// 위·아래 화살표: 누르고 있으면 계속
        Border Arrow(string dir, Action step)
        {
            var b = new Border { Height = 30, CornerRadius = new CornerRadius(6), Background = Btn, Cursor = Cursors.Hand };
            var path = new System.Windows.Shapes.Path
            {
                Data = Geometry.Parse(dir == "up" ? "M0,6 L6,0 L12,6" : "M0,0 L6,6 L12,0"), Stroke = Text, StrokeThickness = 2,
                StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round, StrokeLineJoin = PenLineJoin.Round,
                HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, IsHitTestVisible = false,
            };
            b.Child = path;
            var rep = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(400) };
            rep.Tick += (s, e) => { rep.Interval = TimeSpan.FromMilliseconds(90); step(); };
            void Stop() { rep.Stop(); if (b.IsMouseCaptured) b.ReleaseMouseCapture(); }
            b.MouseEnter += (s, e) => b.Background = DeckWindow.Hex("#303030");
            b.MouseLeave += (s, e) => { b.Background = Btn; };
            b.MouseLeftButtonDown += (s, e) => { e.Handled = true; b.CaptureMouse(); step(); rep.Interval = TimeSpan.FromMilliseconds(400); rep.Start(); };
            b.MouseLeftButtonUp += (s, e) => { e.Handled = true; Stop(); };
            b.LostMouseCapture += (s, e) => rep.Stop();
            return b;
        }

        Border Chip(string text, Action click)
        {
            var b = new Border
            {
                Padding = new Thickness(10, 5, 10, 5), CornerRadius = new CornerRadius(6), Background = Btn, Cursor = Cursors.Hand, Margin = new Thickness(0, 0, 6, 6),
                Child = new TextBlock { Text = text, FontSize = 12.5, Foreground = Text, IsHitTestVisible = false },
            };
            Hover(b, Btn);
            b.MouseLeftButtonUp += (s, e) => { e.Handled = true; click(); };
            return b;
        }
    }
}
