using System;
using System.Runtime.CompilerServices;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows.Media.Animation;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using WPath = System.Windows.Shapes.Path;

namespace MyDeck
{
    /// web/icons.json 의 선 아이콘(24x24)을 WPF 도형으로
    static class Icons
    {
        static readonly Dictionary<string, Geometry> Map = new(StringComparer.OrdinalIgnoreCase);

        public static void Load()
        {
            try
            {
                var d = JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(Path.Combine(Paths.Web, "icons.json")));
                foreach (var kv in d)
                {
                    try { var g = Geometry.Parse(kv.Value); g.Freeze(); Map[kv.Key] = g; }
                    catch (Exception e) { Log.Write($"아이콘 {kv.Key} 해석 실패: {e.Message}"); }
                }
            }
            catch (Exception e) { Log.Write("icons.json 읽기 실패: " + e.Message); }
        }

        public static FrameworkElement Make(string name, Brush stroke, double size, double thickness = 2, bool norm = false)
        {
            if (string.IsNullOrEmpty(name) || !Map.TryGetValue(name, out var g)) return null;
            var path = new WPath
            {
                Data = g, Stroke = stroke, StrokeThickness = norm ? thickness / Norm(name).k : thickness,
                StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round, StrokeLineJoin = PenLineJoin.Round,
            };
            if (norm)
            {
                var (k, cx, cy) = Norm(name);
                path.RenderTransform = new MatrixTransform(k, 0, 0, k, 12 - cx * k, 12 - cy * k);
            }
            var canvas = new Canvas { Width = 24, Height = 24 };
            canvas.Children.Add(path);
            return new Viewbox { Width = size, Height = size, Child = canvas, Stretch = Stretch.Uniform };
        }

        static readonly Dictionary<string, (double k, double cx, double cy)> _norm = new(StringComparer.OrdinalIgnoreCase);
        /// 버튼 아이콘을 같은 크기 · 한가운데로: 긴 변이 18이 되게 하는 배율(0.9~1.25)과 도형 가운데 (웹 keySvg와 같음)
        internal static (double k, double cx, double cy) Norm(string name)
        {
            if (string.IsNullOrEmpty(name) || GeometryOf(name) is not { } g) return (1, 12, 12);
            if (_norm.TryGetValue(name, out var n)) return n;
            var b = g.Bounds;
            return _norm[name] = b.IsEmpty ? (1, 12, 12) : (Math.Clamp(18 / Math.Max(1, Math.Max(b.Width, b.Height)), 0.9, 1.25), b.X + b.Width / 2, b.Y + b.Height / 2);
        }

        /// 아이콘 도형 (그래픽카드 버튼판용)
        internal static Geometry GeometryOf(string name) => !string.IsNullOrEmpty(name) && Map.TryGetValue(name, out var g) ? g : null;

        static readonly ConditionalWeakTable<BitmapSource, StrongBox<(int w, int h, byte[] px)>> SampleCache = new();
        static readonly System.Runtime.CompilerServices.ConditionalWeakTable<BitmapSource, StrongBox<(double r, double g, double b)>> AvgCache = new();
        /// 그림의 평균색 (0~1, 투명한 곳은 덜 셈). 장면마다 한 번만 계산해 둠
        internal static (double r, double g, double b)? AvgColor(BitmapSource src)
        {
            if (src == null) return null;
            if (AvgCache.TryGetValue(src, out var hit)) return hit.Value;
            var p = SamplePixels(src);
            if (p == null) return null;
            double r = 0, g = 0, b = 0, n = 0;
            var px = p.Value.px;
            for (int i = 0; i < px.Length; i += 16) { double a = px[i + 3] / 255.0; b += px[i] * a; g += px[i + 1] * a; r += px[i + 2] * a; n += a; }
            var v = n > 0 ? (r / n / 255, g / n / 255, b / n / 255) : (0.25, 0.25, 0.25);
            AvgCache.AddOrUpdate(src, new StrongBox<(double r, double g, double b)>(v));
            return v;
        }

        static (int w, int h, byte[] px)? SamplePixels(BitmapSource src)
        {
            if (src == null) return null;
            if (SampleCache.TryGetValue(src, out var cached)) return cached.Value;
            try
            {
                int w = src.PixelWidth, h = src.PixelHeight;
                if (w <= 0 || h <= 0) return null;
                int sw = Math.Min(w, 64), sh = Math.Min(h, 64);
                BitmapSource s = src;
                if (w > 64 || h > 64)
                    s = new TransformedBitmap(s, new ScaleTransform((double)sw / w, (double)sh / h));
                if (s.Format != PixelFormats.Bgra32)
                    s = new FormatConvertedBitmap(s, PixelFormats.Bgra32, null, 0);
                int rw = s.PixelWidth, rh = s.PixelHeight;
                var px = new byte[rw * rh * 4];
                s.CopyPixels(px, rw * 4, 0);
                var hit = (w: rw, h: rh, px);
                SampleCache.AddOrUpdate(src, new StrongBox<(int w, int h, byte[] px)>(hit));
                return hit;
            }
            catch { return null; }
        }

        static (double r, double g, double b, double a) SampleAt((int w, int h, byte[] px) img, double u, double v)
        {
            int x = Math.Clamp((int)(u * img.w), 0, img.w - 1);
            int y = Math.Clamp((int)(v * img.h), 0, img.h - 1);
            int i = (y * img.w + x) * 4;
            return (img.px[i + 2], img.px[i + 1], img.px[i], img.px[i + 3] / 255.0);
        }

