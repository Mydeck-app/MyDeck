using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Runtime.CompilerServices;
using Vortice.Direct2D1;
using Vortice.Direct3D;
using Vortice.Direct3D11;
using Vortice.DirectWrite;
using Vortice.DXGI;
using Vortice.Mathematics;
using WM = System.Windows.Media;
using WMI = System.Windows.Media.Imaging;

namespace MyDeck
{
    /// 그래픽카드(Direct3D·Direct2D) 공용 준비물: 장치, 그림·도형·글꼴 바꾸기
    static class Gpu
    {
        public static ID3D11Device D3D;
        public static IDXGIFactory2 Dxgi;
        public static ID2D1Factory1 D2F;
        public static ID2D1Device D2Dev;
        public static IDWriteFactory DW;
        public static ID2D1StrokeStyle RoundStroke, SlotDash;
        static IDXGIDevice _dxgiDev;

        public static void Init()
        {
            if (D3D != null) return;
            D3D11.D3D11CreateDevice(null, DriverType.Hardware, DeviceCreationFlags.BgraSupport,
                new[] { Vortice.Direct3D.FeatureLevel.Level_11_1, Vortice.Direct3D.FeatureLevel.Level_11_0, Vortice.Direct3D.FeatureLevel.Level_10_1, Vortice.Direct3D.FeatureLevel.Level_10_0 }, out var dev).CheckError();
            D3D = dev;
            _dxgiDev = D3D.QueryInterface<IDXGIDevice>();
            using (var adapter = _dxgiDev.GetAdapter()) { Dxgi = adapter.GetParent<IDXGIFactory2>(); Log.Write($"그래픽카드: {adapter.Description.Description}"); }
            D2F = D2D1.D2D1CreateFactory<ID2D1Factory1>(Vortice.Direct2D1.FactoryType.SingleThreaded);
            D2Dev = D2F.CreateDevice(_dxgiDev);
            DW = DWrite.DWriteCreateFactory<IDWriteFactory>();
            SlotDash = D2F.CreateStrokeStyle(new StrokeStyleProperties { DashStyle = Vortice.Direct2D1.DashStyle.Dash, DashCap = CapStyle.Round, MiterLimit = 10 });
            RoundStroke = D2F.CreateStrokeStyle(new StrokeStyleProperties { StartCap = CapStyle.Round, EndCap = CapStyle.Round, DashCap = CapStyle.Round, LineJoin = LineJoin.Round, MiterLimit = 10 });
        }

        // ---------- 색 ----------
        public static Color4 C(WM.Color c, double a = 1) => new((float)(c.R / 255.0), (float)(c.G / 255.0), (float)(c.B / 255.0), (float)(c.A / 255.0 * a));
        public static Color4 C(string hex, double a = 1) => C(((WM.SolidColorBrush)DeckWindow.Hex(hex)).Color, a);
        public static Color4 W(double a) => new(1, 1, 1, (float)a);
        public static Color4 K(double a) => new(0, 0, 0, (float)a);

        // ---------- 그림 ----------
        static readonly ConditionalWeakTable<WMI.BitmapSource, ID2D1Bitmap1> _bmps = new();
        /// WPF 그림 → 그래픽카드 그림 (한 번 바꾼 건 기억)
        public static ID2D1Bitmap1 Bmp(ID2D1DeviceContext ctx, WMI.BitmapSource src)
        {
            if (src == null) return null;
            if (_bmps.TryGetValue(src, out var hit)) return hit;
            try
            {
                WMI.BitmapSource s = src;
                if (s.Format != WM.PixelFormats.Pbgra32) { s = new WMI.FormatConvertedBitmap(s, WM.PixelFormats.Pbgra32, null, 0); }
                int w = s.PixelWidth, h = s.PixelHeight;
                var px = new byte[w * h * 4];
                s.CopyPixels(px, w * 4, 0);
                var b = Raw(ctx, w, h, px);
                _bmps.AddOrUpdate(src, b);
                return b;
            }
            catch (Exception e) { Log.Write("그림 바꾸기 실패: " + e.Message); return null; }
        }

        /// BGRA(미리 곱한 알파) 바이트 → 그래픽카드 그림
        public static unsafe ID2D1Bitmap1 Raw(ID2D1DeviceContext ctx, int w, int h, byte[] px)
        {
            var props = new BitmapProperties1(new Vortice.DCommon.PixelFormat(Format.B8G8R8A8_UNorm, Vortice.DCommon.AlphaMode.Premultiplied), 96, 96, BitmapOptions.None);
            fixed (byte* p = px) return ctx.CreateBitmap(new SizeI(w, h), (IntPtr)p, (uint)(w * 4), props);
        }

