using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace MyDeck
{
    /// 업데이트 진행 창: 게이지가 0 → 100% 차고, 다 차면 프로그램이 다시 켜짐. 실패하면 이유와 닫기 버튼
    class UpdateWindow : Window
    {
        readonly Border _fill = new Border { HorizontalAlignment = HorizontalAlignment.Left, Width = 0, CornerRadius = new CornerRadius(3), Background = DeckWindow.Accent };
        readonly Border _track = new Border { Height = 6, CornerRadius = new CornerRadius(3), Background = DeckWindow.Hex("#2a2a2a") };
        readonly TextBlock _status = new TextBlock { FontSize = 13, Foreground = DeckWindow.Dim };
        readonly TextBlock _pct = new TextBlock { FontSize = 13, Foreground = DeckWindow.Text, HorizontalAlignment = HorizontalAlignment.Right };
        readonly Button _close = new Button { Content = "닫기", Background = DeckWindow.Hex("#2a2a2a"), Foreground = DeckWindow.Text, BorderThickness = new Thickness(0), Cursor = System.Windows.Input.Cursors.Hand, Visibility = Visibility.Collapsed, Padding = new Thickness(14, 4, 14, 4), HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 12, 0, 0) };
        double _shown = -1;

        public UpdateWindow(string from, string to)
        {
            Title = "My Deck 업데이트";
            Width = 380; SizeToContent = SizeToContent.Height;
            WindowStyle = WindowStyle.None; ResizeMode = ResizeMode.NoResize;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            Topmost = true; ShowInTaskbar = true;
            Background = DeckWindow.Bg; BorderBrush = DeckWindow.Line; BorderThickness = new Thickness(1);
            FontFamily = new FontFamily("Segoe UI Variable Text, Segoe UI, Malgun Gothic");
            try { Icon = System.Windows.Media.Imaging.BitmapFrame.Create(new Uri("pack://application:,,,/app.ico")); } catch { }

            var title = new TextBlock { Text = "My Deck 업데이트", FontSize = 15, FontWeight = FontWeights.SemiBold, Foreground = DeckWindow.Text };
            var ver = new TextBlock { Text = $"v{from}  →  v{to}", FontSize = 12.5, Foreground = DeckWindow.Dim, Margin = new Thickness(0, 3, 0, 16) };
            _track.Child = _fill;
            var row = new Grid { Margin = new Thickness(0, 8, 0, 0) };
            row.Children.Add(_status); row.Children.Add(_pct);
            _close.Click += (s, e) => Close();
            var stack = new StackPanel { Margin = new Thickness(22, 18, 22, 18) };
            stack.Children.Add(title); stack.Children.Add(ver); stack.Children.Add(_track); stack.Children.Add(row); stack.Children.Add(_close);
            Content = stack;
            MouseLeftButtonDown += (s, e) => { try { DragMove(); } catch { } };
            SourceInitialized += (s, e) =>
            {
                var h = new WindowInteropHelper(this).Handle;
                int round = 2, dark = 1;
                DwmSetWindowAttribute(h, 33, ref round, 4);   // 둥근 모서리
                DwmSetWindowAttribute(h, 20, ref dark, 4);    // 어두운 테두리
            };
            _track.SizeChanged += (s, e) => Draw(_shown, false);
        }

        /// 상태 글자와 진행(0~100, -1 = 실패)
        public void SetState(string status, double progress)
        {
            bool failed = status.Contains("실패");
            _status.Text = failed ? status : status.StartsWith("받는 중") ? "받는 중" : status;
            _status.Foreground = failed ? DeckWindow.Err : DeckWindow.Dim;
            _pct.Text = failed || progress < 0 ? "" : $"{Math.Round(progress)}%";
            _close.Visibility = failed ? Visibility.Visible : Visibility.Collapsed;
            _fill.Background = failed ? DeckWindow.Err : DeckWindow.Accent;
            if (!failed && progress >= 0) Draw(progress, true);
        }

        void Draw(double p, bool animate)
        {
            if (p < 0) return;
            _shown = p;
            double w = Math.Max(0, _track.ActualWidth * Math.Clamp(p, 0, 100) / 100);
            if (!animate || _track.ActualWidth <= 0) { _fill.BeginAnimation(WidthProperty, null); _fill.Width = w; return; }
            _fill.BeginAnimation(WidthProperty, new DoubleAnimation(w, TimeSpan.FromMilliseconds(220)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } });
        }

        [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr h, int attr, ref int v, int size);
    }
}
