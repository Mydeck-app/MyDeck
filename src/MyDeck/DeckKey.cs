using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Runtime.CompilerServices;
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
        protected virtual double PressK(double now) => 1;   // 누르는 동안 살짝 작게 (버튼만)
        public virtual void Dispose() { }

        /// 크기·이동을 반영한 변환 (칸 왼쪽 위 p 기준, 가운데를 중심으로 확대)
        protected Matrix3x2 Xf(Vector2 p, double now)
        {
            float s = (float)Size, sc = (float)(Scale.Get(now) * PressK(now));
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
            if (Hidden || w.Arranging) return;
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
        public Vector3 Fit;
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
            // PC 상태 '출력 장치' · '입력 장치' 버튼: 맨 위 제목
            if (a.Str("type") == "stat" && a.Str("show") is "output" or "input") return a.Str("show") == "output" ? "출력 장치" : "입력 장치";
            // 컴퓨터 볼륨 · 마이크 볼륨: 지금 쓰는 출력 · 입력 장치 이름 (짧게)
            if (a.Str("type") == "slider" && a.Str("target") is "" or "output") return DevShort(State.Current["output"]?.GetValue<string>());
            if (a.Str("type") == "slider" && a.Str("target") == "mic") return DevShort(State.Current["input"]?.GetValue<string>());
            if (a.Str("type") != "slider" || (a.Str("target") != "brightness" && a.Str("target") != "contrast")) return "";
            var mon = a.Str("monitor", "all");
            if (mon == "all" || mon == "") return "";
            return State.Current["monNames"]?[mon]?.GetValue<string>() ?? "";
        }

        /// "스피커(2- Razer BlackShark V2 Pro)" → "Razer BlackShark V2 Pro" (웹 devShort와 같게, 18자까지)
        internal static string DevShort(string n)
        {
            n ??= "";
            var m = System.Text.RegularExpressions.Regex.Match(n, @"\((?:\d+-\s*)?(.+)\)\s*$");
            var s = m.Success ? m.Groups[1].Value : n;
            return s.Length > 18 ? s.Substring(0, 18) : s;
        }

        string StateSig()
        {
            var r = Resolve();
            return $"{r.on}|{r.off}|{r.icon}|{r.image}|{r.color}|{r.label}|{State.Current["run"]?[Data.Str("id")] != null}|{State.StatusRing(Data)}|{(IsSlider ? CurVol : -1)}|{MonitorName(A)}|{Labels.Meter(Data)}|{Labels.ClockSig(A)}";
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
        Color4 _statusRingColor;
        bool _off, _transparent, _cover, _liquid, _neon, _frost, _runDot, _hasStatusRing;
        // 37번 새 효과: 리빌·토널·앰비언트 (리퀴드는 _liquid), 빛 따라가기·누른 자리
        bool _reveal, _tonal, _amb;
        float _imgOp = 1;
        ImgC _mainImg;                 // 버튼 속 그림 (가장자리 굴절·앰비언트 빛 색)
        ID2D1RadialGradientBrush _spec, _glowFill;
        // 재질별 반사광. 가로·세로 반경, 강도, 색을 한 번 정하고 포인터가 들어올 때만 붓을 만든다.
        (float x, float y, float alpha, Color4 tint) _finish;
        static (float, float, float, Color4) Finish(string fx) => fx switch
        {
            "metal" => (.19f, .94f, .30f, new Color4(.82f,.91f,1,1)),
            "ice" => (.34f, .52f, .26f, new Color4(.55f,.88f,1,1)),
            "gem" => (.23f, .26f, .42f, new Color4(.88f,.78f,1,1)),
            "gel" or "lens" => (.32f, .18f, .34f, Gpu.W(1)),
            "glass" or "glassin" or "acrylic" => (.48f, .28f, .21f, Gpu.W(1)),
            "soft" or "bevel" or "frost" or "fluent" or "mica" => (.68f, .61f, .12f, Gpu.W(1)),
            "liquid" => (.38f, .23f, .16f, Gpu.W(1)),
            _ => default
        };
        Color4 _ambBase;
        Vector2? _lightAt;             // 빛 자리 (0~1, 마우스·누른 곳)
        double _pressAt = -1e9; Vector2 _pressPt;
        public bool Shine;
        double _rad = 8, _blur, _ko, _bgA, _blurOp;
        Color4 _bgCol, _fillCol;
        double _fillH, _shadeH = -1;
        Box _fxLayer, _fxTop, _inner, _edge;
        (Color4 color, double depth, double sigma)? _shadowSpec;
        ID2D1Bitmap1 _shadowBmp; float _shadowPad;
        readonly record struct ShadowKey(double Size, double Radius, Color4 Color, double Depth, double Sigma, float Scale);
        ShadowKey? _shadowSig;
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
        sealed class TextC : Content { public IDWriteTextLayout Layout; public Vector2 At; public Color4 Color; public Color4? Shadow; public Matrix3x2 Xf = Matrix3x2.Identity; }

        public override void Dispose()
        {
            foreach (var r in _res) r?.Dispose();
            _res.Clear();
            foreach (var c in _content) if (c is TextC t) t.Layout?.Dispose();
            _content.Clear();
            _shadowBmp?.Dispose(); _shadowBmp = null; _shadowSig = null;
            _lgBmp?.Dispose(); _lgBmp = null;
            _fxBorder?.Dispose(); _fxAff?.Dispose(); _fxDisp?.Dispose(); _fxBorder = null; _fxAff = null; _fxDisp = null;
            _lqSh?.Dispose(); _lqSh = null; _lqShSig = null; _lqShReady = false;
            _lqImg?.Dispose(); _lqImg = null; _lqImgSig = null; _fiAff?.Dispose(); _fiMask?.Dispose(); _fiDisp?.Dispose(); _fiCrop?.Dispose(); _fiBorder?.Dispose(); _fiAff = null; _fiMask = null; _fiDisp = null; _fiCrop = null; _fiBorder = null;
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
        /// 빛 자리를 따라 옮길 둥근 그라데이션 붓 (가운데는 Draw에서 정함)
        ID2D1RadialGradientBrush SpecBrush(ID2D1DeviceContext ctx, float s, float r, params (Color4 c, float at)[] stops) =>
            Keep(ctx.CreateRadialGradientBrush(new RadialGradientBrushProperties(new Vector2(s * .25f, s * .08f), Vector2.Zero, r * s, r * s), Stops(ctx, stops)));
        /// 움직이는 그림의 지금 장면
        static WMI.BitmapSource CurFrame(ImgC i)
        {
            if (i == null) return null;
            if (i.Anim is not { } a || a.frames.Count == 0) return i.Still;
            if (a.total.Ticks <= 0) return a.frames[0];
            var t = Icons.GifTime(a.frames).Ticks % a.total.Ticks;
            long acc = 0; int fi = 0;
            while (fi < a.delays.Count - 1 && t >= acc + a.delays[fi].Ticks) { acc += a.delays[fi].Ticks; fi++; }
            return a.frames[fi];
        }
        static readonly Vector2[] OutlineOffs = { new(-0.8f, 0), new(0.8f, 0), new(0, -0.8f), new(0, 0.8f) };
        static (Vector2, Vector2) Ang(double deg)
        {
            double r = deg * Math.PI / 180, dx = Math.Sin(r), dy = -Math.Cos(r), half = (Math.Abs(dx) + Math.Abs(dy)) / 2;
            return (new((float)(.5 - dx * half), (float)(.5 - dy * half)), new((float)(.5 + dx * half), (float)(.5 + dy * half)));
        }

        /// 모양을 지금 크기로 다시 만듦 (예전 Refresh + ApplyDecor)
        void Build(ID2D1DeviceContext ctx, Vector2 p, DeckForm.BgRef bgRef)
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
            var ring = State.StatusRing(b);
            _hasStatusRing = ring != null;
            if (_hasStatusRing) _statusRingColor = Gpu.C(ring);

            string fx = b.Str("fx"); if (fx == "shine") fx = "soft";   // 반짝임은 없앰 → 부드러움으로
            _liquid = fx == "liquid";
            // 리퀴드 유리 모양 (편집 화면 효과 칸의 두께·휘는 세기·테두리 빛, 기본은 시안에서 맞춘 값)
            _lqBev = (float)Math.Clamp(b.Num("lqBev", LiquidGpu.Bev * 100), 8, 40) / 100f; _lqStr = (float)Math.Clamp(b.Num("lqStr", LiquidGpu.Str * 100), 0, 200) / 100f; _lqLit = (float)Math.Clamp(b.Num("lqLit", LiquidGpu.Lit * 100), 0, 100) / 100f; _lqBlur = Math.Clamp(b.Int("lqBlur", 0), 0, 40); _neon = fx == "neon"; _frost = fx is "frost" or "fluent"; Shine = fx == "shine";
            _reveal = fx == "reveal"; _tonal = fx == "tonal"; _amb = fx == "ambient";
            _finish = Finish(fx);
            _mainImg = null; _spec = _glowFill = null;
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
                // 흰 번짐 같은 덧칠은 없음: 굴절(Prepare)과 테두리 빛(DrawFx37)만 (시안과 같게)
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
                _fxLayer.Bg = Lin(ctx, s, top, bottom, ko, (W(.38), 0), (W(.04), .19f), (W(.18), .26f), (K(.12), .49f), (K(.19), .54f), (W(.13), .76f), (W(.04), .86f), (K(.26), 1));
                SetLine(ctx, _fxTop, 1, 1, 1, 1, Lin(ctx, s, top, bottom, ko, (W(.75), 0), (K(.4), .06f), (K(.4), .94f), (K(.5), 1)));
                SetLine(ctx, _inner, 2, 2, 2, 2, Sol(ctx, W(.12), ko));
            }
            // 새 효과 6가지 (웹 app.js decorVars 와 같은 값). 모두 멈춰 있는 붓이라 프레임에 부담 없음
            else if (fx == "glassin")   // 유리 속
            {
                var (a0, a1) = Ang(165);
                _fxLayer.Bg = Lin(ctx, s, top, bottom, ko, (K(.30), 0), (K(0), .12f), (K(0), .85f), (K(.28), 1));
                _fxTop.Bg = Lin(ctx, s, a0, a1, ko, (W(.42), 0), (W(.14), .30f), (W(0), .31f));
                SetLine(ctx, _fxTop, 1, 1, 1, 1, Sol(ctx, W(.38), ko));
                _inner.Bg = Rad(ctx, s, new(.5f, 1.08f), new(.5f, 1.08f), .7f, .3f, ko, (W(.22), 0), (W(0), .7f));
                SetLine(ctx, _inner, 4, 4, 4, 4, Sol(ctx, W(.07), ko));
            }
            else if (fx == "lens")   // 두꺼운 렌즈
            {
                _fxLayer.Bg = Rad(ctx, s, new(.5f, .5f), new(.5f, .5f), .75f, .75f, ko, (K(0), .55f), (K(.42), 1));
                _fxTop.Bg = Rad(ctx, s, new(.5f, .26f), new(.5f, .26f), .42f, .26f, ko, (W(.5), 0), (W(.06), .96f), (W(0), 1));
                SetLine(ctx, _fxTop, 1.5f, 1.5f, 1.5f, 1.5f, Sol(ctx, W(.45), ko));
                _inner.Bg = Rad(ctx, s, new(.5f, .5f), new(.5f, .5f), .72f, .72f, ko, (W(0), .7f), (W(.12), 1));
                SetLine(ctx, _inner, 6, 6, 6, 6, Sol(ctx, W(.06), ko));
            }
            else if (fx == "ice")   // 얼음 속
            {
                var ice = new Color4(225 / 255f, 240 / 255f, 1, 1);
                var (a0, a1) = Ang(150);
                _fxLayer.Bg = Rad(ctx, s, new(.5f, .5f), new(.5f, .5f), .6f, .6f, ko, (WithA(ice, 0), .55f), (WithA(ice, .30), .9f));
                _fxTop.Bg = Lin(ctx, s, a0, a1, ko, (W(.28), 0), (W(0), .35f));
                SetLine(ctx, _fxTop, 1, 1, 1, 1, Sol(ctx, new Color4(230 / 255f, 245 / 255f, 1, .55f), ko));
                SetLine(ctx, _inner, 0, 2, 0, 0, Sol(ctx, W(.5), ko));
            }
            else if (fx == "gel")   // 젤 (물방울)
            {
                _fxLayer.Bg = Rad(ctx, s, new(.5f, 1.05f), new(.5f, 1.05f), .8f, .45f, ko, (W(.35), 0), (W(0), .7f));
                _fxTop.Bg = Rad(ctx, s, new(.5f, .25f), new(.5f, .25f), .43f, .26f, ko, (W(.62), 0), (W(.10), .95f), (W(0), 1));
                SetLine(ctx, _fxTop, 1, 1, 1, 1, Sol(ctx, W(.25), ko));
                SetLine(ctx, _inner, 0, 0, 0, 3, Sol(ctx, K(.22), ko));
            }
            else if (fx == "acrylic")   // 아크릴 판
            {
                var (a0, a1) = Ang(125);
                _fxTop.Bg = Lin(ctx, s, a0, a1, ko, (W(.16), 0), (W(0), .23f), (W(0), .34f), (W(.19), .35f), (W(.03), .51f), (W(0), .52f), (W(.11), .58f), (W(0), .59f), (K(.12), 1));
                SetLine(ctx, _fxTop, 1, 1, 1, 1, Sol(ctx, W(.3), ko));
                SetLine(ctx, _inner, 3, 3, 0, 0, Sol(ctx, W(.12), ko));
                SetLine(ctx, _fxLayer, 0, 0, 3, 3, Sol(ctx, K(.18), ko));
            }
            else if (fx == "gem")   // 보석
            {
                var (a0, a1) = Ang(160);
                _fxLayer.Bg = Rad(ctx, s, new(.84f, .82f), new(.84f, .82f), .12f, .12f, ko, (W(.45), 0), (W(0), .7f));
                _fxTop.Bg = Rad(ctx, s, new(.18f, .16f), new(.18f, .16f), .18f, .18f, ko, (W(.75), 0), (W(0), .7f));
                SetLine(ctx, _fxTop, 1.5f, 1.5f, 1.5f, 1.5f, Sol(ctx, W(.5), ko));
                _inner.Bg = Lin(ctx, s, a0, a1, ko, (W(.28), 0), (W(.06), .27f), (K(.09), .275f), (K(0), .49f), (W(.13), .73f), (K(.18), .735f), (K(.04), 1));
                SetLine(ctx, _inner, 3, 3, 3, 3, Sol(ctx, K(.25), ko));
            }
            else if (fx == "neon")
            {
                _fxLayer.Bg = Sol(ctx, new Color4(8 / 255f, 8 / 255f, 10 / 255f, 184 / 255f), ko);
            }
            else if (fx == "fluent")   // 아크릴 (Fluent): 많이 흐린 뒤 + 옅은 어둠 층 + 알갱이(_frost) + 윗변 빛
            {
                _fxLayer.Bg = Sol(ctx, new Color4(20 / 255f, 20 / 255f, 26 / 255f, .18f), ko);
                _fxTop.Bg = Lin(ctx, s, top, bottom, ko, (W(.07), 0), (W(0), .5f));
                SetLine(ctx, _fxTop, 1, 1, 1, 1, Lin(ctx, s, top, bottom, ko, (W(.30), 0), (W(.08), .12f), (W(.08), 1)));
            }
            else if (fx == "mica")   // 미카: 흐림 없이 배경화면 평균색으로 살짝 물든 불투명 판
            {
                var baseC = _transparent ? Gpu.C("#202020") : Gpu.C(bg);
                var t = Icons.AvgColor(bgRef.Src);
                if (t is { } tv) baseC = new Color4(baseC.R + ((float)tv.r - baseC.R) * .35f, baseC.G + ((float)tv.g - baseC.G) * .35f, baseC.B + ((float)tv.b - baseC.B) * .35f, 1);
                _transparent = false; _bgA = 1; _bgCol = baseC;
                SetLine(ctx, _fxTop, 1, 1, 1, 1, Lin(ctx, s, top, bottom, ko, (W(.10), 0), (W(.06), .1f), (W(.06), 1)));
            }
            else if (fx == "reveal")   // 리빌: 평소 옅은 테두리, 마우스 자리 테두리가 빛남 (Draw에서)
            {
                SetLine(ctx, _fxTop, 1.5f, 1.5f, 1.5f, 1.5f, Sol(ctx, W(.10), ko));
                _spec = SpecBrush(ctx, s, .6f, (W(.9), 0), (W(.25), .35f), (W(.06), .65f), (W(0), 1));
                _glowFill = SpecBrush(ctx, s, .6f, (W(.10), 0), (W(0), 1));
                _glowFill.Opacity = _spec.Opacity = (float)ko;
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
                if (!neon) { SetLine(ctx, _fxTop, 0, 1, 0, 0, Sol(ctx, W(.3), ko)); if (et <= 0) SetLine(ctx, _edge, 1, 1, 1, 1, Sol(ctx, WithA(gc, .8), ko)); }
            }
            else if (_amb) { _shadowSpec = (new Color4(1, 1, 1, (float)(0.85 * ko)), 0, (10 + sh * 0.5) / 3); _ambBase = _transparent ? new Color4(.35f, .42f, 1, 1) : Gpu.C(bg); }
            else if (sh > 0) _shadowSpec = (K(sh / 100.0 * 0.7 * ko), sh * 0.08, sh * 0.3 / 3);

            // ---- 내용 ----
            double iz = Math.Clamp(b.Int("imageZoom", 100), 20, 500) / 100.0;
            double ix = Math.Clamp(b.Num("imageX", 0), -400, 400) / 100.0, iy = Math.Clamp(b.Num("imageY", 0), -400, 400) / 100.0;
            var file = image != "" ? Paths.IconFile(image) : null;
            if (file != null && file.EndsWith(".svg", StringComparison.OrdinalIgnoreCase)) file = null;
            float imgOp = (float)_w.Op("image"), textOp = (float)_w.Op("text");
            _imgOp = imgOp;
            var labelPos = b.Str("labelPos", "below");
            _cover = b.Str("imageFit") == "cover" && image != "";
            var imgC = file != null ? Img(file) : null;
            var btnBmp = imgC?.Anim?.frames[0] ?? imgC?.Still;
            _mainImg = imgC;
            if (_tonal && Icons.AvgColor(btnBmp) is { } tc)   // 토널: 그림 대표색의 깊은 톤으로 칠한 판 (웹 tonalHex와 같은 계산)
            {
                _transparent = false; _bgA = 1;
                _bgCol = Gpu.C(Icons.Tonal(tc.r, tc.g, tc.b));
            }
            double lxPct = b["labelX"]?.GetValue<double>() ?? 50, lyPct = b["labelY"]?.GetValue<double>() ?? 50;
            bool statPanel = Labels.IsStatPanel(A);
            var fitF = bgRef.F;
            // 글씨 칸 [u0,u1,v0,v1] 뒤 배경으로 정한 글자 '자동' 색과 옅은 반대 밝기 그림자
            (Color4 col, Color4 sh) AutoAt(double[] reg)
            {
                var bdx = Icons.Backdrop(
                    bgRef.Src, p.X - bgRef.Rect.X, p.Y - bgRef.Rect.Y, bgRef.Rect.Width, bgRef.Rect.Height, bgRef.Opacity,
                    bg, _transparent, _bgA, _ko, _neon,
                    btnBmp, _cover, imgOp, iz, ix, iy, labelPos, lxPct, lyPct, statPanel,
                    s, reg, fitF.X, fitF.Y, fitF.Z);
                var (fh, shh, sa) = Icons.AutoText(bdx);
                return (Gpu.C(fh), WithA(Gpu.C(shh), sa));
            }
            var (auto, autoSh) = AutoAt(null);
            var iconCol = b.Str("iconColor") != "" ? Gpu.C(b.Str("iconColor")) : auto;
            var g = _w.Cfg["settings"] as JsonObject ?? new JsonObject();
            var textCol = b.Str("labelColor") != "" ? Gpu.C(b.Str("labelColor")) : g.Str("fontColor") != "" ? Gpu.C(g.Str("fontColor")) : auto;
            // 글씨 뒤는 안 건드림. 글자 색이 '자동'이고 뒤가 얼룩덜룩할 때만 글씨에 딱 붙는 얇은 테두리
            bool autoText = b.Str("labelColor") == "" && g.Str("fontColor") == "";
            Color4? textShadow = autoText ? autoSh : null;
            // 글씨 칸마다 색 (자동일 때만): 칸 자리 px → 0~1
            (Color4 col, Color4? sh) Cell(double x0, double x1, double y0, double y1)
            {
                if (!autoText) return (textCol, null);
                var (c, h) = AutoAt(new[] { x0 / s, x1 / s, y0 / s, y1 / s });
                return (c, h);
            }
            double labelScale = ((b["action"] as JsonObject)?.Str("type") == "pageIndicator" ? Math.Clamp(b.Int("labelSize", 100), 50, 180) / 100.0 : 1)
                * Math.Clamp(g.Int("fontSize", 100), 60, 160) / 100.0;
            bool showLabel = _w.Cfg["settings"].Bool("showLabels", true) && !b.Bool("hideLabel") && label != "" && s >= 28;   // 아주 작은 버튼만 글씨 숨김 (40 → 28: 작게 줄인 버튼판에서 글씨가 사라지던 것)
            _autoBgSig = (_transparent || _bgA * _ko < 0.99) && bgRef.Src != null ? Backdrop(p, bgRef) : default;
            if (IsSlider)
            {
                // 게이지: 남은 위쪽을 어둡게 (0%면 전부 어둡고 100%면 그대로). 그림이 있든 없든 같은 모습
                _fillH = 0;
                _shadeH = CurVol >= 0 ? (100 - Math.Min(100, CurVol)) / 100.0 * s : -1;
            }
            else
            {
                // 타이머 남은 시간, CPU·GPU·RAM 사용률: 버튼 아래부터 채움
                _shadeH = -1;
                int meter = Labels.Meter(b);
                _fillH = meter > 0 ? meter / 100.0 * s : 0;
                _fillCol = A.Str("type") == "timer" && Labels.TimerDone(b, out _) ? new Color4(0.96f, 0.45f, 0.13f, 0.75f)
                         : A.Str("type") == "timer" ? (Light(bg) ? new Color4(0, 0, 0, 0.19f) : new Color4(0.23f, 0.51f, 0.96f, 0.35f))
                         : meter >= 90 ? new Color4(0.94f, 0.27f, 0.27f, 0.35f) : MeterCol();
                Color4 MeterCol() { var (mc, _) = AutoAt(new[] { .05, .95, .3, .95 }); return new Color4(mc.R, mc.G, mc.B, 0.3f); }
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
                    rowTop = pad * 0.8f + tsz * 1.45f;
                    var (ttc, tsh) = Cell(pad, s - pad, pad * 0.8, rowTop);
                    _content.Add(new TextC { Layout = lt, At = new Vector2(pad, pad * 0.8f), Color = ttc, Shadow = tsh, Opacity = 0.68f * textOp });
                }
                float rh = (float)((s - rowTop - pad) / rows.Count);
                var fn = Gpu.Fmt(fam, fsz, 400); var fv = Gpu.Fmt(fam, fsz, 600);
                float nameW = Math.Min((s - pad * 2) * 0.36f, Gpu.TextWidth("출력", fn) + 4);
                for (int r = 0; r < rows.Count; r++)
                {
                    float y = rowTop + rh * r + (rh - fsz * 1.35f) / 2;
                    var ln = Gpu.DW.CreateTextLayout(rows[r].name, fn, nameW, rh);
                    double ry0 = rowTop + rh * r, ry1 = ry0 + rh;
                    var (nc, nsh) = Cell(pad, pad + nameW, ry0, ry1);
                    _content.Add(new TextC { Layout = ln, At = new Vector2(pad, y), Color = nc, Shadow = nsh, Opacity = 0.72f * textOp });
                    var lv = Gpu.DW.CreateTextLayout(rows[r].value, fv, s - pad * 2 - nameW - 2, rh);
                    lv.TextAlignment = TextAlignment.Trailing; lv.WordWrapping = WordWrapping.NoWrap;
                    Trim(lv, fv);
                    var (vc, vsh) = Cell(pad + nameW + 2, s - pad, ry0, ry1);
                    _content.Add(new TextC { Layout = lv, At = new Vector2(pad + nameW + 2, y), Color = vc, Shadow = vsh, Opacity = textOp });
                }
                return;
            }

            var family = Gpu.Family(g.Str("font") != "" ? g.Str("font") + ", Segoe UI Variable Text, Segoe UI, Malgun Gothic" : "Segoe UI Variable Text, Segoe UI, Malgun Gothic");
            int weight = g.Bool("fontBold") ? 700 : 500;

            // 시계 · 달력: 아이콘·이름 대신 큰 숫자 (+ 작은 글씨)
            if (Labels.IsClock(A))
            {
                var now = DateTime.Now;
                if (A.Str("type") == "calendar" && A.Str("show", "today") == "month")
                {
                    // 이번 달: 위에 'n월', 아래 7칸 줄, 오늘은 강조색 굵게
                    bool mon = A.Bool("mon");
                    float pad = s * 0.06f, tsz = (float)Math.Max(7, s * 0.1);
                    var tf = Gpu.Fmt(family, tsz, 700);
                    var calT = Gpu.DW.CreateTextLayout($"{now.Month}월", tf, s - pad * 2, tsz * 2); calT.TextAlignment = TextAlignment.Center;
                    var (calC, calSh) = Cell(pad, s - pad, pad, pad + tsz * 1.4);
                    _content.Add(new TextC { Layout = calT, At = new Vector2(pad, pad * 0.6f), Color = calC, Shadow = calSh, Opacity = textOp });
                    var first = new DateTime(now.Year, now.Month, 1);
                    int lead = ((int)first.DayOfWeek - (mon ? 1 : 0) + 7) % 7, days = DateTime.DaysInMonth(now.Year, now.Month), rowsN = (lead + days + 6) / 7;
                    float calTop = pad + tsz * 1.5f, cw = (s - pad * 2) / 7f, chh = (s - calTop - pad) / rowsN, nsz = (float)Math.Max(6, Math.Min(cw, chh) * 0.62);
                    var nf = Gpu.Fmt(family, nsz, 500); var nfb = Gpu.Fmt(family, nsz, 800);
                    var acc = new Color4(0.96f, 0.57f, 0.2f, 1);
                    for (int dd = 1; dd <= days; dd++)
                    {
                        int i = lead + dd - 1, cx = i % 7, cy = i / 7; bool today = dd == now.Day;
                        var l = Gpu.DW.CreateTextLayout(dd.ToString(), today ? nfb : nf, cw, chh); l.TextAlignment = TextAlignment.Center;
                        float x = pad + cw * cx, y = calTop + chh * cy + (chh - nsz * 1.3f) / 2;
                        var (cc, csh) = Cell(x, x + cw, calTop + chh * cy, calTop + chh * (cy + 1));
                        _content.Add(new TextC { Layout = l, At = new Vector2(x, y), Color = today ? acc : cc, Shadow = csh, Opacity = (today ? 1 : 0.85f) * textOp });
                    }
                    return;
                }
                var (main, sub) = Labels.ClockText(A, now);
                bool cal = A.Str("type") == "calendar";
                double k = main.Length <= 2 ? 0.56 : main.Length <= 5 ? 0.3 : 0.21;
                float msz = (float)Math.Max(8, s * k), ssz = (float)Math.Max(7, s * 0.11);
                var mf = Gpu.Fmt(family, msz, 700); var sf = Gpu.Fmt(family, ssz, 500);
                var ml = Gpu.DW.CreateTextLayout(main, mf, s, msz * 2); ml.TextAlignment = TextAlignment.Center; ml.WordWrapping = WordWrapping.NoWrap;
                float mh = msz * 1.22f, sh2 = sub != "" ? ssz * 1.4f : 0, y0 = (s - mh - sh2) / 2;
                float my = cal ? y0 + sh2 : y0, sy = cal ? y0 : y0 + mh;   // 달력 오늘: 작은 글씨(월 · 요일)가 위
                var (mc, msh) = Cell(s * 0.05, s * 0.95, my, my + mh);
                _content.Add(new TextC { Layout = ml, At = new Vector2(0, my), Color = mc, Shadow = msh, Opacity = textOp });
                if (sub != "")
                {
                    var sl2 = Gpu.DW.CreateTextLayout(sub, sf, s, ssz * 2); sl2.TextAlignment = TextAlignment.Center; sl2.WordWrapping = WordWrapping.NoWrap;
                    var (sc2, ssh) = Cell(s * 0.08, s * 0.92, sy, sy + sh2);
                    _content.Add(new TextC { Layout = sl2, At = new Vector2(0, sy), Color = sc2, Shadow = ssh, Opacity = 0.8f * textOp });
                }
                return;
            }

            var monName = MonitorName(A);
            bool hasMon = monName != "" && s >= 48;
            double monTop = hasMon ? s * 0.15 : 0;   // 맨 위 작은 글씨 몫: 아이콘 · 이름은 그 아래 칸에서 가운데
            if (hasMon)
            {
                var f = Gpu.Fmt(family, (float)Math.Clamp(s * 0.095, 7, 12), 400);
                var l = Gpu.DW.CreateTextLayout(monName, f, s - 8, 100);
                l.TextAlignment = TextAlignment.Center;
                Trim(l, f);
                var (mc, msh) = Cell(s * 0.08, s * 0.92, s * 0.02, s * 0.16);
                _content.Add(new TextC { Layout = l, At = new Vector2(4, (float)(s * 0.045)), Color = mc, Shadow = msh, Opacity = 0.6f * textOp });
            }

            if (_cover && imgC != null)
            {
                var c = imgC;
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
            double isz = stacked ? s * (hasMon ? 0.31 : 0.38) : s * (hasMon ? 0.42 : 0.5);
            Content ic = null; double icH = 0;
            if (!_cover)
            {
                if (imgC != null)
                {
                    var c = imgC;
                    {
                        double box = stacked ? s * (hasMon ? 0.38 : 0.46) : s * (hasMon ? 0.56 : 0.66);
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
                return new TextC { Layout = l, Color = textCol, Shadow = textShadow, Opacity = textOp };
            }

            float ox = 0;
            if (stacked)
            {
                var t = MakeLabel(s - 8);
                var m = t.Layout.Metrics;
                double gapY = ic != null ? s * (hasMon ? 0.04 : 0.06) : 0;
                double total = icH + gapY + m.Height;
                double y0 = monTop + Math.Max(0, (s - monTop - total) / 2);
                if (ic != null) Put(ic, (s - icH) / 2, y0);
                t.At = new Vector2(4, (float)(y0 + icH + gapY));
                _content.Add(t);
                return;
            }
            if (ic != null) Put(ic, (s - icH) / 2, monTop + (s - monTop - icH) / 2);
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
                    double y = labelPos == "top" ? monTop + s * 0.07 : labelPos == "middle" ? monTop + (s - monTop - m.Height) / 2 : s - s * 0.07 - m.Height;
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
        // 리퀴드: 버튼 속 그림도 같은 지도로 휘게 한 그림 (움직이는 그림은 장면이 바뀔 때마다)
        ID2D1Bitmap1 _lqImg; string _lqImgSig; bool _lqImgReady;
        // 리퀴드 셰이더(LiquidGpu)로 그린 버튼 전체 (배경 굴절 + 그림 + 테두리 빛 + 그림자). 되면 아래 예전 방식은 안 씀
        LiquidGpu.Target _lqSh; string _lqShSig; bool _lqShReady; float _lqPadDip, _lqDip, _lqBev = LiquidGpu.Bev, _lqStr = LiquidGpu.Str, _lqLit = LiquidGpu.Lit; int _lqBlur;
        Vortice.Direct2D1.Effects.AffineTransform2D _fiAff; Vortice.Direct2D1.Effects.AlphaMask _fiMask; Vortice.Direct2D1.Effects.DisplacementMap _fiDisp;
        // 둥글기별 가림 그림: keep = 휜 그림이 남는 정도(바깥 끝은 주변 배경으로), light = 테두리 빛
        static readonly Dictionary<(IntPtr, int), (ID2D1Bitmap1 keep, ID2D1Bitmap1 light)> _lqMasks = new();
        Vortice.Direct2D1.Effects.Crop _fiCrop; Vortice.Direct2D1.Effects.Border _fiBorder;
        readonly record struct BackdropKey(int X, int Y, WMI.BitmapSource Source, float Opacity, Vector3 Fit);
        BackdropKey _autoBgSig;
        static BackdropKey Backdrop(Vector2 p, DeckForm.BgRef bg) =>
            new((int)Math.Round(p.X / 24), (int)Math.Round(p.Y / 24), bg.Src, bg.Opacity, bg.F);
        Vortice.Direct2D1.Effects.Border _fxBorder; Vortice.Direct2D1.Effects.AffineTransform2D _fxAff; Vortice.Direct2D1.Effects.DisplacementMap _fxDisp;
        const int LgN = 256;
        /// 이 버튼이 쓰는 흐림 정도 (없으면 0) — 옆 장 배경을 미리 흐려 둘 때
        public int BlurNeed => _liquid && !LiquidGpu.Ready ? Math.Max(1, (int)_blur) : _liquid ? _lqBlur : _blur > 0 ? (int)_blur : 0;   // 셰이더 리퀴드는 흐린 배경이 필요 없음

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

        static (ID2D1Bitmap1 keep, ID2D1Bitmap1 light) LqMasks(ID2D1DeviceContext ctx, int rp)
        {
            IntPtr dev; using (var dv = ctx.Device) dev = dv.NativePointer;   // 그래픽 장치가 바뀌면 다시 만듦
            if (_lqMasks.TryGetValue((dev, rp), out var hit)) return hit;
            const int n = LgN;
            double r = Math.Min(.5, rp / 100.0) * n, h = n / 2.0, w = n * DeckWindow.LgBezel, rimW = n * 0.0107;
            var keep = new byte[n * n * 4];
            var light = new byte[n * n * 4];
            for (int y = 0; y < n; y++)
                for (int x = 0; x < n; x++)
                {
                    double px = x + .5 - h, py = y + .5 - h, qx = Math.Abs(px) - (h - r), qy = Math.Abs(py) - (h - r);
                    double ox = Math.Max(qx, 0), oy = Math.Max(qy, 0), ol = Math.Sqrt(ox * ox + oy * oy);
                    double sd = ol + Math.Min(Math.Max(qx, qy), 0) - r;   // 밖이 +, 안이 −
                    double nx, ny;
                    if (ol > 0) { nx = ox / ol; ny = oy / ol; } else if (qx > qy) { nx = 1; ny = 0; } else { nx = 0; ny = 1; }
                    nx *= Math.Sign(px); ny *= Math.Sign(py);
                    double k = 1 - Math.Clamp(-sd / w, 0, 1);
                    // 휘어 가져온 자리가 버튼 밖에 가까울수록 주변 배경이 보임
                    double at = sd + n * DeckWindow.LgMax * Math.Pow(k, 2.2);
                    double a = 1 - Smooth(-.2 * w, .6 * w, at);
                    // 테두리 빛: 왼쪽 위가 가장 밝고 오른쪽 아래는 옅게
                    double f = nx * -.552 + ny * -.834;
                    double rim = Smooth(-rimW, 0, sd) * (Math.Pow(Math.Max(f, 0), 2) + .3 * Math.Pow(Math.Max(-f, 0), 2) + .12);
                    double lt = Math.Clamp(rim * 1.2 + Math.Pow(k, 3) * Math.Pow(Math.Abs(f), 3) * .18, 0, 1);
                    int i = (y * n + x) * 4;
                    keep[i] = keep[i + 1] = keep[i + 2] = keep[i + 3] = (byte)(a * 255);
                    light[i] = light[i + 1] = light[i + 2] = light[i + 3] = (byte)(lt * 255);
                }
            return _lqMasks[(dev, rp)] = (Gpu.Raw(ctx, n, n, keep), Gpu.Raw(ctx, n, n, light));
        }
        static double Smooth(double a, double b, double v) { double t = Math.Clamp((v - a) / (b - a), 0, 1); return t * t * (3 - 2 * t); }

        /// 버튼 속 그림을 굴절 지도로 휘게 해 _lqImg(LgN×LgN)에 그림. 바깥 끝은 주변 배경으로 부드럽게 넘어감
        void RenderLiquidImg(ID2D1DeviceContext ctx, ID2D1Bitmap1 bmp, ImgC i, int rp)
        {
            const int n = LgN;
            float s = (float)Size;
            var (map, scale, _) = LgMap(ctx, rp);
            var props = new BitmapProperties1(new Vortice.DCommon.PixelFormat(Vortice.DXGI.Format.B8G8R8A8_UNorm, Vortice.DCommon.AlphaMode.Premultiplied), 96, 96, BitmapOptions.Target);
            _lqImg ??= ctx.CreateBitmap(new Vortice.Mathematics.SizeI(n, n), IntPtr.Zero, 0, props);
            if (_fiDisp == null)
            {
                _fiAff = new Vortice.Direct2D1.Effects.AffineTransform2D(ctx) { InterPolationMode = AffineTransform2DInterpolationMode.HighQualityCubic, BorderMode = BorderMode.Hard };
                _fiCrop = new Vortice.Direct2D1.Effects.Crop(ctx);
                _fiBorder = new Vortice.Direct2D1.Effects.Border(ctx) { EdgeModeX = BorderEdgeMode.Clamp, EdgeModeY = BorderEdgeMode.Clamp };
                _fiDisp = new Vortice.Direct2D1.Effects.DisplacementMap(ctx) { XChannelSelect = ChannelSelector.R, YChannelSelect = ChannelSelector.G };
                _fiMask = new Vortice.Direct2D1.Effects.AlphaMask(ctx);
                _fiCrop.SetInput(0, _fiAff.Output, true);
                _fiBorder.SetInput(0, _fiCrop.Output, true);
                _fiMask.SetInput(0, _fiDisp.Output, true);
            }
            var ps = bmp.PixelSize;
            var sr = i.SrcRel is { } r ? new RectF(r.X * ps.Width, r.Y * ps.Height, r.Width * ps.Width, r.Height * ps.Height) : new RectF(0, 0, ps.Width, ps.Height);
            _fiAff.SetInput(0, bmp, true);
            _fiAff.TransformMatrix = Matrix3x2.CreateTranslation(-sr.X, -sr.Y) * Matrix3x2.CreateScale(i.Dest.Width / sr.Width, i.Dest.Height / sr.Height)
                * Matrix3x2.CreateTranslation(i.Dest.X, i.Dest.Y) * i.Xf * Matrix3x2.CreateScale(n / s);
            // 그림이 버튼을 다 덮으면 끝 색을 바깥으로 늘려 휜 자리에 빈틈이 없게. 작게 줄인 그림은 그대로
            var toMap = i.Xf * Matrix3x2.CreateScale(n / s);
            var c0 = Vector2.Transform(new Vector2(i.Dest.X, i.Dest.Y), toMap);
            var c1 = Vector2.Transform(new Vector2(i.Dest.X + i.Dest.Width, i.Dest.Y + i.Dest.Height), toMap);
            var lo = Vector2.Min(c0, c1); var hi = Vector2.Max(c0, c1);
            bool full = lo.X <= 1 && lo.Y <= 1 && hi.X >= n - 1 && hi.Y >= n - 1;
            _fiCrop.Rectangle = full ? new Vector4(0, 0, n, n) : new Vector4(lo.X, lo.Y, hi.X, hi.Y);
            _fiDisp.SetInput(0, full ? _fiBorder.Output : _fiCrop.Output, true);
            _fiMask.SetInput(1, LqMasks(ctx, rp).keep, true);
            _fiDisp.SetInput(1, map, true);
            _fiDisp.Scale = scale;
            var old = ctx.Target;
            var oldDpi = ctx.Dpi;
            ctx.Target = _lqImg;
            ctx.SetDpi(96, 96);
            ctx.BeginDraw();
            ctx.Transform = Matrix3x2.Identity;
            ctx.Clear(new Color4(0, 0, 0, 0));
            ctx.DrawImage(_fiMask.Output, Vector2.Zero, new Vortice.RawRectF(0, 0, n, n), Vortice.Direct2D1.InterpolationMode.Linear, CompositeMode.SourceCopy);
            ctx.EndDraw();
            ctx.Target = old;
            old?.Dispose();
            ctx.SetDpi(oldDpi.Width, oldDpi.Height);
        }

        void PrepareLiquidShader(ID2D1DeviceContext ctx, Vector2 p, DeckForm.BgRef bg)
        {
            float s = (float)Size, sc = ctx.Dpi.Width / 96f;
            float keyPx = s * sc, padPx = MathF.Ceiling(s * LiquidGpu.Pad * sc);
            int n = (int)MathF.Ceiling(keyPx + padPx * 2);
            if (n < 8 || n > 2048) return;
            var frame = _cover ? CurFrame(_mainImg) : null;
            var src = bg.Src;
            var j = new LiquidGpu.Job
            {
                N = n, KeyPx = keyPx, PadPx = padPx, RadPx = (float)_rad * sc,
                PxToDeck = Matrix3x2.CreateTranslation(-padPx, -padPx) * Matrix3x2.CreateScale(1 / sc) * Matrix3x2.CreateTranslation(p),
                Base = new Vector3(20 / 255f, 20 / 255f, 20 / 255f),
                Img = frame, ImgOpacity = _mainImg?.Opacity ?? 1,
                Bev = _lqBev, Str = _lqStr, Lit = _lqLit,
            };
            if (src != null && bg.Opacity > 0)
            {
                var (bw, bh) = LiquidGpu.SizeOf(src);
                if (bw > 0)
                {
                    j.Bg = src; j.BgOpacity = bg.Opacity; j.BgClip = bg.Rect;
                    j.BgDst = bg.Dst(bw, bh);
                    // 흐림: 미리 흐려 둔 배경 (버튼판 자리에 꽉 맞춰 만든 그림) — 만드는 동안은 또렷한 배경
                    if (_lqBlur > 0 && _w.BlurOf(src, _lqBlur, bg.Fit) is { } bl) { j.Bg = bl.bs; j.BgDst = bg.Rect; }
                }
            }
            if (frame != null)
            {
                var i = _mainImg;
                Matrix3x2.Invert(i.Xf, out var ixf);
                var sr = i.SrcRel ?? new RectF(0, 0, 1, 1);
                j.PxToImgUv = Matrix3x2.CreateTranslation(-padPx, -padPx) * Matrix3x2.CreateScale(1 / sc) * ixf
                    * Matrix3x2.CreateTranslation(-i.Dest.X, -i.Dest.Y) * Matrix3x2.CreateScale(1 / i.Dest.Width, 1 / i.Dest.Height)
                    * Matrix3x2.CreateScale(sr.Width, sr.Height) * Matrix3x2.CreateTranslation(sr.X, sr.Y);
            }
            var sig = $"{n}|{_lqBev}|{_lqStr}|{_lqLit}|{_rad:0.00}|{sc}|{RuntimeHelpers.GetHashCode(frame)}|{(frame != null ? $"{_mainImg.Dest}{_mainImg.SrcRel}{_mainImg.Xf}{j.ImgOpacity:0.00}" : "")}|{(j.Bg != null ? RuntimeHelpers.GetHashCode(j.Bg) : 0)}|{bg.Rect}|{bg.F}|{bg.Opacity:0.00}|{p.X:0.0},{p.Y:0.0}";
            if (sig != _lqShSig || _lqSh?.Bmp == null) { LiquidGpu.Render(ctx, ref _lqSh, j); _lqShSig = sig; }
            _lqPadDip = padPx / sc; _lqDip = n / sc;
            _lqShReady = true;
        }

        public void Prepare(ID2D1DeviceContext ctx, Vector2 p, DeckForm.BgRef bg, double now)
        {
            if (Size <= 0) return;
            bool needAuto = (_transparent || _bgA * _ko < 0.99) && bg.Src != null;
            var abSig = _w.IsFlipping ? _autoBgSig : needAuto ? Backdrop(p, bg) : default;
            if (Math.Abs(_builtSize - Size) > 0.01 || abSig != _autoBgSig) Build(ctx, p, bg);
            // 그림자: 한 번 그려 둔 그림
            if (_shadowSpec is { } sp)
            {
                float sc = ctx.Dpi.Width / 96f;
                var sig = new ShadowKey(Size, _rad, sp.color, sp.depth, sp.sigma, sc);
                if (sig != _shadowSig)
                {
                    _shadowSig = sig;
                    _shadowBmp?.Dispose(); _shadowBmp = null;
                    try { _shadowBmp = MakeShadow(ctx, (float)Size, (float)_rad, sp.color, (float)sp.depth, (float)sp.sigma, sc, out _shadowPad); }
                    catch (Exception e) { Log.Write("그림자 실패: " + e.Message); }
                }
            }
            // 리퀴드: 시안 셰이더로 버튼 전체를 그림 (바뀐 게 있을 때만 다시)
            _lqShReady = false;
            if (_liquid && LiquidGpu.Ready)
            {
                try { PrepareLiquidShader(ctx, p, bg); }
                catch (Exception e) { Log.Write("리퀴드 셰이더 실패: " + e.Message); _lqShSig = null; _lqShReady = false; }
                if (_lqShReady) return;
            }
            // 굴절된 버튼 속 그림 (그림·크기·둥글기·장면이 바뀔 때만 다시)
            _lqImgReady = false;
            if (_liquid && _cover && _mainImg != null && Gpu.Bmp(ctx, CurFrame(_mainImg)) is { } ib)
            {
                int irp = (int)Math.Round(Math.Clamp(_rad / Size * 100, 0, 50));
                var sig = $"{ib.NativePointer}|{Size:0.0}|{irp}|{_mainImg.Dest}|{_mainImg.SrcRel}|{_mainImg.Xf}";
                try { if (sig != _lqImgSig) { RenderLiquidImg(ctx, ib, _mainImg, irp); _lqImgSig = sig; } _lqImgReady = true; }
                catch (Exception e) { Log.Write("그림 굴절 실패: " + e.Message); _lqImgSig = null; }
            }
            // 굴절: 흐린 배경의 이 자리를 512로 한 번 그려 두고 늘려 씀
            _lgReady = false;
            if (_liquid && bg.Src != null)
            {
                var bl = _w.BlurOf(bg.Src, Math.Max(1, (int)_blur), bg.Fit);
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
        public double BusyAt;
        public float CarryHide = 1;   // 들고 다니는 동안 원래 자리 숨김
        readonly AnimVal _ring = new(0);
        // 리퀴드의 유리와 그림자는 기존 셰이더 결과를 그대로 사용한다.
        // 바뀌지 않는 글자·아이콘·테두리만 원래 픽셀 위치에서 한 번 합성한다.
        internal bool CanCacheOverlay(double now) =>
            _lqShReady && _lqSh?.Bmp != null && _clip != null && !Busy && _builtSize == Size &&
            Scale.Get(now) == 1 && PressK(now) == 1 && Tx.Get(now) == 0 && Ty.Get(now) == 0 &&
            _lightAt == null && _ring.Get(now) <= .001 && !_content.Exists(static c => c is ImgC { Anim: not null });

        Color4 _ringCol;
        Color4? _shade;

        const Vortice.Direct2D1.InterpolationMode HQ = Vortice.Direct2D1.InterpolationMode.HighQualityCubic;
        public override void Draw(DeckForm w, ID2D1DeviceContext ctx, Vector2 p, DeckForm.BgRef bg, double now, float extraOpacity = 1)
        {
            if (Size <= 0 || _clip == null) return;
            float s = (float)Size, rad = (float)_rad;
            var xf = Xf(p, now);
            var xb = xf * w.Base;   // 창 좌표 → 출력판 좌표
            // 실행 중 흐림: 0.3초 넘게 걸릴 때만, 3초까지만 (오래 걸리는 동작 때문에 버튼이 반투명으로 남지 않게)
            bool dimBusy = Busy && now - BusyAt > 300 && now - BusyAt < 3000;
            float op = (_off ? 0.32f : dimBusy ? 0.75f : 1) * Opacity * extraOpacity * CarryHide;
            if (op <= 0.001f) return;
            var rect = new RectF(0, 0, s, s);
            var rr = new RoundedRectangle(rect, rad, rad);

            bool lqs = _lqShReady && _lqSh?.Bmp != null;
            if (lqs)   // 리퀴드 셰이더 그림 (그림자 포함이라 키 밑 그림자는 안 그림)
            {
                ctx.Transform = xb;
                if (!w.BuildingOverlay) ctx.DrawBitmap(_lqSh.Bmp, new RectF(-_lqPadDip, -_lqPadDip, _lqDip, _lqDip), op, Vortice.Direct2D1.InterpolationMode.Linear, null, null);
            }
            // 그림자 (키 밑)
            else if (_shadowBmp != null && _amb)
            {
                // 앰비언트: 흰 그림자 모양을 지금 장면의 그림 색으로 칠함 (움직이는 그림이면 빛도 따라 바뀜)
                var c = _ambBase;
                if (Icons.AvgColor(CurFrame(_mainImg)) is { } av) c = new Color4((float)av.r, (float)av.g, (float)av.b, 1);
                var gl = Icons.Glow(c.R, c.G, c.B);
                c = new Color4((float)gl.r, (float)gl.g, (float)gl.b, 1);
                ctx.Transform = Matrix3x2.CreateTranslation(-_shadowPad, -_shadowPad) * xb;
                var am = ctx.AntialiasMode; ctx.AntialiasMode = AntialiasMode.Aliased;
                var sb = w.Solid(c); sb.Opacity = op;
                ctx.FillOpacityMask(_shadowBmp, sb, new RectF(0, 0, s + _shadowPad * 2, s + _shadowPad * 2), null);
                ctx.AntialiasMode = am;
            }
            else if (_shadowBmp != null)
            {
                ctx.Transform = Matrix3x2.CreateTranslation(-_shadowPad, -_shadowPad) * xb;
                ctx.DrawBitmap(_shadowBmp, new RectF(0, 0, s + _shadowPad * 2, s + _shadowPad * 2), op, Vortice.Direct2D1.InterpolationMode.Linear, null, null);
            }
            if (lqs && w.DrawOverlay(this, p)) return;
            // 토널: 누르면 모서리가 잠깐 더 둥글어짐 (스프링처럼 넘쳤다 돌아옴)
            ID2D1Geometry morph = null;
            double pe = (now - _pressAt) / 420;
            if (_tonal && pe >= 0 && pe < 1)
            {
                float mr = (float)(rad + (s * 0.32 - rad) * Math.Sin(Math.PI * Math.Min(1, pe * 1.15)) * (1 - pe * 0.4));
                mr = Math.Clamp(mr, 0, s / 2);
                morph = Gpu.D2F.CreateRoundedRectangleGeometry(new RoundedRectangle(new RectF(0, 0, s, s), mr, mr));
                rr = new RoundedRectangle(rect, mr, mr);
            }
            ctx.Transform = xb;
            ctx.PushLayer(new LayerParameters1
            {
                ContentBounds = new Vortice.RawRectF(-1, -1, s + 1, s + 1), GeometricMask = morph ?? _clip, MaskAntialiasMode = AntialiasMode.PerPrimitive,
                MaskTransform = Matrix3x2.Identity, Opacity = op, LayerOptions = LayerOptions1.None,
            }, null);

            // 흐린 배경 / 굴절
            if (lqs) { }
            else if ((_blur > 0 || _liquid) && bg.Src != null)
            {
                if (_liquid && _lgReady && _lgBmp != null)
                    ctx.DrawBitmap(_lgBmp, rect, (float)_blurOp, Vortice.Direct2D1.InterpolationMode.Linear, null, null);
                else if (_liquid)   // 흐린 배경을 처음 만드는 아주 잠깐: 투명하게 비치지 않게 버튼 색을 진하게
                    ctx.FillRectangle(rect, w.Solid(new Color4(_bgCol.R, _bgCol.G, _bgCol.B, (float)(Math.Max(_bgCol.A, 0.7f) * _ko))));
                else if (!_liquid)
                {
                    var bl = w.BlurOf(bg.Src, (int)_blur, bg.Fit);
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
            // 리퀴드 그림 버튼은 색을 덧칠하지 않음 (가장자리에 주변 배경이 그대로 휘어 보이게)
            if (lqs) { }
            else
            {
                if (!_transparent && !(_liquid && _cover && bg.Src != null)) { var b = w.Solid(_bgCol); b.Opacity = (float)_ko; ctx.FillRectangle(rect, b); }
                if (_liquid && !_cover) ctx.FillRectangle(rect, w.Solid(Gpu.W(.05 * _ko)));
            }
            if (_frost) DrawNoise(w, ctx, s);
            bool up = _cover;
            if (!lqs && (!up || _neon)) DrawBox(ctx, _fxLayer, rr, now);
            if (!lqs && !up) { DrawBox(ctx, _fxTop, rr, now); DrawBox(ctx, _inner, rr, now); }
            if (_fillH > 0) ctx.FillRectangle(new RectF(0, (float)(s - _fillH), s, (float)_fillH), w.Solid(_fillCol));
            if (_shadeH >= 0)
            {
                if (_shadeH > 0) ctx.FillRectangle(new RectF(0, 0, s, (float)_shadeH), w.Solid(new Color4(0, 0, 0, 0.5f)));
                if (_shadeH > 0.5 && _shadeH < s - 0.5) ctx.FillRectangle(new RectF(0, (float)_shadeH, s, 1.5f), w.Solid(new Color4(1, 1, 1, 0.4f)));
            }
            foreach (var c in _content) DrawContent(w, ctx, c, xb, now);
            ctx.Transform = xb;
            if (!lqs && up) { if (!_neon) DrawBox(ctx, _fxLayer, rr, now); DrawBox(ctx, _fxTop, rr, now); DrawBox(ctx, _inner, rr, now); }
            if (!lqs) DrawFx37(w, ctx, s, rr, xb, now);
            if (_finish.alpha > 0 && _lightAt is { } pointer && _ko > 0)
                DrawReflection(ctx, rr, s, pointer);
            if (_runDot) ctx.FillEllipse(new Ellipse(new Vector2(s - s * 0.08f - 3.5f, s * 0.08f + 3.5f), 3.5f, 3.5f), w.Solid(Gpu.C("#3fbf6a")));
            DrawBox(ctx, _edge, rr, now);
            if (_shade is { } sh) ctx.FillRectangle(rect, w.Solid(sh));
            if (_hasStatusRing)
            {
                var cb = _statusRingColor;
                for (int i = 0; i < 4; i++)
                {
                    float ins = 1.25f + i * 2.2f; var gb = w.Solid(new Color4(cb.R, cb.G, cb.B, i == 0 ? 1f : 0.32f / i));
                    ctx.DrawRoundedRectangle(new RoundedRectangle(new RectF(ins, ins, s - ins * 2, s - ins * 2), Math.Max(0, rad - ins), Math.Max(0, rad - ins)), gb, i == 0 ? 2.5f : 2.2f);
                }
            }
            double ro = _ring.Get(now);
            if (ro > 0.001)
            {
                var rb = w.Solid(_ringCol); rb.Opacity = (float)ro;
                ctx.DrawRoundedRectangle(new RoundedRectangle(new RectF(1, 1, s - 2, s - 2), Math.Max(0, rad - 1), Math.Max(0, rad - 1)), rb, 2);
            }
            ctx.PopLayer();
            morph?.Dispose();
            ctx.Transform = w.Base;
        }

        /// 37번 효과의 움직이는 부분: 리퀴드 가장자리 굴절·빛 반사, 리빌 빛, 토널 물결
        void DrawFx37(DeckForm w, ID2D1DeviceContext ctx, float s, RoundedRectangle rr, Matrix3x2 xb, double now)
        {
            if (_liquid)
            {
                // 버튼 속 그림의 굴절은 Prepare(RenderLiquidImg)에서, 흐린 배경의 굴절은 RenderLiquid에서
                // 여기는 테두리 빛: 그림 색을 띠고(움직이는 그림이면 같이 바뀜) 더해서 밝게
                ctx.Transform = xb;
                var tint = new Color4(.92f, .92f, .92f, 1);
                if (_cover && _mainImg != null && Icons.AvgColor(CurFrame(_mainImg)) is { } av)
                    tint = new Color4((float)Math.Min(1, av.r * .825 + .53), (float)Math.Min(1, av.g * .825 + .53), (float)Math.Min(1, av.b * .825 + .53), 1);
                int rp = (int)Math.Round(Math.Clamp(_rad / Size * 100, 0, 50));
                var light = LqMasks(ctx, rp).light;
                var am = ctx.AntialiasMode; var pb = ctx.PrimitiveBlend;
                ctx.AntialiasMode = AntialiasMode.Aliased; ctx.PrimitiveBlend = PrimitiveBlend.Add;
                var lb = w.Solid(tint); lb.Opacity = (float)_ko;
                ctx.FillOpacityMask(light, lb, new RectF(0, 0, s, s), null);
                ctx.PrimitiveBlend = pb; ctx.AntialiasMode = am;
            }
            else if (_reveal && _lightAt is { } at)
            {
                ctx.Transform = xb;
                if (_glowFill != null) { _glowFill.Center = at * s; ctx.FillRoundedRectangle(rr, _glowFill); }
                if (_spec != null) { _spec.Center = at * s; ctx.DrawRoundedRectangle(Inset(rr, .75f), _spec, 1.5f); }
            }
            if (_tonal)
            {
                double e = (now - _pressAt) / 600;
                if (e >= 0 && e < 1)
                {
                    ctx.Transform = xb;
                    var rb = w.Solid(Gpu.W(.25 * (1 - e)));
                    ctx.FillEllipse(new Ellipse(_pressPt * s, (float)(s * 1.3 * e), (float)(s * 1.3 * e)), rb);
                }
            }
        }
        static RoundedRectangle Inset(RoundedRectangle r, float d) =>
            new(new RectF(r.Rect.Left + d, r.Rect.Top + d, r.Rect.Right - r.Rect.Left - d * 2, r.Rect.Bottom - r.Rect.Top - d * 2), Math.Max(0, r.RadiusX - d), Math.Max(0, r.RadiusY - d));

        void DrawReflection(ID2D1DeviceContext ctx, RoundedRectangle rr, float s, Vector2 pointer)
        {
            var f = _finish;
            if (_glowFill == null)
            {
                _glowFill = (ID2D1RadialGradientBrush)Rad(ctx, s, Vector2.Zero, Vector2.Zero, f.x, f.y, _ko,
                    (WithA(f.tint, f.alpha), 0), (WithA(f.tint, f.alpha * .36), .37f), (WithA(f.tint, 0), 1));
                _spec = SpecBrush(ctx, s, .53f, (WithA(f.tint, .68), 0), (WithA(f.tint, .18), .52f), (WithA(f.tint, 0), 1));
                _spec.Opacity = (float)_ko;
            }
            _glowFill.Center = new Vector2(.12f + pointer.X * .76f, .04f + pointer.Y * .68f) * s;
            _spec.Center = pointer * s;
            ctx.FillRoundedRectangle(rr, _glowFill);
            ctx.DrawRoundedRectangle(Inset(rr, .65f), _spec, 1.3f);
        }

        // 2% 단위로 위치를 묶어 미세한 마우스 움직임에 전체 판을 다시 그리지 않는다.
        void SetLight(Vector2? local)
        {
            if (!_reveal && _finish.alpha == 0) return;
            Vector2? v = local is { } l && Size > 0 ? new Vector2(Math.Clamp(l.X / (float)Size, 0, 1), Math.Clamp(l.Y / (float)Size, 0, 1)) : null;
            if (v is { } p) v = new Vector2(MathF.Round(p.X * 50), MathF.Round(p.Y * 50)) / 50;
            if (v == _lightAt) return;
            _lightAt = v; _w.Invalidate2();
        }
        /// 누름 표시 (토널 물결·모서리)
        void NotePress(Vector2 local)
        {
            if (!_tonal || Size <= 0) return;
            _pressAt = DeckForm.Now; _pressPt = new Vector2((float)(local.X / Size), (float)(local.Y / Size));
            DeckForm.AnimUntil(_pressAt + 620);
            _w.Invalidate2();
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
                    if (_lqShReady && _lqSh?.Bmp != null && ReferenceEquals(i, _mainImg) && _cover) break;
                    var bmp = Gpu.Bmp(ctx, src);
                    if (bmp == null) return;   // 리퀴드 셰이더 그림에 이미 들어 있음
                    if (_lqImgReady && _lqImg != null && ReferenceEquals(i, _mainImg))   // 리퀴드: 가장자리가 휜 그림 (가운데는 그대로)
                    {
                        ctx.Transform = xf;
                        ctx.DrawBitmap(_lqImg, new RectF(0, 0, (float)Size, (float)Size), i.Opacity, Vortice.Direct2D1.InterpolationMode.Linear, null, null);
                        break;
                    }
                    ctx.Transform = i.Xf * xf;
                    var ps = bmp.PixelSize;
                    RectF? sr = i.SrcRel is { } r ? new RectF(r.X * ps.Width, r.Y * ps.Height, r.Width * ps.Width, r.Height * ps.Height) : null;
                    ctx.DrawBitmap(bmp, i.Dest, i.Opacity, w.IsFlipping ? Vortice.Direct2D1.InterpolationMode.Linear : HQ, sr, null);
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
                    if (t.Shadow is { } sc)
                    {
                        // 얇은 테두리: 네 방향으로 살짝 밀어 그림 (글자 크기 그대로, 비용 작음)
                        var sb = w.Solid(sc); sb.Opacity = t.Opacity;
                        foreach (var o in OutlineOffs) ctx.DrawTextLayout(t.At + o, t.Layout, sb, DrawTextOptions.None);
                    }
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