        // ---------- 아이콘 도형 (WPF 도형 → Direct2D 도형) ----------
        static readonly Dictionary<string, ID2D1PathGeometry> _icons = new(StringComparer.OrdinalIgnoreCase);
        public static ID2D1Geometry Icon(string name)
        {
            if (string.IsNullOrEmpty(name)) return null;
            if (_icons.TryGetValue(name, out var hit)) return hit;
            var g = Icons.GeometryOf(name);
            ID2D1PathGeometry pg = null;
            if (g != null)
                try { pg = Convert(g); }
                catch (Exception e) { Log.Write($"아이콘 {name} 바꾸기 실패: {e.Message}"); }
            _icons[name] = pg;
            return pg;
        }

        static Vector2 V(System.Windows.Point p) => new((float)p.X, (float)p.Y);

        public static ID2D1PathGeometry Convert(WM.Geometry g)
        {
            var path = WM.PathGeometry.CreateFromGeometry(g);
            var pg = D2F.CreatePathGeometry();
            using var sink = pg.Open();
            sink.SetFillMode(path.FillRule == WM.FillRule.Nonzero ? Vortice.Direct2D1.FillMode.Winding : Vortice.Direct2D1.FillMode.Alternate);
            foreach (var f in path.Figures)
            {
                sink.BeginFigure(V(f.StartPoint), f.IsFilled ? FigureBegin.Filled : FigureBegin.Hollow);
                var last = f.StartPoint;
                foreach (var seg in f.Segments)
                {
                    switch (seg)
                    {
                        case WM.LineSegment l: sink.AddLine(V(l.Point)); last = l.Point; break;
                        case WM.PolyLineSegment pl: foreach (var p in pl.Points) sink.AddLine(V(p)); if (pl.Points.Count > 0) last = pl.Points[^1]; break;
                        case WM.BezierSegment b: sink.AddBezier(new BezierSegment { Point1 = V(b.Point1), Point2 = V(b.Point2), Point3 = V(b.Point3) }); last = b.Point3; break;
                        case WM.PolyBezierSegment pb:
                            for (int i = 0; i + 2 < pb.Points.Count; i += 3) sink.AddBezier(new BezierSegment { Point1 = V(pb.Points[i]), Point2 = V(pb.Points[i + 1]), Point3 = V(pb.Points[i + 2]) });
                            if (pb.Points.Count > 0) last = pb.Points[^1];
                            break;
                        case WM.QuadraticBezierSegment q: sink.AddQuadraticBezier(new QuadraticBezierSegment { Point1 = V(q.Point1), Point2 = V(q.Point2) }); last = q.Point2; break;
                        case WM.PolyQuadraticBezierSegment pq:
                            for (int i = 0; i + 1 < pq.Points.Count; i += 2) sink.AddQuadraticBezier(new QuadraticBezierSegment { Point1 = V(pq.Points[i]), Point2 = V(pq.Points[i + 1]) });
                            if (pq.Points.Count > 0) last = pq.Points[^1];
                            break;
                        case WM.ArcSegment a:
                            sink.AddArc(new ArcSegment(V(a.Point), new Vortice.Mathematics.Size((float)a.Size.Width, (float)a.Size.Height), (float)a.RotationAngle,
                                a.SweepDirection == WM.SweepDirection.Clockwise ? SweepDirection.Clockwise : SweepDirection.CounterClockwise,
                                a.IsLargeArc ? ArcSize.Large : ArcSize.Small));
                            last = a.Point;
                            break;
                    }
                }
                sink.EndFigure(f.IsClosed ? FigureEnd.Closed : FigureEnd.Open);
            }
            sink.Close();
            return pg;
        }

        // ---------- 글꼴 ----------
        static IDWriteFontCollection _sys;
        static readonly Dictionary<string, string> _family = new();
        /// "A, B, C" 중 설치된 첫 글꼴 (한글은 윈도우가 알아서 맑은 고딕 등으로 채움)
        public static string Family(string list)
        {
            if (_family.TryGetValue(list, out var hit)) return hit;
            _sys ??= DW.GetSystemFontCollection(false);
            string pick = "Segoe UI";
            foreach (var n in list.Split(',').Select(x => x.Trim()).Where(x => x != ""))
                if (_sys.FindFamilyName(n, out _)) { pick = n; break; }
            return _family[list] = pick;
        }

        static readonly Dictionary<(string, float, int), IDWriteTextFormat> _fmts = new();
        public static IDWriteTextFormat Fmt(string family, float size, int weight)
        {
            size = MathF.Round(size * 4) / 4;
            if (_fmts.TryGetValue((family, size, weight), out var f)) return f;
            if (_fmts.Count > 300) { foreach (var x in _fmts.Values) x.Dispose(); _fmts.Clear(); }
            f = DW.CreateTextFormat(family, null, (FontWeight)weight, Vortice.DirectWrite.FontStyle.Normal, FontStretch.Normal, size, "ko-kr");
            f.WordWrapping = WordWrapping.NoWrap;
            return _fmts[(family, size, weight)] = f;
        }

        /// 글자 너비 (줄바꿈 없이, 끝 공백 포함)
        public static float TextWidth(string text, IDWriteTextFormat f)
        {
            using var l = DW.CreateTextLayout(text, f, 100000, 100000);
            return l.Metrics.WidthIncludingTrailingWhitespace;
        }
    }
}