        static void Blend(ref double r, ref double g, ref double b, double sr, double sg, double sb, double sa)
        {
            if (sa <= 0) return;
            r = sr * sa + r * (1 - sa);
            g = sg * sa + g * (1 - sa);
            b = sb * sa + b * (1 - sa);
        }

        /// 버튼 실제 배경(페이지 배경 + 버튼 색 + 버튼 그림)의 글자 영역 밝기 (true면 어두운 글자)
        internal static bool IsBackdropLight(
            BitmapSource pageBg, double bgRelX, double bgRelY, double bgW, double bgH, double bgOp,
            Color btnColor, bool transparent, double bgA, double ko, bool neon,
            BitmapSource btnImg, bool cover, double imgOp, double iz, double ix, double iy,
            string labelPos = "below", double labelX = 50, double labelY = 50, bool statPanel = false)
            => Backdrop(pageBg, bgRelX, bgRelY, bgW, bgH, bgOp, btnColor, transparent, bgA, ko, neon, btnImg, cover, imgOp, iz, ix, iy, labelPos, labelX, labelY, statPanel).lum > 0.56;

        /// 글자 '자동' 색: 글씨 뒤 대표색의 색조를 살린 아주 밝은(또는 어두운) 색.
        /// 뒤가 얼룩덜룩하거나 중간 밝기면 글씨에 딱 붙는 반대 밝기 테두리 색도 줌 (배경은 안 건드림)
        /// 후보: 뒤 색조의 아주 밝은·진한 색, 보색의 밝은·진한 색, 흰·검 → 뒤 대표색과 대비가 가장 큰 것 (색 있는 후보 조금 우대).
        /// sh·shA: 옅은 반대 밝기 그림자 (뒤가 얼룩덜룩할수록 진하게). 웹 autoText와 같은 계산
        internal static (string fg, string sh, double shA) AutoText((double r, double g, double b, double lum, double sd) s)
        {
            RgbToHsl(s.r / 255, s.g / 255, s.b / 255, out double h, out double sat, out _);
            double lb = RelLum(s.r, s.g, s.b), hc = (h + 0.5) % 1, cs = Math.Clamp(sat, 0.35, 0.7);
            var cand = new (string c, double w)[] {
                (HslHex(h, Math.Min(sat, 0.5) * 0.9, 0.93), 1.03), (HslHex(h, Math.Min(sat, 0.5) * 0.9, 0.12), 1.03),
                (HslHex(hc, cs, 0.86), 1), (HslHex(hc, cs, 0.18), 1), ("#ffffff", 0.96), ("#111111", 0.96) };   // 대비 7까지만 비교 → 다 넘으면 색 있는 후보가 이김
            string best = cand[0].c; double bs = -1;
            foreach (var (c, w) in cand)
            {
                var (r, g, b) = HexRgb(c);
                double l = RelLum(r, g, b), sc = Math.Min((Math.Max(l, lb) + 0.05) / (Math.Min(l, lb) + 0.05), 7) * w;
                if (sc > bs) { bs = sc; best = c; }
            }
            var (br, bg2, bb) = HexRgb(best);
            bool light = RelLum(br, bg2, bb) > 0.4;
            double busy = Math.Min(1, s.sd / 0.2);
            return (best, light ? HslHex(h, Math.Min(sat, 0.4), 0.06) : HslHex(h, Math.Min(sat, 0.3), 0.96), 0.4 + 0.35 * busy);
        }
        static double RelLum(double r, double g, double b)
        {
            static double f(double v) { v /= 255; return v <= 0.03928 ? v / 12.92 : Math.Pow((v + 0.055) / 1.055, 2.4); }
            return 0.2126 * f(r) + 0.7152 * f(g) + 0.0722 * f(b);
        }
        static (double r, double g, double b) HexRgb(string hex)
        {
            int n = Convert.ToInt32(hex.TrimStart('#'), 16);
            return ((n >> 16) & 255, (n >> 8) & 255, n & 255);
        }
        /// 토널 판 색 (0~1 RGB): 같은 색조, 채도 55% 아래, 밝기 24%
        internal static string Tonal(double r, double g, double b) { RgbToHsl(r, g, b, out var h, out var s, out _); return HslHex(h, Math.Min(s, 0.55), 0.24); }
        static void RgbToHsl(double r, double g, double b, out double h, out double s, out double l)
        {
            double mx = Math.Max(r, Math.Max(g, b)), mn = Math.Min(r, Math.Min(g, b));
            l = (mx + mn) / 2; h = 0; s = 0;
            if (mx - mn < 1e-6) return;
            double d = mx - mn;
            s = l > 0.5 ? d / (2 - mx - mn) : d / (mx + mn);
            h = mx == r ? (g - b) / d + (g < b ? 6 : 0) : mx == g ? (b - r) / d + 2 : (r - g) / d + 4;
            h /= 6;
        }
        static (double r, double g, double b) HslRgb(double h, double s, double l)
        {
            double q = l < 0.5 ? l * (1 + s) : l + s - l * s, p = 2 * l - q;
            double f(double t) { if (t < 0) t += 1; if (t > 1) t -= 1; return Math.Clamp(t < 1 / 6.0 ? p + (q - p) * 6 * t : t < 0.5 ? q : t < 2 / 3.0 ? p + (q - p) * (2 / 3.0 - t) * 6 : p, 0, 1); }
            return (f(h + 1 / 3.0), f(h), f(h - 1 / 3.0));
        }
        static string HslHex(double h, double s, double l)
        {
            var (r, g, b) = HslRgb(h, s, l);
            int c(double v) => (int)Math.Round(v * 255);
            return $"#{c(r):x2}{c(g):x2}{c(b):x2}";
        }
        /// 앰비언트 빛 색 (0~1 RGB): 같은 색조, 채도 50% 이상, 밝기 62% (흰빛으로 바래지 않게). 웹 glowHex와 같은 계산
        internal static (double r, double g, double b) Glow(double r, double g, double b)
        {
            RgbToHsl(r, g, b, out var h, out var s, out _);
            return HslRgb(h, s < 0.05 ? s : Math.Max(s, 0.5), 0.62);
        }

