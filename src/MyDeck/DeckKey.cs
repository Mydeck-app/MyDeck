using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Text.Json.Nodes;
using System.Windows.Threading;
using Vortice.Direct2D1;
using Vortice.DirectWrite;
using Vortice.Mathematics;
using WM = System.Windows.Media;
using WMI = System.Windows.Media.Imaging;

namespace MyDeck
{
    /// 버튼판의 칸 하나 (키 또는 빈 칸)
    abstract class Slot : IDisposable
    {
        public int Index;            // 칸 번호 (왼쪽 위부터)
        public abstract int Pos { get; }
        public double Size;
        public int Z;
        public readonly AnimVal Scale = new(1), Tx = new(0), Ty = new(0);
        public float Opacity = 1;
        public abstract void Draw(DeckForm w, ID2D1DeviceContext ctx, Vector2 p, DeckForm.BgRef bg, double now, float extraOpacity = 1);
        public virtual void Dispose() { }

        /// 크기·이동을 반영한 변환 (칸 왼쪽 위 p 기준, 가운데를 중심으로 확대)
        protected Matrix3x2 Xf(Vector2 p, double now)
        {
            float s = (float)Size, sc = (float)Scale.Get(now);
            var c = new Vector2(s / 2, s / 2);
            return Matrix3x2.CreateTranslation(-c) * Matrix3x2.CreateScale(sc) * Matrix3x2.CreateTranslation(c + p + new Vector2((float)Tx.Get(now), (float)Ty.Get(now)));
        }
    }

    sealed class EmptySlot : Slot
    {
        readonly int _pos;
        public readonly bool Hidden;
        public EmptySlot(int pos, bool hidden) { _pos = pos; Hidden = hidden; }
        public override int Pos => _pos;
        public override void Draw(DeckForm w, ID2D1DeviceContext ctx, Vector2 p, DeckForm.BgRef bg, double now, float extraOpacity = 1)
        {
            if (Hidden) return;
            float s = (float)Size, r = (float)Math.Clamp(Size * 0.1, 4, 12);
            ctx.Transform = Xf(p, now) * w.Base;
            var b = w.Solid(Gpu.C("#1b1b1b")); b.Opacity = Opacity * extraOpacity;
            ctx.FillRoundedRectangle(new RoundedRectangle(new RectF(0, 0, s, s), r, r), b);
            ctx.Transform = w.Base;
        }
    }

    /// 넘기는 동안 옆에 보이는 장
    sealed class PageView
    {
        public List<Slot> Slots;
        public WMI.BitmapSource Bg;
        public float Dx;
        public string Key;   // 모아 둘 때 이름
    }

    /// 키 하나: 모양(꾸미기·그림·아이콘·글자)과 누르기
    sealed partial class KeyItem : Slot
    {
        public JsonObject Data;
        readonly DeckForm _w;
        readonly int _pos;
        public override int Pos => _pos;
        public bool Preview;   // 넘길 때 옆 장 (누를 수 없음)

        public KeyItem(DeckForm w, JsonObject data, int pos)
        {
            _w = w; Data = data; _pos = pos;
            InitInput();
        }

        // ---------- 상태에 따른 모양 ----------
        JsonNode A => Data["action"];
        bool IsSlider => A.Str("type") == "slider";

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
            if (IsSlider && (A.Str("target") == "brightness" || A.Str("target") == "contrast") && A.Str("monitor", "all") is "all" or "" && label != "" && !label.StartsWith("전체")) label = "전체 " + label;
            return (on, off, icon, image, color, label);
        }

        static string MonitorName(JsonNode a)
        {
            if (a.Str("type") != "slider" || (a.Str("target") != "brightness" && a.Str("target") != "contrast")) return "";
            var mon = a.Str("monitor", "all");
            if (mon == "all" || mon == "") return "";
            return State.Current["monNames"]?[mon]?.GetValue<string>() ?? "";
        }

        string StateSig()
        {
            var r = Resolve();
            return $"{r.on}|{r.off}|{r.icon}|{r.image}|{r.color}|{r.label}|{State.Current["run"]?[Data.Str("id")] != null}|{(IsSlider ? CurVol : -1)}|{MonitorName(A)}|{Labels.Meter(Data)}";
        }
        string _stSig;
        double _builtSize = -1;

        /// 상태가 바뀌었을 때: 모양에 영향이 있을 때만 다시 만듦. 바뀌었으면 true
        public bool RefreshState()
        {
            if (StateSig() == _stSig) return false;
            _builtSize = -1;
            return true;
        }
        public void Refresh() { _builtSize = -1; _w.Invalidate2(); }

        static bool Light(WM.Color c) => (0.299 * c.R + 0.587 * c.G + 0.114 * c.B) / 255 > 0.62;

        // ---------- 만들어 둔 모양 ----------
        bool _off, _transparent, _cover, _liquid, _neon, _frost, _runDot;
        public bool Shine;
        double _rad = 8, _blur, _ko, _bgA, _blurOp;
        Color4 _bgCol, _fillCol;
        double _fillH;
        Box _fxLayer, _fxTop, _inner, _edge;
        (Color4 color, double depth, double sigma)? _shadowSpec;
        ID2D1Bitmap1 _shadowBmp; float _shadowPad; string _shadowSig;
        ID2D1Geometry _clip;
        readonly List<Content> _content = new();
        readonly List<IDisposable> _res = new();

        /// 꾸미기 층 하나: 바탕 붓, 테두리 붓·두께
        sealed class Box
        {
            public ID2D1Brush Bg;
            public ID2D1Brush Line;
            public float L, T, R, B;
            public ID2D1Geometry LineGeo;   // 두께가 고르지 않은 테두리
            public bool Sweep;              // 빛줄기 (shine)
        }

        abstract class Content { public float Opacity = 1; }
        sealed class ImgC : Content
        {
            public WMI.BitmapSource Still;
            public (List<WMI.BitmapSource> frames, List<TimeSpan> delays, TimeSpan total)? Anim;
            public RectF Dest; public RectF? SrcRel; public Matrix3x2 Xf = Matrix3x2.Identity;
        }
        sealed class IconC : Content { public ID2D1Geometry Geo; public Color4 Color; public float Size; public Matrix3x2 Xf; }
        sealed class TextC : Content { public IDWriteTextLayout Layout; public Vector2 At; public Color4 Color; public Matrix3x2 Xf = Matrix3x2.Identity; }

