using System;
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Runtime.InteropServices;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;

namespace MyDeck
{
    /// 버튼 편집 창. 편집 화면은 폰과 같은 웹 화면을 씀 (공식 스트림덱도 설정 패널은 HTML).
    class EditorWindow : Window
    {
        static readonly string StatePath = Path.Combine(Paths.Data, "editor.json");
        public record Geo(double Left, double Top, double Width, double Height, bool Max);

        WebView2 _wv;
        bool _ready;
        string _hash;

        /// 특정 버튼/빈 칸을 열기 ("page=..&button=.." / "page=..&new=칸")
        public void Go(string hash)
        {
            _hash = hash;
            if (_ready && !string.IsNullOrEmpty(hash))
                _ = _wv.CoreWebView2.ExecuteScriptAsync($"location.hash = {System.Text.Json.JsonSerializer.Serialize("#" + hash + "&t=" + DateTime.Now.Ticks)}");
        }

        [DllImport("user32.dll")]
        static extern bool SetWindowPos(IntPtr hwnd, IntPtr after, int x, int y, int w, int h, uint flags);

        void RaiseEditor()
        {
            var hwnd = new WindowInteropHelper(this).Handle;
            if (hwnd != IntPtr.Zero)
                SetWindowPos(hwnd, IntPtr.Zero, 0, 0, 0, 0, 0x0001 | 0x0002 | 0x0010); // HWND_TOP, 현재 위치와 크기 유지
        }

        public void ShowInFront()
        {
            Activate();
            RaiseEditor(); // 이미 활성화되어 있으면 Activated가 다시 오지 않는다.
        }

        public EditorWindow(int port, string hash = null)
        {
            _hash = hash;
            Title = "My Deck 편집";
            Activated += (_, _) => RaiseEditor();
            Width = 1100; Height = 720; MinWidth = 640; MinHeight = 480;
            Background = DeckWindow.Bg;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            try
            {
                var g = JsonSerializer.Deserialize<Geo>(File.ReadAllText(StatePath));
                if (g.Width > 300 && g.Height > 200)
                {
                    WindowStartupLocation = WindowStartupLocation.Manual;
                    Left = g.Left; Top = g.Top; Width = g.Width; Height = g.Height;
                    if (g.Max) WindowState = WindowState.Maximized;
                }
            }
            catch { }
            try { Icon = System.Windows.Media.Imaging.BitmapFrame.Create(new Uri("pack://application:,,,/app.ico")); } catch { }

            var wv = new WebView2 { DefaultBackgroundColor = System.Drawing.Color.FromArgb(20, 20, 20) };
            _wv = wv;
            Content = wv;
            Loaded += async (s, e) =>
            {
                try
                {
                    var env = await CoreWebView2Environment.CreateAsync(null, Paths.WebView);
                    await wv.EnsureCoreWebView2Async(env);
                    var st = wv.CoreWebView2.Settings;
                    st.AreDefaultContextMenusEnabled = false;
                    st.IsStatusBarEnabled = false;
                    st.IsZoomControlEnabled = false;
                    st.AreBrowserAcceleratorKeysEnabled = false;
                    st.IsSwipeNavigationEnabled = false;
                    wv.CoreWebView2.NewWindowRequested += (o, a) => a.Handled = true;
                    wv.CoreWebView2.DownloadStarting += (o, a) =>
                    {
                        // 백업 내보내기: 저장 위치를 물어봄
                        var dlg = new Microsoft.Win32.SaveFileDialog { FileName = Path.GetFileName(a.ResultFilePath), Filter = "JSON|*.json" };
                        if (dlg.ShowDialog(this) == true) a.ResultFilePath = dlg.FileName; else a.Cancel = true;
                        a.Handled = true;
                    };
                    wv.CoreWebView2.Navigate($"http://localhost:{port}/?editor=1" + (string.IsNullOrEmpty(_hash) ? "" : "#" + _hash));
                    _ready = true;
                }
                catch (Exception ex)
                {
                    Content = new TextBlock
                    {
                        Text = "편집 화면 열기 실패 (WebView2 런타임 필요)\n" + ex.Message,
                        Foreground = DeckWindow.Text, Margin = new Thickness(20), TextWrapping = TextWrapping.Wrap,
                    };
                }
            };
            Closing += (s, e) =>
            {
                try
                {
                    var r = RestoreBounds;
                    File.WriteAllText(StatePath, JsonSerializer.Serialize(new Geo(r.Left, r.Top, r.Width, r.Height, WindowState == WindowState.Maximized)));
                }
                catch { }
            };
            // 닫으면 웹 화면(브라우저 프로세스)까지 바로 끔: 남아 있으면 그래픽카드를 같이 써서 버튼판 장면 수가 떨어짐
            Closed += (s, e) => { try { _wv?.Dispose(); } catch { } _wv = null; _ready = false; };
            // 내려 두면 웹 화면을 멈춤 (움직이는 그림·효과를 안 그림), 다시 열면 이어서
            StateChanged += async (s, e) =>
            {
                if (!_ready || _wv?.CoreWebView2 == null) return;
                try
                {
                    if (WindowState == WindowState.Minimized) { _wv.Visibility = Visibility.Hidden; await _wv.CoreWebView2.TrySuspendAsync(); }
                    else if (_wv.CoreWebView2.IsSuspended || _wv.Visibility != Visibility.Visible) { _wv.CoreWebView2.Resume(); _wv.Visibility = Visibility.Visible; }
                }
                catch (Exception ex) { Log.Write("편집 창 멈춤/이어서 실패: " + ex.Message); }
            };
            SourceInitialized += (s, e) =>
            {
                // 어두운 제목 표시줄
                var h = new WindowInteropHelper(this).Handle;
                int on = 1;
                DwmSetWindowAttribute(h, 20, ref on, 4);
            };
        }

        [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr h, int attr, ref int v, int size);
    }
}