        /// 글자 영역 15점의 평균 색 · 밝기 · 밝기 흩어짐
        internal static (double r, double g, double b, double lum, double sd) Backdrop(
            BitmapSource pageBg, double bgRelX, double bgRelY, double bgW, double bgH, double bgOp,
            Color btnColor, bool transparent, double bgA, double ko, bool neon,
            BitmapSource btnImg, bool cover, double imgOp, double iz, double ix, double iy,
            string labelPos = "below", double labelX = 50, double labelY = 50, bool statPanel = false,
            double keyPx = 0, double[] reg = null, double fitZ = 1, double fitX = 0.5, double fitY = 0.5)
        {
            // keyPx: 버튼 한 변(px). 글씨 칸 자리 u·v(0~1)를 배경 위 px로 바꿀 때 씀 (예전엔 빠져서 버튼 왼쪽 위 한 점만 봤음)
            // reg: 글씨 칸 자리 [u0,u1,v0,v1]. fit*: 배경 위치·크기 (z배, x·y 0~1)
            var bgPx = bgOp > 0 && bgW > 0 && bgH > 0 ? SamplePixels(pageBg) : null;
            var imgPx = imgOp > 0 ? SamplePixels(btnImg) : null;
            double u0 = 0.15, u1 = 0.85, v0 = 0.64, v1 = 0.92;
            if (statPanel) { v0 = 0.15; v1 = 0.85; }
            else if (cover || labelPos != "below")
            {
                if (labelPos == "top") { v0 = 0.06; v1 = 0.34; }
                else if (labelPos == "middle") { v0 = 0.34; v1 = 0.66; }
                else if (labelPos == "free")
                {
                    double lx = Math.Clamp(labelX / 100.0, 0, 1), ly = Math.Clamp(labelY / 100.0, 0, 1);
                    u0 = Math.Max(0, lx - 0.25); u1 = Math.Min(1, lx + 0.25);
                    v0 = Math.Max(0, ly - 0.14); v1 = Math.Min(1, ly + 0.14);
                }
            }
            else { v0 = 0.79; v1 = 0.95; }
            if (reg is { Length: 4 }) { u0 = reg[0]; u1 = reg[1]; v0 = reg[2]; v1 = reg[3]; }

            double bgFitW = 1, bgFitH = 1, bgOffX = 0, bgOffY = 0;
            if (bgPx != null && pageBg != null)
            {
                double sc = Math.Max(bgW / pageBg.PixelWidth, bgH / pageBg.PixelHeight) * Math.Max(1, fitZ);
                bgFitW = pageBg.PixelWidth * sc; bgFitH = pageBg.PixelHeight * sc;
                bgOffX = (bgW - bgFitW) * fitX; bgOffY = (bgH - bgFitH) * fitY;
            }

            double sum = 0, sum2 = 0, sr = 0, sg = 0, sb = 0;
            int cnt = 0;
            for (int yi = 0; yi < 3; yi++)
            {
                double v = v0 + (v1 - v0) * (yi + 0.5) / 3.0;
                for (int xi = 0; xi < 5; xi++)
                {
                    double u = u0 + (u1 - u0) * (xi + 0.5) / 5.0;
                    double r = 20, g = 20, b = 20;   // #141414
                    if (bgPx != null)
                    {
                        double bu = (bgRelX + u * keyPx - bgOffX) / bgFitW;
                        double bv = (bgRelY + v * keyPx - bgOffY) / bgFitH;
                        if (bu >= 0 && bu <= 1 && bv >= 0 && bv <= 1)
                        {
                            var s = SampleAt(bgPx.Value, bu, bv);
                            Blend(ref r, ref g, ref b, s.r, s.g, s.b, s.a * bgOp);
                        }
                    }
                    if (!transparent)
                        Blend(ref r, ref g, ref b, btnColor.R, btnColor.G, btnColor.B, (btnColor.A / 255.0) * bgA * ko);
                    if (neon)
                        Blend(ref r, ref g, ref b, 8, 8, 10, (184 / 255.0) * ko);
                    if (imgPx != null && (cover || labelPos != "below"))
                    {
                        double sw = btnImg.PixelWidth, sh = btnImg.PixelHeight;
                        if (sw > 0 && sh > 0)
                        {
                            if (cover)
                            {
                                double z = Math.Max(1, iz), rw = Math.Max(1, sw / sh), rh = Math.Max(1, sh / sw);
                                double wf = 1 / (rw * z), hf = 1 / (rh * z);
                                double cx = Math.Clamp(0.5 - ix / (rw * z), wf / 2, 1 - wf / 2);
                                double cy = Math.Clamp(0.5 - iy / (rh * z), hf / 2, 1 - hf / 2);
                                var s = SampleAt(imgPx.Value, cx - wf / 2 + u * wf, cy - hf / 2 + v * hf);
                                Blend(ref r, ref g, ref b, s.r, s.g, s.b, s.a * imgOp);
                            }
                            else
                            {
                                double box = 0.66;
                                double bx = (u - 0.5) / box - ix, by = (v - 0.5) / box - iy;
                                double lx = bx / iz + 0.5, ly = by / iz + 0.5;
                                double k = Math.Min(1.0 / sw, 1.0 / sh);
                                double dw = sw * k, dh = sh * k;
                                double iu = (lx - (1 - dw) / 2) / dw, iv = (ly - (1 - dh) / 2) / dh;
                                if (iu >= 0 && iu <= 1 && iv >= 0 && iv <= 1)
                                {
                                    var s = SampleAt(imgPx.Value, iu, iv);
                                    Blend(ref r, ref g, ref b, s.r, s.g, s.b, s.a * imgOp);
                                }
                            }
                        }
                    }
                    double y = (0.299 * r + 0.587 * g + 0.114 * b) / 255.0;
                    sum += y; sum2 += y * y; sr += r; sg += g; sb += b;
                    cnt++;
                }
            }
            if (cnt == 0) return (20, 20, 20, 0.08, 0);
            double m = sum / cnt;
            return (sr / cnt, sg / cnt, sb / cnt, m, Math.Sqrt(Math.Max(0, sum2 / cnt - m * m)));
        }