        public override void Dispose()
        {
            foreach (var r in _res) r?.Dispose();
            _res.Clear();
            foreach (var c in _content) if (c is TextC t) t.Layout?.Dispose();
            _content.Clear();
            _shadowBmp?.Dispose(); _shadowBmp = null; _shadowSig = null;
            _lgBmp?.Dispose(); _lgBmp = null;
            _fxBorder?.Dispose(); _fxAff?.Dispose(); _fxDisp?.Dispose(); _fxBorder = null; _fxAff = null; _fxDisp = null;
            StopTimers();
        }

        T Keep<T>(T r) where T : IDisposable { _res.Add(r); return r; }

        ID2D1GradientStopCollection Stops(ID2D1DeviceContext ctx, params (Color4 c, float at)[] s) =>
            Keep(ctx.CreateGradientStopCollection(s.Select(x => new GradientStop(x.at, x.c)).ToArray()));

        ID2D1Brush Lin(ID2D1DeviceContext ctx, float s, Vector2 a, Vector2 b, double op, params (Color4 c, float at)[] stops)
        {
            var br = Keep(ctx.CreateLinearGradientBrush(new LinearGradientBrushProperties(a * s, b * s), Stops(ctx, stops)));
            br.Opacity = (float)op;
            return br;
        }
        ID2D1Brush Rad(ID2D1DeviceContext ctx, float s, Vector2 origin, Vector2 center, float rx, float ry, double op, params (Color4 c, float at)[] stops)
        {
            var br = Keep(ctx.CreateRadialGradientBrush(new RadialGradientBrushProperties(center * s, (origin - center) * s, rx * s, ry * s), Stops(ctx, stops)));
            br.Opacity = (float)op;
            return br;
        }
        ID2D1Brush Sol(ID2D1DeviceContext ctx, Color4 c, double op)
        {
            var br = Keep(ctx.CreateSolidColorBrush(c));
            br.Opacity = (float)op;
            return br;
        }
        static Color4 WithA(Color4 c, double a) => new(c.R, c.G, c.B, (float)a);

