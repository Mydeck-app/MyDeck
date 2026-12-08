using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json.Nodes;
using System.Threading;
using System.Windows.Forms;

namespace MyDeck
{
    /// 화면 도구: 영역 글자 읽기(OCR) → 클립보드, 화면 색 고르기 → 클립보드, 앞에 있는 창 항상 위
    static class ScreenTools
    {
        static int _busy;

        public static string Run(JsonNode a)
        {
            var what = a.Str("what", "ocr");
            if (what == "topmost") return TopMost();
            if (Interlocked.Exchange(ref _busy, 1) == 1) throw new Exception("이미 고르는 중");
            try
            {
                return what switch
                {
                    "ocr" => OnSta(Ocr),
                    "color" => OnSta(PickColor),
                    _ => throw new Exception("모르는 화면 도구"),
                };
            }
            finally { _busy = 0; }
        }

        /// 클립보드·창은 STA 스레드에서 (버튼 누름은 다른 스레드에서 옴)
        static T OnSta<T>(Func<T> f)
        {
            T r = default; Exception ex = null;
            var t = new Thread(() => { try { r = f(); } catch (Exception e) { ex = e; } }) { IsBackground = true, Name = "screentool" };
            t.SetApartmentState(ApartmentState.STA);
            t.Start(); t.Join();
            if (ex != null) throw ex;
            return r;
        }

        // ---------- 글자 읽기 ----------
        static string Ocr()
        {
            var o = new Overlay(pick: false);
            Application.Run(o);
            if (o.Area is not Rectangle r) return "취소";
            Thread.Sleep(120);   // 고르는 화면이 사라진 뒤 찍음
            using var bmp = new Bitmap(r.Width, r.Height, PixelFormat.Format32bppArgb);
            using (var g = Graphics.FromImage(bmp)) g.CopyFromScreen(r.Location, Point.Empty, r.Size);
            // 작은 글씨는 키워서 읽어야 잘 읽힘
            Bitmap src = bmp;
            int scale = r.Height < 60 ? 3 : r.Height < 150 ? 2 : 1;
            if (scale > 1)
            {
                src = new Bitmap(r.Width * scale, r.Height * scale, PixelFormat.Format32bppArgb);
                using var g = Graphics.FromImage(src);
                g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
                g.DrawImage(bmp, 0, 0, src.Width, src.Height);
            }
            try
            {
                var text = Recognize(src);
                if (text == "") return "글자를 찾지 못함";
                Clipboard.SetText(text);
                var one = text.Replace("\r", "").Replace('\n', ' ');
                return "글자 복사: " + (one.Length > 24 ? one[..24] + "…" : one);
            }
            finally { if (!ReferenceEquals(src, bmp)) src.Dispose(); }
        }