        /// 그림 파일 한 장 (긴 변 256으로 읽어 둔 것). GIF면 첫 장면
        internal static BitmapSource StillOf(string f)
        {
            try
            {
                var at = File.GetLastWriteTimeUtc(f);
                lock (ImgCache)
                {
                    if (!ImgCache.TryGetValue(f, out var hit) || hit.at != at)
                    {
                        var b = new BitmapImage();
                        b.BeginInit();
                        b.CacheOption = BitmapCacheOption.OnLoad;
                        b.UriSource = new Uri(f);
                        b.DecodePixelWidth = 256;
                        b.EndInit();
                        b.Freeze();
                        if (ImgCache.Count > 200) ImgCache.Clear();
                        ImgCache[f] = hit = (at, b);
                    }
                    return hit.img;
                }
            }
            catch { return null; }
        }

        /// 움직이는 GIF의 장면들. 아직 안 합쳤으면 뒤에서 합치고 다 되면 ready (다른 스레드에서 불림), 그동안 null
        internal static (List<BitmapSource> frames, List<TimeSpan> delays, TimeSpan total)? GifOf(string f, Action ready)
        {
            if (!f.EndsWith(".gif", StringComparison.OrdinalIgnoreCase)) return null;
            var anim = GifCached(f, out var known);
            if (anim != null || known) return anim;
            GifLater(f, a => ready?.Invoke());
            return null;
        }

        /// 이 GIF가 지금 몇 번째 시간인지 (같은 GIF는 늘 같은 시계)
        internal static TimeSpan GifTime(List<BitmapSource> frames)
        {
            lock (GifEpoch)
            {
                if (!GifEpoch.TryGetValue(frames, out var e)) { e = new StrongBox<TimeSpan>(AnimTime.Elapsed); GifEpoch.Add(frames, e); }
                return AnimTime.Elapsed - e.Value;
            }
        }

        static readonly string[] ImageExts = { ".png", ".jpg", ".jpeg", ".gif", ".webp", ".bmp" };
        public static bool IsImageFile(string path) => ImageExts.Contains(Path.GetExtension(path ?? "").ToLowerInvariant());

        /// 이미지 파일을 아이콘 폴더로 복사하고 "/icons/xxx.png" 주소를 돌려줌
        public static string Import(string file)
        {
            if (!IsImageFile(file) || !File.Exists(file)) throw new Exception("png, jpg, gif, webp, bmp 이미지만 가능");
            if (new FileInfo(file).Length > 100L * 1024 * 1024) throw new Exception("100MB 초과 이미지 불가");
            var ext = Path.GetExtension(file).ToLowerInvariant().Replace(".jpeg", ".jpg").TrimStart('.');
            return Save(File.ReadAllBytes(file), ext);
        }

        public const int MaxSide = 1536;             // 고밀도 화면에서 확대할 정지 버튼 그림
        const int MaxGifSide = 512;                 // 애니메이션은 프레임 메모리 제한 유지
        public const int MaxGifIn = 60 * 1024 * 1024;   // 넣을 수 있는 움직이는 GIF 원본
        public const int MaxGifOut = 15 * 1024 * 1024;  // 줄인 뒤에도 이보다 크면 거절 (장면이 너무 많음)

        /// 이미지 바이트를 아이콘 폴더에 저장. 큰 정지 그림은 긴 변 1536px로 줄여 PNG로 (메모리·용량 절약)
        public static string Save(byte[] bytes, string ext, int maxSide = MaxSide)
        {
            ext = ext.ToLowerInvariant() switch { "jpeg" => "jpg", var x => x };
            if (ext == "gif")
            {
                if (bytes.Length > MaxGifIn) throw new Exception("움직이는 GIF: 60MB 이하만 가능");
                var g = ShrinkGif(bytes);   // 움직임은 그대로, 장면마다 크기만 줄임
                if (g != null) bytes = g;
                if (bytes.Length > MaxGifOut) throw new Exception("GIF 길이 초과 (줄여도 15MB 초과)");
            }
            else if (ext != "svg" && ext != "ico")
            {
                var small = Shrink(bytes, maxSide, out var readable);
                if (small != null) { bytes = small; ext = maxSide > MaxSide ? "jpg" : "png"; }
                else if (!readable && bytes.Length > 4 * 1024 * 1024) throw new Exception("이미지 읽기 실패 (png·jpg로 변환 필요)");
            }
            var name = Convert.ToHexString(System.Security.Cryptography.RandomNumberGenerator.GetBytes(16)).ToLowerInvariant() + "." + ext;
            File.WriteAllBytes(Path.Combine(Paths.Icons, name), bytes);
            return "/icons/" + name;
        }