        /// 모양을 지금 크기로 다시 만듦 (예전 Refresh + ApplyDecor)
        void Build(ID2D1DeviceContext ctx)
        {
            foreach (var r in _res) r?.Dispose();
            _res.Clear();
            foreach (var c in _content) if (c is TextC t) t.Layout?.Dispose();
            _content.Clear();
            _builtSize = Size;
            _stSig = StateSig();
            float s = (float)Size;
            var b = Data;
            var (on, off, icon, image, color, label) = Resolve();
            _off = off;
            _transparent = string.IsNullOrEmpty(color);
            var bg = ((WM.SolidColorBrush)DeckWindow.Hex(_transparent ? Defaults.KeyColor : color)).Color;
            _bgA = Math.Clamp(b.Int("bgOpacity", 100), 0, 100) / 100.0;
            _runDot = State.Current["run"]?[b.Str("id")] != null;

            // ---- 꾸미기 ----
            string fx = b.Str("fx");
            _liquid = fx == "liquid"; _neon = fx == "neon"; _frost = fx == "frost"; Shine = fx == "shine";
            int sh = Math.Clamp(b.Int("shadow", 0), 0, 100), bw = Math.Clamp(b.Int("border", 0), 0, 8);
            _blur = Math.Clamp(b.Int("blur", 0), 0, 40);
            var rv = b["radius"];
            _rad = rv != null && rv.ToString() != "" ? s * Math.Clamp(b.Int("radius", 9), 0, 50) / 100.0 : Math.Clamp(s * 0.1, 4, 12);
            float rad = (float)_rad;
            _clip = Keep(Gpu.D2F.CreateRoundedRectangleGeometry(new RoundedRectangle(new RectF(0, 0, s, s), rad, rad)));
            _bgCol = Gpu.C(bg, _bgA);
            double ko = _ko = _w.Op("key");
            _blurOp = ko * _w.Op("bg");
            Vector2 top = new(0.5f, 0), bottom = new(0.5f, 1), tl = new(0, 0), br = new(1, 1);
            _fxLayer = new Box(); _fxTop = new Box(); _inner = new Box(); _edge = new Box();
            var W = (Func<double, Color4>)Gpu.W; var K = (Func<double, Color4>)Gpu.K;
            if (fx == "glass")
            {
                _fxLayer.Bg = Rad(ctx, s, new(0.15f, 0), new(0.15f, 0), 1.3f, 0.9f, ko, (W(.30), 0), (W(.06), .45f), (W(0), .6f));
                _fxTop.Bg = Lin(ctx, s, top, bottom, ko, (W(0), .55f), (K(.14), 1));
                SetLine(ctx, _fxTop, 1, 1, 1, 1, Lin(ctx, s, top, bottom, ko, (W(.55), 0), (W(.14), .12f), (W(.12), 1)));
                _inner.Bg = Lin(ctx, s, top, bottom, ko, (K(0), .72f), (K(.22), 1));
            }
            else if (fx == "liquid")
            {
                _fxLayer.Bg = Rad(ctx, s, new(0.3f, -0.08f), new(0.3f, -0.08f), 1.2f, 0.75f, ko, (W(.26), 0), (W(.05), .5f), (W(0), .62f));
                _fxTop.Bg = Lin(ctx, s, top, bottom, ko, (K(0), .6f), (K(.12), 1));
                SetLine(ctx, _fxTop, 1.5f, 1.5f, 1.5f, 1.5f, Lin(ctx, s, tl, br, ko, (W(.8), 0), (W(.2), .28f), (W(.06), .6f), (W(.42), 1)));
                _inner.Bg = Rad(ctx, s, new(.5f, .5f), new(.5f, .5f), .72f, .72f, ko, (W(0), .62f), (W(.14), 1));
            }
            else if (fx == "frost")
            {
                _fxTop.Bg = Lin(ctx, s, top, bottom, ko, (W(.08), 0), (W(0), .6f));
                SetLine(ctx, _fxTop, 1, 1, 1, 1, Lin(ctx, s, top, bottom, ko, (W(.22), 0), (W(.07), .12f), (W(.07), 1)));
            }
            else if (fx == "bevel")
            {
                _fxLayer.Bg = Lin(ctx, s, top, bottom, ko, (W(.22), 0), (W(.05), .4f), (K(.06), .7f), (K(.24), 1));
                SetLine(ctx, _fxTop, 1, 1, 1, 3, Lin(ctx, s, top, bottom, ko, (W(.38), 0), (K(.18), .5f), (K(.28), 1)));
            }
            else if (fx == "soft")
            {
                _fxLayer.Bg = Lin(ctx, s, tl, br, ko, (W(.16), 0), (W(0), .45f), (K(0), .55f), (K(.22), 1));
                SetLine(ctx, _fxTop, 2, 2, 0, 0, Sol(ctx, W(.12), ko));
                SetLine(ctx, _inner, 0, 0, 3, 3, Sol(ctx, K(.18), ko));
            }
            else if (fx == "metal")
            {
                _fxLayer.Bg = Lin(ctx, s, top, bottom, ko, (W(.42), 0), (W(.08), .3f), (K(.12), .48f), (W(.14), .68f), (K(.24), 1));
                SetLine(ctx, _fxTop, 1, 1, 1, 1, Lin(ctx, s, top, bottom, ko, (W(.7), 0), (K(.35), .06f), (K(.35), .94f), (K(.45), 1)));
            }
            else if (fx == "neon")
            {
                _fxLayer.Bg = Sol(ctx, new Color4(8 / 255f, 8 / 255f, 10 / 255f, 184 / 255f), ko);
            }
            else if (fx == "shine")
            {
                _fxLayer.Bg = Lin(ctx, s, top, bottom, ko, (W(.14), 0), (W(0), .5f), (K(.14), 1));
                _fxTop.Bg = Lin(ctx, s, new(0, .3f), new(1, .7f), ko, (W(0), .35f), (W(.28), .48f), (W(.05), .55f), (W(0), .62f));
                _fxTop.Sweep = true;
                SetLine(ctx, _fxTop, 0, 1, 0, 0, Sol(ctx, W(.35), ko));
            }
            var bc = b.Str("borderColor") != "" ? Gpu.C(b.Str("borderColor")) : new Color4(1, 1, 1, 1);
            var gc = b.Str("borderColor") != "" ? bc : _transparent ? new Color4(1, 1, 1, 1) : Gpu.C(bg);
            float et = fx == "neon" ? Math.Max(bw, 2) : bw;
            if (et > 0)
            {
                ID2D1Brush eb = fx == "neon" ? Sol(ctx, gc, ko)
                    : fx is "glass" or "frost" ? Lin(ctx, s, new(0.3f, 0), new(0.7f, 1), ko, (WithA(bc, .65), 0), (WithA(bc, .14), .42f), (WithA(bc, .05), .62f), (WithA(bc, .32), 1))
                    : Sol(ctx, bc, ko);
                SetLine(ctx, _edge, et, et, et, et, eb);
            }
            // 그림자 / 빛남
            _shadowSpec = null;
            if (fx is "glow" or "neon")
            {
                bool neon = fx == "neon";
                _shadowSpec = (WithA(gc, (neon ? 0.9 : 0.8) * ko), 0, ((neon ? 10 : 8) + sh * 0.3) / 3);
                _inner.Bg = Rad(ctx, s, new(.5f, .5f), new(.5f, .5f), .62f, .62f, 1, (WithA(gc, 0), neon ? 0.45f : 0.55f), (WithA(gc, neon ? .55 : .3), 1));
                ((ID2D1Brush)_inner.Bg).Opacity = (float)ko;
                if (!neon) SetLine(ctx, _fxTop, 0, 1, 0, 0, Sol(ctx, W(.25), ko));
            }
            else if (sh > 0) _shadowSpec = (K(sh / 100.0 * 0.7 * ko), sh * 0.08, sh * 0.3 / 3);

            // ---- 내용 ----
            var auto = Light(bg) && !_transparent ? Gpu.C("#151515") : Gpu.C("#f0f0f0");
            var iconCol = b.Str("iconColor") != "" ? Gpu.C(b.Str("iconColor")) : auto;
            var g = _w.Cfg["settings"] as JsonObject ?? new JsonObject();
            var textCol = b.Str("labelColor") != "" ? Gpu.C(b.Str("labelColor")) : g.Str("fontColor") != "" ? Gpu.C(g.Str("fontColor")) : auto;
            double labelScale = ((b["action"] as JsonObject)?.Str("type") == "pageIndicator" ? Math.Clamp(b.Int("labelSize", 100), 50, 180) / 100.0 : 1)
                * Math.Clamp(g.Int("fontSize", 100), 60, 160) / 100.0;
            float imgOp = (float)_w.Op("image"), textOp = (float)_w.Op("text");
            var labelPos = b.Str("labelPos", "below");
            _cover = b.Str("imageFit") == "cover" && image != "";
            bool showLabel = _w.Cfg["settings"].Bool("showLabels", true) && !b.Bool("hideLabel") && label != "" && s >= 40;
            Opacity = off ? 0.32f : 1;
            if (IsSlider)
            {
                _fillH = Math.Max(0, CurVol) / 100.0 * s;
                _fillCol = Light(bg) ? new Color4(0, 0, 0, 40 / 255f) : new Color4(1, 1, 1, 38 / 255f);
            }
            else
            {
                // 타이머 남은 시간, CPU·GPU·RAM 사용률: 버튼 아래부터 채움
                int meter = Labels.Meter(b);
                _fillH = meter > 0 ? meter / 100.0 * s : 0;
                _fillCol = A.Str("type") == "timer" && Labels.TimerDone(b, out _) ? new Color4(0.96f, 0.45f, 0.13f, 0.75f)
                         : A.Str("type") == "timer" ? (Light(bg) ? new Color4(0, 0, 0, 0.19f) : new Color4(0.23f, 0.51f, 0.96f, 0.35f))
                         : meter >= 90 ? new Color4(0.94f, 0.27f, 0.27f, 0.35f) : Light(bg) ? new Color4(0, 0, 0, 40 / 255f) : new Color4(1, 1, 1, 38 / 255f);
            }
            // PC 상태 '전체': 아이콘 대신 이름·값 줄
            if (Labels.IsStatPanel(A))
            {
                var rows = Labels.StatRows(A.Str("show", "all"));
                var title = s >= 48 ? Labels.StatTitle(A.Str("show", "all")) : "";
                var fam = Gpu.Family(g.Str("font") != "" ? g.Str("font") + ", Segoe UI Variable Text, Segoe UI, Malgun Gothic" : "Segoe UI Variable Text, Segoe UI, Malgun Gothic");
                float fsz = (float)Math.Clamp(s * (rows.Count <= 3 ? (title != "" ? 0.12 : 0.13) : 0.105), 7, 16), pad = (float)Math.Max(4, s * 0.07);
                float rowTop = pad;
                if (title != "")
                {
                    // 제품 이름: 맨 위 작은 흐린 글씨, 길면 … 으로 자름
                    float tsz = (float)Math.Clamp(s * 0.09, 7, 12);
                    var ft = Gpu.Fmt(fam, tsz, 400);
                    var lt = Gpu.DW.CreateTextLayout(title, ft, s - pad * 2, tsz * 2);
                    lt.WordWrapping = WordWrapping.NoWrap;
                    Trim(lt, ft);
                    _content.Add(new TextC { Layout = lt, At = new Vector2(pad, pad * 0.8f), Color = textCol, Opacity = 0.5f * textOp });
                    rowTop = pad * 0.8f + tsz * 1.45f;
                }
                float rh = (float)((s - rowTop - pad) / rows.Count);
                var fn = Gpu.Fmt(fam, fsz, 400); var fv = Gpu.Fmt(fam, fsz, 600);
                float nameW = Math.Min((s - pad * 2) * 0.36f, Gpu.TextWidth("출력", fn) + 4);
                for (int r = 0; r < rows.Count; r++)
                {
                    float y = rowTop + rh * r + (rh - fsz * 1.35f) / 2;
                    var ln = Gpu.DW.CreateTextLayout(rows[r].name, fn, nameW, rh);
                    _content.Add(new TextC { Layout = ln, At = new Vector2(pad, y), Color = textCol, Opacity = 0.55f * textOp });
                    var lv = Gpu.DW.CreateTextLayout(rows[r].value, fv, s - pad * 2 - nameW - 2, rh);
                    lv.TextAlignment = TextAlignment.Trailing; lv.WordWrapping = WordWrapping.NoWrap;
                    Trim(lv, fv);
                    _content.Add(new TextC { Layout = lv, At = new Vector2(pad + nameW + 2, y), Color = textCol, Opacity = textOp });
                }
                return;
            }

            var family = Gpu.Family(g.Str("font") != "" ? g.Str("font") + ", Segoe UI Variable Text, Segoe UI, Malgun Gothic" : "Segoe UI Variable Text, Segoe UI, Malgun Gothic");
            int weight = g.Bool("fontBold") ? 700 : 500;

            var monName = MonitorName(A);
            if (monName != "" && s >= 48)
            {
                var f = Gpu.Fmt(family, (float)Math.Clamp(s * 0.095, 7, 12), 400);
                var l = Gpu.DW.CreateTextLayout(monName, f, s - 8, 100);
                l.TextAlignment = TextAlignment.Center;
                Trim(l, f);
                _content.Add(new TextC { Layout = l, At = new Vector2(4, (float)(s * 0.045)), Color = textCol, Opacity = 0.6f * textOp });
            }

            double iz = Math.Clamp(b.Int("imageZoom", 100), 20, 500) / 100.0;
            double ix = Math.Clamp(b.Num("imageX", 0), -400, 400) / 100.0, iy = Math.Clamp(b.Num("imageY", 0), -400, 400) / 100.0;
            var file = image != "" ? Paths.IconFile(image) : null;
            if (file != null && file.EndsWith(".svg", StringComparison.OrdinalIgnoreCase)) file = null;

            if (_cover && file != null)
            {
                var c = Img(file);
                if (c != null)
                {
                    c.Opacity = imgOp; c.Dest = new RectF(0, 0, s, s);
                    var src = c.Anim?.frames[0] ?? c.Still;
                    if (src != null && src.PixelWidth > 0 && src.PixelHeight > 0)
                    {
                        double z = Math.Max(1, iz), rw = Math.Max(1, (double)src.PixelWidth / src.PixelHeight), rh = Math.Max(1, (double)src.PixelHeight / src.PixelWidth);
                        double wf = 1 / (rw * z), hf = 1 / (rh * z);
                        double cx = Math.Clamp(0.5 - ix / (rw * z), wf / 2, 1 - wf / 2), cy = Math.Clamp(0.5 - iy / (rh * z), hf / 2, 1 - hf / 2);
                        c.SrcRel = new RectF((float)(cx - wf / 2), (float)(cy - hf / 2), (float)wf, (float)hf);
                    }
                    _content.Add(c);
                }
            }

            bool stacked = showLabel && labelPos == "below" && !_cover;
            double isz = stacked ? s * 0.38 : s * 0.5;
            Content ic = null; double icH = 0;
            if (!_cover)
            {
                if (file != null)
                {
                    var c = Img(file);
                    if (c != null)
                    {
                        double box = stacked ? s * 0.46 : s * 0.66;
                        var src = c.Anim?.frames[0] ?? c.Still;
                        double sw = src?.PixelWidth ?? 1, shh = src?.PixelHeight ?? 1, k = Math.Min(box / sw, box / shh);
                        double dw = sw * k, dh = shh * k;
                        c.Dest = new RectF((float)((box - dw) / 2), (float)((box - dh) / 2), (float)dw, (float)dh);
                        c.Opacity = imgOp;
                        c.Xf = Place(box, iz, ix, iy);
                        ic = c; icH = box;
                    }
                }
                if (ic == null)
                {
                    var geo = Gpu.Icon(icon);
                    if (geo != null) { ic = new IconC { Geo = geo, Color = iconCol, Size = (float)isz, Opacity = (float)_w.Op("icon"), Xf = Place(isz, iz, ix, iy) }; icH = isz; }
                }
            }

            TextC MakeLabel(double maxW)
            {
                float fs = (float)Math.Clamp(s * 0.14 * labelScale, 8, 30);
                var (text, size) = FitLabel(label, family, weight, fs, (float)maxW);
                var f = Gpu.Fmt(family, size, weight);
                var l = Gpu.DW.CreateTextLayout(text, f, (float)maxW, (float)(s * 0.5 + size * 2));
                l.TextAlignment = TextAlignment.Center;
                if (size <= 8) { l.WordWrapping = WordWrapping.Character; l.MaxHeight = (float)(s * 0.5); }
                return new TextC { Layout = l, Color = textCol, Opacity = textOp };
            }

            float ox = 0;
            if (stacked)
            {
                var t = MakeLabel(s - 8);
                var m = t.Layout.Metrics;
                double gapY = ic != null ? s * 0.06 : 0;
                double total = icH + gapY + m.Height;
                double y0 = (s - total) / 2;
                if (ic != null) Put(ic, (s - icH) / 2, y0);
                t.At = new Vector2(4, (float)(y0 + icH + gapY));
                _content.Add(t);
                return;
            }
            if (ic != null) Put(ic, (s - icH) / 2, (s - icH) / 2);
            if (showLabel)
            {
                if (labelPos == "free")
                {
                    double lx = (b["labelX"]?.GetValue<double>() ?? 50) / 100.0, ly = (b["labelY"]?.GetValue<double>() ?? 50) / 100.0;
                    var t = MakeLabel(s * 0.88);
                    var m = t.Layout.Metrics;
                    t.At = new Vector2((float)(lx * s - s * 0.44), (float)(ly * s - m.Height / 2));
                    _content.Add(t);
                }
                else
                {
                    var t = MakeLabel(s - 8);
                    var m = t.Layout.Metrics;
                    double y = labelPos == "top" ? s * 0.07 : labelPos == "middle" ? (s - m.Height) / 2 : s - s * 0.07 - m.Height;
                    t.At = new Vector2(4, (float)y);
                    _content.Add(t);
                }
            }
            _ = ox;
        }