        static string Recognize(Bitmap bmp)
        {
            var max = (int)Windows.Media.Ocr.OcrEngine.MaxImageDimension;
            if (bmp.Width > max || bmp.Height > max) throw new Exception("영역이 너무 큼");
            var data = bmp.LockBits(new Rectangle(0, 0, bmp.Width, bmp.Height), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
            var bytes = new byte[bmp.Width * bmp.Height * 4];
            try
            {
                for (int y = 0; y < bmp.Height; y++) Marshal.Copy(data.Scan0 + y * data.Stride, bytes, y * bmp.Width * 4, bmp.Width * 4);
            }
            finally { bmp.UnlockBits(data); }
            var buf = Windows.Security.Cryptography.CryptographicBuffer.CreateFromByteArray(bytes);
            using var sb = Windows.Graphics.Imaging.SoftwareBitmap.CreateCopyFromBuffer(buf, Windows.Graphics.Imaging.BitmapPixelFormat.Bgra8, bmp.Width, bmp.Height);
            var engine = Windows.Media.Ocr.OcrEngine.TryCreateFromLanguage(new Windows.Globalization.Language("ko"))
                      ?? Windows.Media.Ocr.OcrEngine.TryCreateFromUserProfileLanguages()
                      ?? throw new Exception("윈도우 글자 인식 언어팩 없음");
            var res = engine.RecognizeAsync(sb).AsTask().GetAwaiter().GetResult();
            return string.Join(Environment.NewLine, res.Lines.Select(l => Join(l))).Trim();
        }

        /// 한글은 글자마다 끊겨 나올 때가 있어 단어 사이 간격을 보고 붙임
        static string Join(Windows.Media.Ocr.OcrLine line)
        {
            var w = line.Words.ToList();
            if (w.Count == 0) return "";
            var sb = new StringBuilder(w[0].Text);
            for (int i = 1; i < w.Count; i++)
            {
                var prev = w[i - 1].BoundingRect; var cur = w[i].BoundingRect;
                double gap = cur.X - (prev.X + prev.Width), h = Math.Max(1, Math.Max(prev.Height, cur.Height));
                bool cjk = IsHangul(w[i - 1].Text) && IsHangul(w[i].Text);
                sb.Append(cjk && gap < h * 0.25 ? "" : " ").Append(w[i].Text);
            }
            return sb.ToString();
        }
        static bool IsHangul(string s) => s.Length > 0 && s.All(c => c >= 0xAC00 && c <= 0xD7A3);

        // ---------- 색 고르기 ----------
        static string PickColor()
        {
            var o = new Overlay(pick: true);
            Application.Run(o);
            if (o.At is not Point p) return "취소";
            Thread.Sleep(120);
            var dc = GetDC(IntPtr.Zero);
            uint c;
            try { c = GetPixel(dc, p.X, p.Y); }
            finally { ReleaseDC(IntPtr.Zero, dc); }
            if (c == 0xFFFFFFFF) throw new Exception("색 읽기 실패");
            var hex = $"#{c & 0xFF:X2}{(c >> 8) & 0xFF:X2}{(c >> 16) & 0xFF:X2}";
            Clipboard.SetText(hex);
            return "색 복사: " + hex;
        }

        /// 화면 전체를 덮는 고르기 창: 끌어서 영역 / 눌러서 한 점. Esc·오른쪽 클릭 = 취소
        sealed class Overlay : Form
        {
            readonly bool _pick;
            Point _a, _b; bool _drag;
            public Rectangle? Area; public Point? At;

            public Overlay(bool pick)
            {
                _pick = pick;
                FormBorderStyle = FormBorderStyle.None; ShowInTaskbar = false; TopMost = true;
                StartPosition = FormStartPosition.Manual; Bounds = SystemInformation.VirtualScreen;
                BackColor = Color.Black; Opacity = pick ? 0.01 : 0.28; Cursor = Cursors.Cross;
                DoubleBuffered = true; KeyPreview = true;
            }

            protected override void OnShown(EventArgs e) { base.OnShown(e); Activate(); }
            protected override void OnDeactivate(EventArgs e) { base.OnDeactivate(e); }
            protected override void OnKeyDown(KeyEventArgs e) { if (e.KeyCode == Keys.Escape) Close(); base.OnKeyDown(e); }

            protected override void OnMouseDown(MouseEventArgs e)
            {
                if (e.Button != MouseButtons.Left) { Close(); return; }
                if (_pick) { At = Cursor.Position; Close(); return; }
                _drag = true; _a = _b = e.Location; Invalidate();
            }
            protected override void OnMouseMove(MouseEventArgs e) { if (_drag) { _b = e.Location; Invalidate(); } }
            protected override void OnMouseUp(MouseEventArgs e)
            {
                if (!_drag) return;
                _drag = false;
                var r = Rect();
                if (r.Width >= 6 && r.Height >= 6) Area = new Rectangle(r.X + Bounds.X, r.Y + Bounds.Y, r.Width, r.Height);
                Close();
            }
            Rectangle Rect() => Rectangle.FromLTRB(Math.Min(_a.X, _b.X), Math.Min(_a.Y, _b.Y), Math.Max(_a.X, _b.X), Math.Max(_a.Y, _b.Y));
            protected override void OnPaint(PaintEventArgs e)
            {
                if (!_drag) return;
                var r = Rect();
                using var fill = new SolidBrush(Color.FromArgb(255, 70, 70, 70));
                e.Graphics.FillRectangle(fill, r);
                using var pen = new Pen(Color.White, 2);
                e.Graphics.DrawRectangle(pen, r);
            }
        }

        // ---------- 항상 위 ----------
        static string TopMost()
        {
            var h = GetForegroundWindow();
            GetWindowThreadProcessId(h, out var pid);
            if (h == IntPtr.Zero || pid == (uint)Environment.ProcessId) throw new Exception("앞에 있는 창 없음");
            bool top = (GetWindowLongPtrW(h, -20).ToInt64() & 0x8) != 0;   // WS_EX_TOPMOST
            SetWindowPos(h, top ? new IntPtr(-2) : new IntPtr(-1), 0, 0, 0, 0, 0x0001 | 0x0002 | 0x0010);   // NOSIZE | NOMOVE | NOACTIVATE
            var sb = new StringBuilder(256); GetWindowTextW(h, sb, sb.Capacity);
            var title = sb.ToString();
            if (title.Length > 20) title = title[..20] + "…";
            return (top ? "항상 위 해제" : "항상 위") + (title != "" ? ": " + title : "");
        }

        [DllImport("user32.dll")] static extern IntPtr GetDC(IntPtr h);
        [DllImport("user32.dll")] static extern int ReleaseDC(IntPtr h, IntPtr dc);
        [DllImport("gdi32.dll")] static extern uint GetPixel(IntPtr dc, int x, int y);
        [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
        [DllImport("user32.dll")] static extern IntPtr GetWindowLongPtrW(IntPtr h, int i);
        [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int cx, int cy, uint f);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetWindowTextW(IntPtr h, StringBuilder s, int n);
    }
}