        /// 긴 변이 maxSide보다 크거나 용량이 크면 줄인 그림, 아니면(이미 작으면) null. 못 읽으면 null + readable=false
        /// 배경용(maxSide가 MaxSide보다 큼)은 사진이 많아 JPG(품질 92)로 — PNG는 2560px 사진이면 10MB를 넘기도 함
        static byte[] Shrink(byte[] bytes, int maxSide, out bool readable)
        {
            readable = false;
            try
            {
                int w, h;
                using (var ms = new MemoryStream(bytes))
                {
                    var dec = BitmapDecoder.Create(ms, BitmapCreateOptions.DelayCreation | BitmapCreateOptions.IgnoreColorProfile, BitmapCacheOption.None);
                    w = dec.Frames[0].PixelWidth; h = dec.Frames[0].PixelHeight;
                }
                readable = true;
                bool big = maxSide > MaxSide;
                if (Math.Max(w, h) <= maxSide && bytes.Length <= (big ? 3 : 1) * 1024 * 1024) return null;
                var bi = new BitmapImage();
                bi.BeginInit();
                bi.CacheOption = BitmapCacheOption.OnLoad;
                bi.CreateOptions = BitmapCreateOptions.IgnoreColorProfile;
                bi.StreamSource = new MemoryStream(bytes);
                if (w >= h) bi.DecodePixelWidth = Math.Min(w, maxSide); else bi.DecodePixelHeight = Math.Min(h, maxSide);
                bi.EndInit();
                bi.Freeze();
                BitmapEncoder enc = big ? new JpegBitmapEncoder { QualityLevel = 92 } : new PngBitmapEncoder();
                enc.Frames.Add(BitmapFrame.Create(bi));
                using var outMs = new MemoryStream();
                enc.Save(outMs);
                return outMs.ToArray();
            }
            catch { return null; }
        }

        public static FrameworkElement FromImage(string url, double size, bool cover = false)
        {
            var f = Paths.IconFile(url);
            if (f == null || f.EndsWith(".svg", StringComparison.OrdinalIgnoreCase)) return null;
            try
            {
                // 꽉 채우기(cover)는 Image의 UniformToFill이 가운데가 아니라 왼쪽 위를 보여 줘서(크기를 정해 두면 넘친 부분이 오른쪽·아래로 잘림),
                // 가운데를 기준으로 채우는 ImageBrush로 그림
                var img = new Image { Width = size, Height = size, Stretch = Stretch.Uniform };
                RenderOptions.SetBitmapScalingMode(img, BitmapScalingMode.HighQuality);
                ImageBrush brush = null;
                FrameworkElement shown = img;
                if (cover)
                {
                    brush = new ImageBrush { Stretch = Stretch.UniformToFill, AlignmentX = AlignmentX.Center, AlignmentY = AlignmentY.Center };
                    var box = new Border { Width = size, Height = size, Background = brush };
                    RenderOptions.SetBitmapScalingMode(box, BitmapScalingMode.HighQuality);
                    shown = box;
                }
                bool isGif = f.EndsWith(".gif", StringComparison.OrdinalIgnoreCase);
                bool known = true;
                var anim = isGif ? GifCached(f, out known) : null;
                if (anim != null) { Attach(shown, brush, img, anim.Value); return shown; }
                if (isGif && !known)
                {
                    // 처음 보는 움직이는 GIF: 장면 합치기는 무거워서(켤 때 버벅임) 뒤에서 하고, 그동안은 첫 장면을 멈춘 그림으로
                    var disp = shown.Dispatcher; var wr = new WeakReference<FrameworkElement>(shown);
                    GifLater(f, a => disp.BeginInvoke(new Action(() =>
                    {
                        if (!wr.TryGetTarget(out var el)) return;
                        Attach(el, brush, img, a);
                        AnimAttached?.Invoke(el);
                    }), System.Windows.Threading.DispatcherPriority.Background));
                }
                // 한 번 읽은 그림은 기억해 둠 (장을 넘길 때마다 파일에서 다시 읽으면 넘기기가 끊김)
                var at = File.GetLastWriteTimeUtc(f);
                BitmapSource bi;
                lock (ImgCache)
                {
                    if (!ImgCache.TryGetValue(f, out var hit) || hit.at != at)
                    {
                        var b = new BitmapImage();
                        b.BeginInit();
                        b.CacheOption = BitmapCacheOption.OnLoad;
                        b.UriSource = new Uri(f);
                        b.DecodePixelWidth = 256;
                        b.EndInit();
                        b.Freeze();
                        if (ImgCache.Count > 200) ImgCache.Clear();
                        ImgCache[f] = hit = (at, b);
                    }
                    bi = hit.img;
                }
                if (brush != null) brush.ImageSource = bi; else img.Source = bi;
                return shown;
            }
            catch { return null; }
        }

        /// 뒤에서 준비된 GIF가 버튼에 붙었을 때 (창이 숨어 있으면 멈추게 하려고)
        public static event Action<FrameworkElement> AnimAttached;