        void Put(Content c, double x, double y)
        {
            var t = Matrix3x2.CreateTranslation((float)x, (float)y);
            if (c is ImgC i) i.Xf = i.Xf * t;
            if (c is IconC ic) ic.Xf = ic.Xf * t;
            _content.Add(c);
        }

        /// 그림 크기·위치 (확대 iz, 옮기기 ix·iy): 상자(box) 가운데를 중심으로
        static Matrix3x2 Place(double box, double iz, double ix, double iy)
        {
            if (iz == 1 && ix == 0 && iy == 0) return Matrix3x2.Identity;
            var c = new Vector2((float)box / 2, (float)box / 2);
            return Matrix3x2.CreateTranslation(-c) * Matrix3x2.CreateScale((float)iz) * Matrix3x2.CreateTranslation(c + new Vector2((float)(ix * box), (float)(iy * box)));
        }

        ImgC Img(string file)
        {
            var c = new ImgC();
            var anim = Icons.GifOf(file, () => _w.BeginInvokeUI(Refresh));
            if (anim != null) c.Anim = anim;
            else c.Still = Icons.StillOf(file);
            return c.Anim != null || c.Still != null ? c : null;
        }

        void SetLine(ID2D1DeviceContext ctx, Box box, float l, float t, float r, float b, ID2D1Brush brush)
        {
            box.Line = brush; box.L = l; box.T = t; box.R = r; box.B = b;
            if (l == t && t == r && r == b) { box.LineGeo = null; return; }
            float s = (float)Size, rad = (float)_rad;
            var outer = Keep(Gpu.D2F.CreateRoundedRectangleGeometry(new RoundedRectangle(new RectF(0, 0, s, s), rad, rad)));
            float ir = Math.Max(0, rad - Math.Max(Math.Max(l, t), Math.Max(r, b)) / 2);
            var inner = Keep(Gpu.D2F.CreateRoundedRectangleGeometry(new RoundedRectangle(new RectF(l, t, Math.Max(0, s - l - r), Math.Max(0, s - t - b)), ir, ir)));
            var path = Keep(Gpu.D2F.CreatePathGeometry());
            using (var sink = path.Open()) { outer.CombineWithGeometry(inner, CombineMode.Exclude, sink); sink.Close(); }
            box.LineGeo = path;
        }

