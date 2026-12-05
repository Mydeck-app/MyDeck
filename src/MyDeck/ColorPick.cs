using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Shapes;

namespace MyDeck
{
    /// PC 버튼판의 '색 고르기': 색상 막대 + 밝기 막대 + 자주 쓰는 색 + 최근 색 → '적용'을 눌러야 조명이 바뀜 (한 번에 1~2초 걸려서 실시간 X)
    /// 버튼판처럼 눌러도 포커스를 가져가지 않음
    class ColorPick : Window
    {
        static ColorPick _open;

        public static readonly (string name, string hex)[] Common =
        {
            ("흰색", "#ffffff"), ("빨강", "#ff0000"), ("주황", "#ff6a00"), ("노랑", "#ffd000"), ("초록", "#00ff40"),
            ("하늘", "#00e0ff"), ("파랑", "#0040ff"), ("보라", "#8000ff"), ("분홍", "#ff3aa0"),
        };

        static readonly Brush Bg = DeckWindow.Hex("#1b1b1b"), Line = DeckWindow.Hex("#2a2a2a"), Text = DeckWindow.Text, Dim = DeckWindow.Dim;

        double _h, _s = 1, _v = 1;   // 색상(0~360), 채도(0~1, 흰색이면 0), 밝기(0~1)
        readonly Border _preview = new Border { Height = 40, CornerRadius = new CornerRadius(6), Margin = new Thickness(0, 0, 0, 12) };
        readonly TextBlock _hex = new TextBlock { FontSize = 13, FontWeight = FontWeights.SemiBold, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        readonly Grid _hueBar = new Grid { Height = 22, Cursor = Cursors.Hand };
        readonly Grid _valBar = new Grid { Height = 22, Cursor = Cursors.Hand };
        readonly Border _hueMark = Mark(), _valMark = Mark();
        readonly Border _valFill = new Border { CornerRadius = new CornerRadius(4) };
        readonly WrapPanel _recent = new WrapPanel();
        readonly TextBlock _status = new TextBlock { FontSize = 12, Foreground = Dim, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
        readonly Border _apply;
        bool _busy;

        public static void Show(DeckWindow deck)
        {
            if (_open != null) { _open.Close(); return; }   // 다시 누르면 닫기
            _open = new ColorPick(deck);
            _open.Closed += (s, e) => _open = null;
            _open.Show();
        }

        static Border Mark() => new Border
        {
            Width = 6, BorderBrush = Brushes.White, BorderThickness = new Thickness(2), CornerRadius = new CornerRadius(3),
            HorizontalAlignment = HorizontalAlignment.Left, IsHitTestVisible = false, Margin = new Thickness(-3, -2, 0, -2),
            Effect = null,
        };

        ColorPick(DeckWindow deck)
        {
            Title = "조명 색";
            WindowStyle = WindowStyle.None; ResizeMode = ResizeMode.NoResize; ShowInTaskbar = false; ShowActivated = false; Topmost = true;
            Background = Bg; BorderBrush = Line; BorderThickness = new Thickness(1);
            Width = 300; SizeToContent = SizeToContent.Height;
            UseLayoutRounding = true; SnapsToDevicePixels = true;
            FontFamily = new FontFamily("Segoe UI Variable Text, Segoe UI, Malgun Gothic");
            TextOptions.SetTextFormattingMode(this, TextFormattingMode.Display);

            var root = new StackPanel { Margin = new Thickness(14, 10, 14, 14) };

            // 제목 + 닫기 (빈 곳을 끌면 창 이동)
            var head = new DockPanel { Margin = new Thickness(0, 0, 0, 10), Background = Brushes.Transparent };
            var close = SmallButton("close", "닫기", Close);
            DockPanel.SetDock(close, Dock.Right);
            head.Children.Add(close);
            head.Children.Add(new TextBlock { Text = "조명 색", FontSize = 13, FontWeight = FontWeights.SemiBold, Foreground = Text, VerticalAlignment = VerticalAlignment.Center });
            head.MouseLeftButtonDown += HeadDown; head.MouseMove += HeadMove; head.MouseLeftButtonUp += (s, e) => { _drag = false; head.ReleaseMouseCapture(); };
            root.Children.Add(head);

            _preview.Child = _hex;
            root.Children.Add(_preview);

            root.Children.Add(Label("색상"));
            var hueStops = new GradientStopCollection();
            string[] hues = { "#ff0000", "#ffff00", "#00ff00", "#00ffff", "#0000ff", "#ff00ff", "#ff0000" };
            for (int i = 0; i < hues.Length; i++) hueStops.Add(new GradientStop(((SolidColorBrush)DeckWindow.Hex(hues[i])).Color, i / 6.0));
            _hueBar.Children.Add(new Border { CornerRadius = new CornerRadius(4), Background = new LinearGradientBrush(hueStops, 0) });
            _hueBar.Children.Add(_hueMark);
            Bar(_hueBar, x => { _h = x * 359.9; _s = 1; Paint(); });
            root.Children.Add(_hueBar);

            root.Children.Add(Label("밝기", 10));
            _valBar.Children.Add(_valFill);
            _valBar.Children.Add(_valMark);
            Bar(_valBar, x => { _v = Math.Max(0.02, x); Paint(); });
            root.Children.Add(_valBar);

            root.Children.Add(Label("자주 쓰는 색", 12));
            var common = new WrapPanel();
            foreach (var (name, hex) in Common) common.Children.Add(Swatch(hex, name));
            root.Children.Add(common);
            root.Children.Add(Label("최근", 8));
            root.Children.Add(_recent);

            var foot = new DockPanel { Margin = new Thickness(0, 14, 0, 0) };
            _apply = TextButton("적용", true, Apply);
            DockPanel.SetDock(_apply, Dock.Right);
            foot.Children.Add(_apply);
            foot.Children.Add(_status);
            root.Children.Add(foot);
            Content = root;

            var d = Rgb.Data();
            SetHex(d.Str("last") is var last && Rgb.HexRe.IsMatch(last) ? last : "#ffffff");
            FillRecent(d);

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

        /// 버튼판 옆(왼쪽, 자리가 없으면 오른쪽)에 띄움
        void Place(DeckWindow deck)
        {
            var wa = SystemParameters.WorkArea;
            double left = deck.IsVisible ? deck.Left - ActualWidth - 8 : wa.Right - ActualWidth - 16;
            if (deck.IsVisible && left < wa.Left) left = deck.Left + deck.ActualWidth + 8;
            double top = deck.IsVisible ? deck.Top : wa.Bottom - ActualHeight - 16;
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

        static TextBlock Label(string t, double top = 0) => new TextBlock { Text = t, FontSize = 12, Foreground = Dim, Margin = new Thickness(0, top, 0, 6) };

        /// 막대: 누르거나 끌면 0~1 위치를 알려 줌
        static void Bar(Grid g, Action<double> set)
        {
            void At(MouseEventArgs e) => set(Math.Clamp(e.GetPosition(g).X / Math.Max(1, g.ActualWidth), 0, 1));
            g.Background = Brushes.Transparent;
            g.MouseLeftButtonDown += (s, e) => { e.Handled = true; g.CaptureMouse(); At(e); };
            g.MouseMove += (s, e) => { if (g.IsMouseCaptured) At(e); };
            g.MouseLeftButtonUp += (s, e) => { if (g.IsMouseCaptured) g.ReleaseMouseCapture(); };
        }

        Border Swatch(string hex, string tip)
        {
            var b = new Border
            {
                Width = 24, Height = 24, CornerRadius = new CornerRadius(4), Margin = new Thickness(0, 0, 6, 6), Cursor = Cursors.Hand,
                Background = DeckWindow.Hex(hex), ToolTip = tip, BorderBrush = Line, BorderThickness = new Thickness(1),
            };
            b.MouseLeftButtonDown += (s, e) => e.Handled = true;
            b.MouseLeftButtonUp += (s, e) => { e.Handled = true; SetHex(hex); };
            return b;
        }

        Border SmallButton(string icon, string tip, Action click)
        {
            var b = new Border { Width = 26, Height = 24, CornerRadius = new CornerRadius(4), Background = Brushes.Transparent, ToolTip = tip, Cursor = Cursors.Hand };
            var ic = Icons.Make(icon, Dim, 12, 2.2);
            if (ic != null) { ic.HorizontalAlignment = HorizontalAlignment.Center; ic.VerticalAlignment = VerticalAlignment.Center; ic.IsHitTestVisible = false; }
            b.Child = ic;
            b.MouseEnter += (s, e) => b.Background = DeckWindow.Hex("#262626");
            b.MouseLeave += (s, e) => b.Background = Brushes.Transparent;
            b.MouseLeftButtonDown += (s, e) => e.Handled = true;
            b.MouseLeftButtonUp += (s, e) => { e.Handled = true; click(); };
            return b;
        }

        Border TextButton(string text, bool primary, Action click)
        {
            var normal = primary ? DeckWindow.Accent : DeckWindow.Hex("#262626");
            var b = new Border
            {
                Padding = new Thickness(18, 6, 18, 6), CornerRadius = new CornerRadius(4), Background = normal, Cursor = Cursors.Hand,
                Child = new TextBlock { Text = text, FontSize = 13, FontWeight = FontWeights.SemiBold, Foreground = primary ? DeckWindow.Hex("#151515") : Text, IsHitTestVisible = false },
            };
            b.MouseEnter += (s, e) => b.Opacity = 0.88;
            b.MouseLeave += (s, e) => b.Opacity = 1;
            b.MouseLeftButtonDown += (s, e) => e.Handled = true;
            b.MouseLeftButtonUp += (s, e) => { e.Handled = true; click(); };
            return b;
        }

        // ---------- 색 계산 ----------
        static Color Hsv(double h, double s, double v)
        {
            h = (h % 360 + 360) % 360;
            double c = v * s, x = c * (1 - Math.Abs(h / 60 % 2 - 1)), m = v - c;
            var (r, g, b) = h < 60 ? (c, x, 0d) : h < 120 ? (x, c, 0d) : h < 180 ? (0d, c, x) : h < 240 ? (0d, x, c) : h < 300 ? (x, 0d, c) : (c, 0d, x);
            byte B(double z) => (byte)Math.Round(Math.Clamp((z + m) * 255, 0, 255));
            return Color.FromRgb(B(r), B(g), B(b));
        }

        void SetHex(string hex)
        {
            var c = ((SolidColorBrush)DeckWindow.Hex(hex)).Color;
            double r = c.R / 255.0, g = c.G / 255.0, b = c.B / 255.0;
            double max = Math.Max(r, Math.Max(g, b)), min = Math.Min(r, Math.Min(g, b)), d = max - min;
            _v = Math.Max(0.02, max);
            _s = max <= 0 ? 0 : d / max;
            if (d > 0)
            {
                double h = max == r ? 60 * (((g - b) / d) % 6) : max == g ? 60 * ((b - r) / d + 2) : 60 * ((r - g) / d + 4);
                _h = (h + 360) % 360;
            }
            Paint();
        }

        string Hex => Hsv(_h, _s, _v) is var c ? $"#{c.R:x2}{c.G:x2}{c.B:x2}" : "#ffffff";

        void Paint()
        {
            var c = Hsv(_h, _s, _v);
            _preview.Background = new SolidColorBrush(c);
            _hex.Text = Hex;
            _hex.Foreground = (0.299 * c.R + 0.587 * c.G + 0.114 * c.B) / 255 > 0.62 ? DeckWindow.Hex("#151515") : DeckWindow.Hex("#f0f0f0");
            _valFill.Background = new LinearGradientBrush(Colors.Black, Hsv(_h, _s, 1), 0);
            void Pos(Border mk, Grid g, double x) => mk.Margin = new Thickness(Math.Max(0, x * Math.Max(1, g.ActualWidth > 0 ? g.ActualWidth : 270) - 3), -2, 0, -2);
            Pos(_hueMark, _hueBar, _s < 0.05 ? 0 : _h / 360);
            _hueMark.Opacity = _s < 0.05 ? 0.35 : 1;
            Pos(_valMark, _valBar, _v);
            if (!IsLoaded) Loaded += (s, e) => { Pos(_hueMark, _hueBar, _s < 0.05 ? 0 : _h / 360); Pos(_valMark, _valBar, _v); };
        }

        void FillRecent(JsonObject d)
        {
            _recent.Children.Clear();
            var list = new List<string>();
            if (d["recent"] is JsonArray arr)
                foreach (var x in arr) if (x is JsonValue v && v.TryGetValue(out string s) && Rgb.HexRe.IsMatch(s)) list.Add(s);
            foreach (var hex in list.Take(8)) _recent.Children.Add(Swatch(hex, hex));
            if (_recent.Children.Count == 0) _recent.Children.Add(new TextBlock { Text = "없음", FontSize = 12, Foreground = Dim, Margin = new Thickness(0, 0, 0, 6) });
        }

        async void Apply()
        {
            if (_busy) return;
            _busy = true; _apply.Opacity = 0.5;
            var hex = Hex;
            _status.Foreground = Dim; _status.Text = "적용 중…";
            try
            {
                var msg = await Task.Run(() => Rgb.SetColor(hex));
                _status.Foreground = DeckWindow.Ok; _status.Text = "적용됨 · " + hex;
                FillRecent(Rgb.Data());
                Log.Write("[PC] 색 고르기 => OK " + msg);
            }
            catch (Exception e)
            {
                _status.Foreground = DeckWindow.Err; _status.Text = e.Message;
                Log.Write("[PC] 색 고르기 => ERR " + e.Message);
            }
            finally { _busy = false; _apply.Opacity = 1; }
        }
    }
}