        /// 움직이는 GIF: 프레임을 미리 합쳐 두고 Source를 돌려 가며 보여 줌 (창이 숨으면 멈춤)
        static void Attach(FrameworkElement shown, ImageBrush brush, Image img, (List<BitmapSource> frames, List<TimeSpan> delays, TimeSpan total) anim)
        {
            if (brush != null) brush.ImageSource = anim.frames[0]; else img.Source = anim.frames[0];
            var a = new ObjectAnimationUsingKeyFrames { Duration = anim.total, RepeatBehavior = RepeatBehavior.Forever };
            // 그리는 속도를 GIF 장면 속도로 제한 (안 하면 모니터 주사율(예: 160Hz)로 창 전체를 계속 다시 그려 CPU 한 코어를 씀)
            var minDelay = anim.delays.Where(d => d.TotalMilliseconds >= 10).DefaultIfEmpty(TimeSpan.FromMilliseconds(100)).Min();
            Timeline.SetDesiredFrameRate(a, (int)Math.Clamp(Math.Ceiling(1000 / minDelay.TotalMilliseconds), 5, 30));
            var t = TimeSpan.Zero;
            for (int i = 0; i < anim.frames.Count; i++)
            {
                a.KeyFrames.Add(new DiscreteObjectKeyFrame(anim.frames[i], KeyTime.FromTimeSpan(t)));
                t += anim.delays[i];
            }
            var clock = a.CreateClock();
            // 같은 GIF는 늘 같은 시계로: 버튼을 새로 만들어도 처음부터가 아니라 멈췄던/지금 장면부터 이어서
            TimeSpan epoch;
            lock (GifEpoch) { if (!GifEpoch.TryGetValue(anim.frames, out var e)) { e = new StrongBox<TimeSpan>(AnimTime.Elapsed); GifEpoch.Add(anim.frames, e); } epoch = e.Value; }
            if (anim.total.Ticks > 0) clock.Controller?.Seek(TimeSpan.FromTicks((AnimTime.Elapsed - epoch).Ticks % anim.total.Ticks), TimeSeekOrigin.BeginTime);
            if (brush != null) brush.ApplyAnimationClock(ImageBrush.ImageSourceProperty, clock);
            else img.ApplyAnimationClock(Image.SourceProperty, clock);
            shown.Tag = clock;
            lock (Animated) Animated.Add(new WeakReference<FrameworkElement>(shown));
        }

        // GIF 공용 시계: 창 크기를 끄는 동안엔 멈춰서, 놓은 뒤 새로 만든 버튼도 멈췄던 장면 바로 다음부터 움직임
        static readonly System.Diagnostics.Stopwatch AnimTime = System.Diagnostics.Stopwatch.StartNew();
        static readonly System.Runtime.CompilerServices.ConditionalWeakTable<List<BitmapSource>, StrongBox<TimeSpan>> GifEpoch = new();
        public static void HoldTime(bool hold) { if (hold) AnimTime.Stop(); else AnimTime.Start(); }

        static readonly HashSet<string> GifSingle = new(StringComparer.OrdinalIgnoreCase);   // 한 장짜리 GIF
        static (List<BitmapSource> frames, List<TimeSpan> delays, TimeSpan total)? GifCached(string file, out bool known)
        {
            lock (GifCache)
            {
                if (GifCache.TryGetValue(file, out var c)) { known = true; return c; }
                known = GifSingle.Contains(file);
                return null;
            }
        }

        // GIF 장면 합치기를 한 줄로 차례차례 (WPF 그리기는 STA 스레드에서만 됨)
        static readonly System.Collections.Concurrent.BlockingCollection<string> GifQueue = new();
        static readonly Dictionary<string, List<Action<(List<BitmapSource> frames, List<TimeSpan> delays, TimeSpan total)>>> GifWait = new(StringComparer.OrdinalIgnoreCase);
        static System.Threading.Thread _gifWorker;
        static void GifLater(string file, Action<(List<BitmapSource> frames, List<TimeSpan> delays, TimeSpan total)> done)
        {
            lock (GifWait)
            {
                if (GifWait.TryGetValue(file, out var list)) { list.Add(done); return; }
                GifWait[file] = new() { done };
                if (_gifWorker == null)
                {
                    _gifWorker = new System.Threading.Thread(() =>
                    {
                        foreach (var f in GifQueue.GetConsumingEnumerable())
                        {
                            (List<BitmapSource> frames, List<TimeSpan> delays, TimeSpan total)? res = null;
                            try { res = Gif(f); } catch { }
                            if (res == null) lock (GifCache) GifSingle.Add(f);
                            List<Action<(List<BitmapSource> frames, List<TimeSpan> delays, TimeSpan total)>> cbs;
                            lock (GifWait) { GifWait.Remove(f, out cbs); }
                            if (res != null && cbs != null) foreach (var cb in cbs) try { cb(res.Value); } catch { }
                        }
                    }) { IsBackground = true, Priority = System.Threading.ThreadPriority.BelowNormal };
                    _gifWorker.SetApartmentState(System.Threading.ApartmentState.STA);
                    _gifWorker.Start();
                }
            }
            GifQueue.Add(file);
        }

        static readonly Dictionary<string, (DateTime at, BitmapSource img)> ImgCache = new(StringComparer.OrdinalIgnoreCase);
        static readonly List<WeakReference<FrameworkElement>> Animated = new();
        static readonly Dictionary<string, (List<BitmapSource> frames, List<TimeSpan> delays, TimeSpan total)> GifCache = new();