        /// 글자가 넘치면 … 으로
        static void Trim(IDWriteTextLayout l, IDWriteTextFormat f)
        {
            try
            {
                // 글자판이 자기 몫을 따로 잡아 두므로 우리 몫은 바로 놓음 (안 놓으면 다시 그릴 때마다 쌓임 = 메모리 누수)
                using var sign = Gpu.DW.CreateEllipsisTrimmingSign(f);
                l.SetTrimming(new Trimming { Granularity = TrimmingGranularity.Character }, sign);
            }
            catch { }
        }

        /// 한글은 띄어쓰기에서만 줄을 바꾸고, 한 단어가 칸보다 길면 글자를 조금 줄임 (최대 2줄)
        static (string text, float size) FitLabel(string text, string family, int weight, float fs, float maxW)
        {
            if (string.IsNullOrEmpty(text)) return ("", fs);
            for (float size = fs; size >= 8; size -= 0.5f)
            {
                var f = Gpu.Fmt(family, size, weight);
                float Wd(string x) => Gpu.TextWidth(x, f);
                var lines = new List<string>();
                foreach (var para in text.Replace("\r", "").Split('\n'))
                {
                    var cur = "";
                    foreach (var word in para.Split(' ', StringSplitOptions.RemoveEmptyEntries))
                    {
                        var tryLine = cur == "" ? word : cur + " " + word;
                        if (cur != "" && Wd(tryLine) > maxW) { lines.Add(cur); cur = word; }
                        else cur = tryLine;
                    }
                    lines.Add(cur);
                }
                if (lines.Count <= 2 && lines.All(l => Wd(l) <= maxW)) return (string.Join("\n", lines), size);
            }
            return (text, 8);
        }

        // ---------- 그리기 준비 (그리기 시작 전에: 그림자·굴절 그림) ----------
        ID2D1Bitmap1 _lgBmp; RectF _lgAt = RectF.Empty; WMI.BitmapSource _lgSrc; int _lgRp = -1; bool _lgReady;
        Vortice.Direct2D1.Effects.Border _fxBorder; Vortice.Direct2D1.Effects.AffineTransform2D _fxAff; Vortice.Direct2D1.Effects.DisplacementMap _fxDisp;
        const int LgN = 512;
        /// 이 버튼이 쓰는 흐림 정도 (없으면 0) — 옆 장 배경을 미리 흐려 둘 때
        public int BlurNeed => _liquid ? Math.Max(1, (int)_blur) : _blur > 0 ? (int)_blur : 0;

        /// 굴절 모양(버튼 안 픽셀마다 '어디를 보여 줄지')을 그림으로: 빨강=가로, 초록=세로. 둥글기별로 한 번
        static readonly Dictionary<int, (ID2D1Bitmap1 bmp, float scale, float bias)> _lgMaps = new();
        static (ID2D1Bitmap1 bmp, float scale, float bias) LgMap(ID2D1DeviceContext ctx, int rp)
        {
            if (_lgMaps.TryGetValue(rp, out var hit)) return hit;
            const int n = LgN;
            var d = DeckWindow.LgDisp(n, rp);
            double m = 1e-6;
            foreach (var v in d) m = Math.Max(m, Math.Abs(v * DeckWindow.LgMax));
            var px = new byte[n * n * 4];
            for (int i = 0; i < n * n; i++)
            {
                // 128이 '안 움직임' (0.5는 8비트로 못 나타내서 128/255로 두고 그 차이는 아래 bias로 되돌림)
                px[i * 4 + 2] = (byte)Math.Clamp(Math.Round(128 + d[i * 2] * DeckWindow.LgMax / m * 127), 1, 255);
                px[i * 4 + 1] = (byte)Math.Clamp(Math.Round(128 + d[i * 2 + 1] * DeckWindow.LgMax / m * 127), 1, 255);
                px[i * 4 + 3] = 255;
            }
            // 옮김(출력 픽셀) = scale × (값 − 0.5) → 값 = (128 + 127v)/255 이면 v·m·n 이 되게
            float scale = (float)(m * n * 255 / 127), bias = scale * 0.5f / 255;
            var r = (Gpu.Raw(ctx, n, n, px), scale, bias);
            _lgMaps[rp] = r;
            return r;
        }

        /// 흐린 배경의 이 버튼 자리를 그래픽카드에서 굴절시켜 _lgBmp(512×512)에 그림
        void RenderLiquid(ID2D1DeviceContext ctx, ID2D1Bitmap1 blur, RectF at, int rp)
        {
            const int n = LgN;
            var (map, scale, bias) = LgMap(ctx, rp);
            _lgBmp ??= ctx.CreateBitmap(new Vortice.Mathematics.SizeI(n, n), IntPtr.Zero, 0,
                new BitmapProperties1(new Vortice.DCommon.PixelFormat(Vortice.DXGI.Format.B8G8R8A8_UNorm, Vortice.DCommon.AlphaMode.Premultiplied), 96, 96, BitmapOptions.Target));
            if (_fxDisp == null)
            {
                _fxBorder = new Vortice.Direct2D1.Effects.Border(ctx) { EdgeModeX = BorderEdgeMode.Clamp, EdgeModeY = BorderEdgeMode.Clamp };
                _fxAff = new Vortice.Direct2D1.Effects.AffineTransform2D(ctx) { InterPolationMode = AffineTransform2DInterpolationMode.Linear, BorderMode = BorderMode.Soft };
                _fxDisp = new Vortice.Direct2D1.Effects.DisplacementMap(ctx) { XChannelSelect = ChannelSelector.R, YChannelSelect = ChannelSelector.G };
                _fxAff.SetInput(0, _fxBorder.Output, true);
                _fxDisp.SetInput(0, _fxAff.Output, true);
            }
            _fxBorder.SetInput(0, blur, true);
            // 흐린 그림의 at 자리 → 0..n
            _fxAff.TransformMatrix = Matrix3x2.CreateTranslation(-at.X, -at.Y) * Matrix3x2.CreateScale(n / at.Width, n / at.Height) * Matrix3x2.CreateTranslation(bias, bias);
            _fxDisp.SetInput(1, map, true);
            _fxDisp.Scale = scale;
            var old = ctx.Target;
            var oldDpi = ctx.Dpi;   // 다른 키의 그림자 배율 계산이 틀어지지 않게 되돌려 둠
            ctx.Target = _lgBmp;
            ctx.SetDpi(96, 96);
            ctx.BeginDraw();
            ctx.Transform = Matrix3x2.Identity;
            ctx.Clear(new Color4(0, 0, 0, 0));
            ctx.DrawImage(_fxDisp.Output, Vector2.Zero, new Vortice.RawRectF(0, 0, n, n), Vortice.Direct2D1.InterpolationMode.Linear, CompositeMode.SourceCopy);
            ctx.EndDraw();
            ctx.Target = old;
            old?.Dispose();
            ctx.SetDpi(oldDpi.Width, oldDpi.Height);
        }

        public void Prepare(ID2D1DeviceContext ctx, Vector2 p, DeckForm.BgRef bg, double now)
        {
            if (Size <= 0) return;
            if (Math.Abs(_builtSize - Size) > 0.01) Build(ctx);
            // 그림자: 한 번 그려 둔 그림
            if (_shadowSpec is { } sp)
            {
                float sc = ctx.Dpi.Width / 96f;
                var sig = $"{Size}|{_rad}|{sp.color.R},{sp.color.G},{sp.color.B},{sp.color.A}|{sp.depth}|{sp.sigma}|{sc}";
                if (sig != _shadowSig)
                {
                    _shadowSig = sig;
                    _shadowBmp?.Dispose(); _shadowBmp = null;
                    try { _shadowBmp = MakeShadow(ctx, (float)Size, (float)_rad, sp.color, (float)sp.depth, (float)sp.sigma, sc, out _shadowPad); }
                    catch (Exception e) { Log.Write("그림자 실패: " + e.Message); }
                }
            }
            // 굴절: 흐린 배경의 이 자리를 512로 한 번 그려 두고 늘려 씀
            _lgReady = false;
            if (_liquid && bg.Src != null)
            {
                var bl = _w.BlurOf(bg.Src, Math.Max(1, (int)_blur));
                if (bl == null) return;   // 흐린 배경 준비 중 → 굴절 없이 (예전 장의 그림을 쓰지 않음)
                var src = bl.Value.bs;
                double sx = src.PixelWidth / bg.Rect.Width, sy = src.PixelHeight / bg.Rect.Height;
                var at = new RectF((float)((p.X - bg.Rect.X) * sx), (float)((p.Y - bg.Rect.Y) * sy), (float)(Size * sx), (float)(Size * sy));
                int rp = (int)Math.Round(Math.Clamp(_rad / Size * 100, 0, 50));
                // 자리가 조금이라도 바뀌면 다시 (그래픽카드라 매 장면 해도 가벼움 → 움직여도 배경이 제자리에 맞음)
                if (!(ReferenceEquals(src, _lgSrc) && rp == _lgRp && Near(at, _lgAt, 0.2)))
                {
                    try { RenderLiquid(ctx, bl.Value.bmp, at, rp); _lgAt = at; _lgSrc = src; _lgRp = rp; }
                    catch (Exception e) { Log.Write("굴절 실패: " + e.Message); _lgSrc = null; return; }
                }
                _lgReady = true;
            }
        }
        static bool Near(RectF a, RectF b, double tol) => b.Width > 0 && Math.Abs(a.X - b.X) < tol && Math.Abs(a.Y - b.Y) < tol && Math.Abs(a.Width - b.Width) < tol && Math.Abs(a.Height - b.Height) < tol;