        /// 이 창 안의 움직이는 이미지를 멈추거나 다시 움직임
        public static void SetAnimating(Window w, bool on)
        {
            lock (Animated)
            {
                Animated.RemoveAll(r => !r.TryGetTarget(out _));
                foreach (var r in Animated)
                    if (r.TryGetTarget(out var img) && img.Tag is AnimationClock c && Window.GetWindow(img) == w)
                    {
                        if (on) c.Controller?.Resume(); else c.Controller?.Pause();
                    }
            }
        }

        /// GIF 프레임을 전체 크기로 합침 (프레임마다 위치·지우기 방식 반영). 한 장이면 null
        static (List<BitmapSource> frames, List<TimeSpan> delays, TimeSpan total)? Gif(string file)
        {
            lock (GifCache) if (GifCache.TryGetValue(file, out var cached)) return cached;
            var dec = new GifBitmapDecoder(new Uri(file), BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
            if (dec.Frames.Count < 2) return null;
            var (frames, delays) = Compose(dec, 256, 300);
            var total = TimeSpan.FromTicks(delays.Sum(d => d.Ticks));
            var res = (frames, delays, total);
            lock (GifCache) { if (GifCache.Count > 40) GifCache.Clear(); GifCache[file] = res; }
            return res;
        }

        /// 큰 GIF를 움직임 그대로 긴 변 512px로 줄여 다시 만듦. 이미 작거나 줄일 수 없으면 null
        static byte[] ShrinkGif(byte[] bytes)
        {
            byte[] result = null;
            // WPF 그리기는 STA 스레드에서만 돼서 (서버 요청은 다른 스레드) 따로 STA 스레드에서 처리
            var th = new System.Threading.Thread(() =>
            {
                try
                {
                    var dec = new GifBitmapDecoder(new MemoryStream(bytes), BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
                    if (dec.Frames.Count < 2) return;
                    int W = dec.Metadata?.GetQuery("/logscrdesc/Width") is ushort lw ? lw : dec.Frames[0].PixelWidth;
                    int H = dec.Metadata?.GetQuery("/logscrdesc/Height") is ushort lh ? lh : dec.Frames[0].PixelHeight;
                    if (Math.Max(W, H) <= MaxGifSide && bytes.Length <= 3 * 1024 * 1024) return;   // 이미 충분히 작음
                    var (frames, delays) = Compose(dec, MaxGifSide, 600);
                    var outBytes = WriteGif(frames, delays);
                    if (outBytes.Length < bytes.Length || Math.Max(W, H) > MaxGifSide) result = outBytes;
                }
                catch { }
            });
            th.SetApartmentState(System.Threading.ApartmentState.STA);
            th.IsBackground = true;
            th.Start();
            th.Join(TimeSpan.FromSeconds(60));
            return result;
        }

        /// 합친 장면들로 움직이는 GIF 만들기 (무한 반복, 장면마다 시간·투명 유지)
        static byte[] WriteGif(List<BitmapSource> frames, List<TimeSpan> delays)
        {
            using var o = new MemoryStream();
            int w = frames[0].PixelWidth, h = frames[0].PixelHeight;
            o.Write(System.Text.Encoding.ASCII.GetBytes("GIF89a"));
            o.WriteByte((byte)(w & 255)); o.WriteByte((byte)(w >> 8)); o.WriteByte((byte)(h & 255)); o.WriteByte((byte)(h >> 8));
            o.WriteByte(0x70); o.WriteByte(0); o.WriteByte(0);   // 전체 색표 없음 (장면마다 따로)
            o.Write(new byte[] { 0x21, 0xFF, 0x0B }); o.Write(System.Text.Encoding.ASCII.GetBytes("NETSCAPE2.0")); o.Write(new byte[] { 3, 1, 0, 0, 0 });
            for (int i = 0; i < frames.Count; i++)
            {
                var src = new FormatConvertedBitmap(frames[i], PixelFormats.Bgra32, null, 0);
                // 투명한 곳이 있으면 색표 맨 앞에 '투명'을 넣어 둠 (안 그러면 투명한 곳이 검게 나옴)
                var px = new byte[src.PixelWidth * src.PixelHeight * 4];
                src.CopyPixels(px, src.PixelWidth * 4, 0);
                bool hasAlpha = false;
                for (int q = 3; q < px.Length; q += 4) if (px[q] < 128) { hasAlpha = true; break; }
                BitmapPalette pal;
                BitmapSource idx;
                if (hasAlpha)
                {
                    // 색표 0번 = 투명, 나머지 255색은 그림에서 뽑음. 투명한 점은 직접 0번으로
                    var opaque = new BitmapPalette(src, 255);
                    var conv = new FormatConvertedBitmap(src, PixelFormats.Indexed8, opaque, 0);
                    int w2 = src.PixelWidth, h2 = src.PixelHeight;
                    var ind = new byte[w2 * h2];
                    conv.CopyPixels(ind, w2, 0);
                    for (int q = 0; q < ind.Length; q++) ind[q] = px[q * 4 + 3] < 128 ? (byte)0 : (byte)Math.Min(255, ind[q] + 1);
                    var cols = new List<Color> { Colors.Transparent };
                    cols.AddRange(opaque.Colors.Take(255));
                    pal = new BitmapPalette(cols);
                    idx = BitmapSource.Create(w2, h2, 96, 96, PixelFormats.Indexed8, pal, ind, w2);
                }
                else
                {
                    pal = new BitmapPalette(src, 256);
                    idx = new FormatConvertedBitmap(src, PixelFormats.Indexed8, pal, 0);
                }
                var enc = new GifBitmapEncoder();
                enc.Frames.Add(BitmapFrame.Create(idx));
                using var one = new MemoryStream();
                enc.Save(one);
                var b = one.ToArray();
                // 한 장짜리 GIF에서 색표와 그림 데이터만 떼어 옴
                int packed = b[10], p = 13;
                byte[] table = null;
                if ((packed & 0x80) != 0) { int n = 3 * (1 << ((packed & 7) + 1)); table = b[p..(p + n)]; p += n; }
                int tableBits = packed & 7;
                byte[] desc = null, data = null;
                while (p < b.Length && b[p] != 0x3B)
                {
                    if (b[p] == 0x21) { p += 2; while (b[p] != 0) p += b[p] + 1; p++; continue; }
                    if (b[p] != 0x2C) break;
                    desc = b[p..(p + 10)]; int ip = b[p + 9]; p += 10;
                    if ((ip & 0x80) != 0) { int n = 3 * (1 << ((ip & 7) + 1)); table = b[p..(p + n)]; tableBits = ip & 7; p += n; }
                    int st = p; p++;
                    while (b[p] != 0) p += b[p] + 1;
                    p++;
                    data = b[st..p];
                    break;
                }
                if (desc == null || data == null || table == null) throw new Exception("gif");
                int trans = -1;
                for (int c = 0; c < pal.Colors.Count; c++) if (pal.Colors[c].A < 128) { trans = c; break; }
                int cs = (int)Math.Max(2, Math.Round(delays[i].TotalMilliseconds / 10));
                // 장면 정보: 다음 장면 전에 이 자리를 비움(투명한 곳에 이전 장면이 남지 않게), 시간, 투명 색
                o.Write(new byte[] { 0x21, 0xF9, 4, (byte)((2 << 2) | (trans >= 0 ? 1 : 0)), (byte)(cs & 255), (byte)(cs >> 8), (byte)(trans >= 0 ? trans : 0), 0 });
                o.WriteByte(0x2C); o.Write(new byte[] { 0, 0, 0, 0 }); o.Write(desc, 5, 4);
                o.WriteByte((byte)(0x80 | ((desc[9] & 0x40)) | tableBits));
                o.Write(table);
                o.Write(data);
            }
            o.WriteByte(0x3B);
            return o.ToArray();
        }

        /// GIF 장면을 하나씩 합쳐서(위치·지우기 방식 반영) 긴 변 maxSide로 줄인 그림 목록으로
        static (List<BitmapSource> frames, List<TimeSpan> delays) Compose(GifBitmapDecoder dec, int maxSide, int maxFrames)
        {
            int W = dec.Metadata?.GetQuery("/logscrdesc/Width") is ushort lw ? lw : dec.Frames[0].PixelWidth;
            int H = dec.Metadata?.GetQuery("/logscrdesc/Height") is ushort lh ? lh : dec.Frames[0].PixelHeight;
            double scale = Math.Min(1, (double)maxSide / Math.Max(W, H));
            int ow = Math.Max(1, (int)Math.Round(W * scale)), oh = Math.Max(1, (int)Math.Round(H * scale));
            var frames = new List<BitmapSource>(); var delays = new List<TimeSpan>();
            BitmapSource canvas = null;   // 다음 프레임을 그릴 바탕 (원래 크기)

            static RenderTargetBitmap Draw(int w, int h, Action<DrawingContext> f)
            {
                var dv = new DrawingVisual();
                using (var dc = dv.RenderOpen()) f(dc);
                var r = new RenderTargetBitmap(w, h, 96, 96, PixelFormats.Pbgra32);
                r.Render(dv); r.Freeze();
                return r;
            }

            foreach (var fr in dec.Frames.Take(maxFrames))
            {
                var md = fr.Metadata as BitmapMetadata;
                int x = md?.GetQuery("/imgdesc/Left") is ushort l ? l : 0, y = md?.GetQuery("/imgdesc/Top") is ushort tp ? tp : 0;
                int disposal = md?.GetQuery("/grctlext/Disposal") is byte dsp ? dsp : 0;
                int delay = md?.GetQuery("/grctlext/Delay") is ushort dl ? dl : 10;
                var rect = new Rect(x, y, fr.PixelWidth, fr.PixelHeight);
                var full = new Rect(0, 0, W, H);
                var bgNow = canvas;
                var composed = Draw(W, H, dc => { if (bgNow != null) dc.DrawImage(bgNow, full); dc.DrawImage(fr, rect); });
                frames.Add(Draw(ow, oh, dc => dc.DrawImage(composed, new Rect(0, 0, ow, oh))));
                delays.Add(TimeSpan.FromMilliseconds(Math.Max(20, (delay < 2 ? 10 : delay) * 10)));
                // 다음 프레임의 바탕: 2(이 프레임 자리를 비움) / 3(그리기 전으로 되돌림) / 그 외(그대로 남김)
                if (disposal == 2)
                    canvas = Draw(W, H, dc =>
                    {
                        dc.PushClip(new CombinedGeometry(GeometryCombineMode.Exclude, new RectangleGeometry(full), new RectangleGeometry(rect)));
                        dc.DrawImage(composed, full);
                    });
                else if (disposal != 3) canvas = composed;
            }
            return (frames, delays);
        }
    }
}