        static ID2D1Bitmap1 MakeShadow(ID2D1DeviceContext ctx, float s, float rad, Color4 color, float depth, float sigma, float sc, out float pad)
        {
            pad = (float)Math.Ceiling(sigma * 3 + depth + 2);
            float full = s + pad * 2;
            var size = new SizeI(Math.Max(1, (int)Math.Ceiling(full * sc)), Math.Max(1, (int)Math.Ceiling(full * sc)));
            var props = new BitmapProperties1(new Vortice.DCommon.PixelFormat(Vortice.DXGI.Format.B8G8R8A8_UNorm, Vortice.DCommon.AlphaMode.Premultiplied), 96 * sc, 96 * sc, BitmapOptions.Target);
            using var mask = ctx.CreateBitmap(size, IntPtr.Zero, 0, props);
            var outBmp = ctx.CreateBitmap(size, IntPtr.Zero, 0, props);
            var old = ctx.Target;
            ctx.Target = mask;
            ctx.SetDpi(96 * sc, 96 * sc);
            ctx.BeginDraw();
            ctx.Transform = Matrix3x2.Identity;
            ctx.Clear(new Color4(0, 0, 0, 0));
            using (var white = ctx.CreateSolidColorBrush(new Color4(1, 1, 1, 1)))
                ctx.FillRoundedRectangle(new RoundedRectangle(new RectF(pad, pad, s, s), rad, rad), white);
            ctx.EndDraw();
            ctx.Target = outBmp;
            ctx.SetDpi(96 * sc, 96 * sc);
            ctx.BeginDraw();
            ctx.Clear(new Color4(0, 0, 0, 0));
            using (var fx = new Vortice.Direct2D1.Effects.Shadow(ctx))
            {
                fx.SetInput(0, mask, true);
                fx.BlurStandardDeviation = Math.Max(0.1f, sigma);
                fx.Color = new Vector4(color.R, color.G, color.B, color.A);
                ctx.DrawImage(fx.Output, new Vector2(0, depth), null, Vortice.Direct2D1.InterpolationMode.Linear, CompositeMode.SourceOver);
            }
            ctx.EndDraw();
            ctx.Target = old;
            old?.Dispose();
            return outBmp;
        }

        // ---------- 그리기 ----------
        public bool Busy;
        public float CarryHide = 1;   // 들고 다니는 동안 원래 자리 숨김
        readonly AnimVal _ring = new(0);
        Color4 _ringCol;
        Color4? _shade;

        const Vortice.Direct2D1.InterpolationMode HQ = Vortice.Direct2D1.InterpolationMode.HighQualityCubic;
        public override void Draw(DeckForm w, ID2D1DeviceContext ctx, Vector2 p, DeckForm.BgRef bg, double now, float extraOpacity = 1)
        {
            if (Size <= 0 || _clip == null) return;
            float s = (float)Size, rad = (float)_rad;
            var xf = Xf(p, now);
            var xb = xf * w.Base;   // 창 좌표 → 출력판 좌표
            float op = (_off ? 0.32f : Busy ? 0.75f : 1) * Opacity * extraOpacity * CarryHide;
            if (op <= 0.001f) return;
            var rect = new RectF(0, 0, s, s);
            var rr = new RoundedRectangle(rect, rad, rad);

            // 그림자 (키 밑)
            if (_shadowBmp != null)
            {
                ctx.Transform = Matrix3x2.CreateTranslation(-_shadowPad, -_shadowPad) * xb;
                ctx.DrawBitmap(_shadowBmp, new RectF(0, 0, s + _shadowPad * 2, s + _shadowPad * 2), op, Vortice.Direct2D1.InterpolationMode.Linear, null, null);
            }
            ctx.Transform = xb;
            ctx.PushLayer(new LayerParameters1
            {
                ContentBounds = new Vortice.RawRectF(-1, -1, s + 1, s + 1), GeometricMask = _clip, MaskAntialiasMode = AntialiasMode.PerPrimitive,
                MaskTransform = Matrix3x2.Identity, Opacity = op, LayerOptions = LayerOptions1.None,
            }, null);

            // 흐린 배경 / 굴절
            if ((_blur > 0 || _liquid) && bg.Src != null)
            {
                if (_liquid && _lgReady && _lgBmp != null)
                    ctx.DrawBitmap(_lgBmp, rect, (float)_blurOp, HQ, null, null);
                else if (!_liquid)
                {
                    var bl = w.BlurOf(bg.Src, (int)_blur);
                    if (bl != null)
                    {
                        var bmp = bl.Value.bmp;
                        var ps = bmp.PixelSize;
                        // 흐린 그림 → 배경 자리 (창 기준) → 이 키 기준
                        Matrix3x2.Invert(xf, out var inv);
                        var map = Matrix3x2.CreateScale(bg.Rect.Width / ps.Width, bg.Rect.Height / ps.Height) * Matrix3x2.CreateTranslation(bg.Rect.X, bg.Rect.Y) * inv;
                        using var brush = ctx.CreateBitmapBrush(bmp, new BitmapBrushProperties1(ExtendMode.Clamp, ExtendMode.Clamp, Vortice.Direct2D1.InterpolationMode.Linear), null);
                        brush.Transform = map;
                        brush.Opacity = (float)_blurOp;
                        ctx.FillRectangle(rect, brush);
                    }
                }
            }
            if (!_transparent) { var b = w.Solid(_bgCol); b.Opacity = (float)_ko; ctx.FillRectangle(rect, b); }
            if (_frost) DrawNoise(w, ctx, s);
            bool up = _cover;
            if (!up || _neon) DrawBox(ctx, _fxLayer, rr, now);
            if (!up) { DrawBox(ctx, _fxTop, rr, now); DrawBox(ctx, _inner, rr, now); }
            if (_fillH > 0) ctx.FillRectangle(new RectF(0, (float)(s - _fillH), s, (float)_fillH), w.Solid(_fillCol));
            foreach (var c in _content) DrawContent(w, ctx, c, xb, now);
            ctx.Transform = xb;
            if (up) { if (!_neon) DrawBox(ctx, _fxLayer, rr, now); DrawBox(ctx, _fxTop, rr, now); DrawBox(ctx, _inner, rr, now); }
            if (_runDot) ctx.FillEllipse(new Ellipse(new Vector2(s - s * 0.08f - 3.5f, s * 0.08f + 3.5f), 3.5f, 3.5f), w.Solid(Gpu.C("#3fbf6a")));
            DrawBox(ctx, _edge, rr, now);
            if (_shade is { } sh) ctx.FillRectangle(rect, w.Solid(sh));
            double ro = _ring.Get(now);
            if (ro > 0.001)
            {
                var rb = w.Solid(_ringCol); rb.Opacity = (float)ro;
                ctx.DrawRoundedRectangle(new RoundedRectangle(new RectF(1, 1, s - 2, s - 2), Math.Max(0, rad - 1), Math.Max(0, rad - 1)), rb, 2);
            }
            ctx.PopLayer();
            ctx.Transform = w.Base;
        }

        void DrawBox(ID2D1DeviceContext ctx, Box b, RoundedRectangle rr, double now)
        {
            if (b == null) return;
            if (b.Bg != null)
            {
                if (b.Sweep && b.Bg is ID2D1LinearGradientBrush lg)
                {
                    float s = (float)Size;
                    double t = now / 1000 % 4.5, x = t < 2.4 ? -1.3 : t < 3.8 ? -1.3 + 2.6 * Ease.SineInOut((t - 2.4) / 1.4) : 1.3;
                    lg.StartPoint = new Vector2((float)(0 + x) * s, .3f * s);
                    lg.EndPoint = new Vector2((float)(1 + x) * s, .7f * s);
                }
                ctx.FillRoundedRectangle(rr, b.Bg);
            }
            if (b.Line != null)
            {
                if (b.LineGeo != null) ctx.FillGeometry(b.LineGeo, b.Line);
                else
                {
                    float t = b.L, s = (float)Size, r = Math.Max(0, (float)_rad - t / 2);
                    ctx.DrawRoundedRectangle(new RoundedRectangle(new RectF(t / 2, t / 2, s - t, s - t), r, r), b.Line, t);
                }
            }
        }

        static ID2D1Bitmap1 _noise;
        void DrawNoise(DeckForm w, ID2D1DeviceContext ctx, float s)
        {
            if (_noise == null)
            {
                const int n = 128;
                var px = new byte[n * n * 4];
                var rnd = new Random(7);
                for (int i = 0; i < px.Length; i += 4) { byte a = (byte)rnd.Next(0, 22); px[i] = px[i + 1] = px[i + 2] = a; px[i + 3] = a; }
                _noise = Gpu.Raw(ctx, n, n, px);
            }
            using var br = ctx.CreateBitmapBrush(_noise, new BitmapBrushProperties1(ExtendMode.Wrap, ExtendMode.Wrap, Vortice.Direct2D1.InterpolationMode.NearestNeighbor), null);
            br.Opacity = (float)_ko;
            ctx.FillRectangle(new RectF(0, 0, s, s), br);
        }

        void DrawContent(DeckForm w, ID2D1DeviceContext ctx, Content c, Matrix3x2 xf, double now)
        {
            switch (c)
            {
                case ImgC i:
                {
                    WMI.BitmapSource src = i.Still;
                    if (i.Anim is { } a && a.frames.Count > 0)
                    {
                        int fi = 0;
                        if (a.total.Ticks > 0)
                        {
                            var t = Icons.GifTime(a.frames).Ticks % a.total.Ticks;
                            long acc = 0;
                            while (fi < a.delays.Count - 1 && t >= acc + a.delays[fi].Ticks) { acc += a.delays[fi].Ticks; fi++; }
                            w.NoteGif(now + (acc + a.delays[fi].Ticks - t) / 10000.0);
                        }
                        src = a.frames[fi];
                    }
                    var bmp = Gpu.Bmp(ctx, src);
                    if (bmp == null) return;
                    ctx.Transform = i.Xf * xf;
                    var ps = bmp.PixelSize;
                    RectF? sr = i.SrcRel is { } r ? new RectF(r.X * ps.Width, r.Y * ps.Height, r.Width * ps.Width, r.Height * ps.Height) : null;
                    ctx.DrawBitmap(bmp, i.Dest, i.Opacity, HQ, sr, null);
                    break;
                }
                case IconC ic:
                {
                    ctx.Transform = Matrix3x2.CreateScale(ic.Size / 24f) * ic.Xf * xf;
                    var b = w.Solid(ic.Color); b.Opacity = ic.Opacity;
                    ctx.DrawGeometry(ic.Geo, b, 1.8f, Gpu.RoundStroke);
                    break;
                }
                case TextC t:
                {
                    ctx.Transform = t.Xf * xf;
                    var b = w.Solid(t.Color); b.Opacity = t.Opacity;
                    ctx.DrawTextLayout(t.At, t.Layout, b, DrawTextOptions.None);
                    break;
                }
            }
        }

        public void Flash(bool ok)
        {
            _ringCol = ok ? Gpu.C("#3f9f63") : Gpu.C("#d24c4c");
            _ring.Set(1);
            _ring.To(0, ok ? 450 : 900, Ease.QuadOut);
        }
    }
}
