using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Vortice.Direct2D1;
using Vortice.DirectWrite;
using Vortice.DXGI;
using Vortice.Mathematics;
using WMI = System.Windows.Media.Imaging;

namespace MyDeck
{
    /// 움직이는 값 하나 (from → to, 시간·부드럽게)
    sealed class AnimVal
    {
        double _from, _to, _t0, _dur;
        Func<double, double> _ease;
        public AnimVal(double v) { _from = _to = v; }
        public double Target => _to;
        public double Get(double now)
        {
            if (_dur <= 0) return _to;
            double t = (now - _t0) / _dur;
            if (t >= 1) { _dur = 0; return _to; }
            if (t <= 0) return _from;
            return _from + (_to - _from) * (_ease?.Invoke(t) ?? t);
        }
        public void To(double v, double ms, Func<double, double> ease = null)
        {
            double now = DeckForm.Now;
            _from = Get(now); _to = v; _t0 = now; _dur = ms; _ease = ease ?? Ease.QuadOut;
            if (ms <= 0) { _from = v; _dur = 0; }
            DeckForm.AnimUntil(now + ms);
        }
        public void Set(double v) { _from = _to = v; _dur = 0; }
        public bool Moving(double now) => _dur > 0 && now - _t0 < _dur;
    }

    static class Ease
    {
        public static double QuadOut(double t) => 1 - (1 - t) * (1 - t);
        public static double CubicOut(double t) { var u = 1 - t; return 1 - u * u * u; }
        public static double SineInOut(double t) => -(Math.Cos(Math.PI * t) - 1) / 2;
    }

    sealed partial class DeckForm
    {
        // ---------- 움직임 ----------
        static double _animUntil;
        internal static void AnimUntil(double t) { if (t + 30 > _animUntil) _animUntil = t + 30; }
        readonly List<(double at, Action run)> _done = new();
        /// ms 뒤에 한 번 (애니메이션이 끝났을 때 할 일)
        void After(double ms, Action run) { _done.Add((Now + ms, run)); AnimUntil(Now + ms); }
        void RunDone(double now)
        {
            if (_done.Count == 0) return;
            var due = _done.Where(d => d.at <= now).ToList();
            if (due.Count == 0) return;
            _done.RemoveAll(d => d.at <= now);
            foreach (var d in due) try { d.run(); } catch (Exception e) { Log.Write("버튼판 오류: " + e); }
        }
        bool AnimActive(double now) => now < _animUntil || _dwellKind != null || ToastOpacity(now) > 0 || (_shineVisible && ShinePhase(now));
        bool HasAnim(double now) => AnimActive(now) || _done.Count > 0;
        bool _shineVisible;
        static bool ShinePhase(double now) { double t = now / 1000 % 4.5; return t >= 2.3 && t <= 3.9; }

        // ---------- 흐린 배경 (배경 그림·크기·흐림 정도별로 한 번) ----------
        readonly Dictionary<(WMI.BitmapSource, int, int, int), (WMI.BitmapSource bs, ID2D1Bitmap1 bmp)> _blurCache = new();
        readonly HashSet<(WMI.BitmapSource, int, int, int)> _blurPending = new();
        internal (WMI.BitmapSource bs, ID2D1Bitmap1 bmp)? BlurOf(WMI.BitmapSource bg, int blur)
        {
            if (bg == null || _area.Width < 4 || _area.Height < 4) return null;
            const int RefW = 1600;
            int h = (int)Math.Max(8, Math.Round(RefW * _area.Height / _area.Width / 8) * 8);
            var ck = (bg, RefW, h, blur);
            if (_blurCache.TryGetValue(ck, out var hit)) return hit;
            if (!_blurPending.Add(ck)) return null;
            DeckWindow.BgWork(() =>
            {
                var bmp = DeckWindow.MakeBlur(bg, new System.Windows.Size(RefW, h), blur);
                _disp.BeginInvoke(new Action(() =>
                {
                    _blurPending.Remove(ck);
                    if (bmp == null || IsDisposed) return;
                    if (_blurCache.Count > 24) _blurCache.Clear();
                    _blurCache[ck] = (bmp, Gpu.Bmp(_ctx, bmp));
                    Invalidate2();
                }));
            });
            return null;
        }
        internal bool BlurBusy => _blurPending.Count > 0;

        /// 지금 장과 옆 장(이전·다음) 배경의 흐린 그림을 미리 만들어 둠 → 넘기는 순간 유리·흐림이 바로 붙음
        void PrewarmBlur()
        {
            if (_cfg == null || IsDisposed) return;
            var levels = _slots.OfType<KeyItem>().Select(k => k.BlurNeed).Where(b => b > 0).Distinct().ToList();
            if (levels.Count == 0) return;
            var srcs = new List<WMI.BitmapSource> { _bgSrc };
            if (!BgFixed && !InFolder)
            {
                var pages = Profile(_cfg)?.Objs("pages").ToList();
                if (pages != null && pages.Count > 1)
                    foreach (var i in new[] { (_pageIdx + pages.Count - 1) % pages.Count, (_pageIdx + 1) % pages.Count })
                        srcs.Add(BgSource(pages[i].Str("background")));
            }
            foreach (var s in srcs.Where(x => x != null).Distinct())
            {
                Gpu.Bmp(_ctx, s);   // 배경 그림도 그래픽카드에 미리 올려 둠
                foreach (var b in levels) BlurOf(s, b);
            }
        }
        void PrewarmSoon() => _disp.BeginInvoke(new Action(() => { PrewarmBlur(); PrewarmPages(); }), System.Windows.Threading.DispatcherPriority.ApplicationIdle);

        ID2D1SolidColorBrush _solid;
        internal ID2D1SolidColorBrush Solid(Color4 c) { _solid ??= _ctx.CreateSolidColorBrush(c); _solid.Color = c; _solid.Opacity = 1; return _solid; }

        /// 한 장(페이지)의 배경 그림과 그 그림이 깔린 자리
        internal struct BgRef { public WMI.BitmapSource Src; public RectF Rect; public float Opacity; }

        // ---------- 그리기 ----------
        void Render()
        {
            if (_ctx == null || _target == null || IsDisposed) return;
            if (WindowState == System.Windows.Forms.FormWindowState.Minimized) return;
            double now = Now;
            _dirty = false;
            _nextGifAt = double.MaxValue;
            float sc = Scale;
            Layout();
            BuildBar();
            float W = Wd, H = Hd;

            // 그릴 칸 목록 (지금 장 + 넘기는 중이면 옆 장들)
            var list = new List<(Slot s, Vector2 p, BgRef bg)>();
            float flipX = (float)_flipX.Get(now), swX = _swTr != null ? (float)_swTr.Get(now) : 0;
            var bgMain = new BgRef { Src = _bgSrc, Rect = _area, Opacity = (float)Op("bg") };
            bool bgMoves = !BgFixed;
            var mainBg = bgMain;
            if (_swiping || _swSettling) { if (bgMoves) mainBg.Rect = Off(_area, swX); }
            foreach (var s in _slots)
            {
                var p = CellPos(s.Index) + new Vector2(flipX + swX, 0);
                list.Add((s, p, mainBg));
            }
            var pre = new List<(PageView v, BgRef bg, float dx)>();
            foreach (var v in _swPreviews)
            {
                float dx = v.Dx + swX;
                var b = bgMoves ? new BgRef { Src = v.Bg, Rect = Off(_area, dx), Opacity = (float)Op("bg") } : bgMain;
                pre.Add((v, b, dx));
                foreach (var s in v.Slots) list.Add((s, CellPos(s.Index) + new Vector2(dx, 0), b));
            }
            _shineVisible = false;
            foreach (var (s, p, bg) in list) if (s is KeyItem k) { k.Prepare(_ctx, p, bg, now); _shineVisible |= k.Shine; }
            var ghost = _carry?.Ghost;
            if (ghost != null) ghost.Prepare(_ctx, GhostPos(), bgMain, now);

            _ctx.SetDpi(96 * sc, 96 * sc);
            _ctx.BeginDraw();
            _ctx.Transform = Matrix3x2.Identity;
            _ctx.Clear(CBg);
            // 출력판은 위 막대 아래부터 → 창 좌표를 그만큼 올려서 그림 (위 막대는 따로 그림)
            Base = Matrix3x2.CreateTranslation(0, -OffY);
            _ctx.Transform = Base;

            // 버튼판
            _ctx.PushAxisAlignedClip(_area, AntialiasMode.Aliased);
            if (bgMoves && (_swiping || _swSettling))
            {
                DrawBg(mainBg);
                foreach (var (v, b, dx) in pre) DrawBg(b);
            }
            else DrawBg(bgMain);
            // 옮기는 중인 키는 맨 위에
            foreach (var (s, p, bg) in list.OrderBy(x => x.s.Z)) s.Draw(this, _ctx, p, bg, now);
            if (ghost != null) ghost.Draw(this, _ctx, GhostPos(), bgMain, now, 0.92f);
            DrawDwell(now);
            DrawToast(now);
            _ctx.PopAxisAlignedClip();

            // 창 테두리 (아랫부분)
            _ctx.Transform = Base;
            _ctx.DrawRoundedRectangle(new RoundedRectangle(new RectF(Border / 2, Border / 2, W - Border, H - Border), Corner - Border / 2, Corner - Border / 2), Solid(_frameColor), Border);

            var r = _ctx.EndDraw();
            if (r.Failure) { Log.Write("그리기 실패 " + r); return; }
            double tp = Now;
            _swap.Present(1, PresentFlags.None);
            Paced(tp);
        }

        // ---------- 장면 간격 ----------
        // 그래픽 드라이버가 '뒤에 있는 프로그램'의 장면 수를 묶어 두면(예: 초당 20장) 보여주기(Present)가
        // 다음 차례까지 CPU를 돌리며 기다림. 버튼판은 포커스를 안 가져가서 늘 '뒤'로 취급됨 →
        // 묶인 간격을 재 두고 그만큼 기다렸다 그리면 기다림이 없어짐 (가끔 간격을 줄여 풀렸는지 확인)
        double _lastPresent, _minGap, _gapProbeAt;
        void Paced(double t0)
        {
            double t1 = Now, took = t1 - t0;
            if (took > 20)   // 화면 맞추기 대기(한 장면 ≤16ms)는 묶임으로 치지 않음
            {
                double period = t1 - _lastPresent;
                if (_lastPresent > 0 && period < 250 && period > _minGap) { _minGap = period; _gapProbeAt = t1; }
            }
            // 묶임이 풀렸는지 자주 확인: 1초마다 절반으로, 한동안 안 그렸으면 처음부터 다시 잼 (묶여 있으면 한두 장면 만에 다시 알아챔)
            else if (_minGap > 0 && t1 - _gapProbeAt > 1000) { _minGap = t1 - _gapProbeAt > 3000 || _minGap * 0.5 < 10 ? 0 : _minGap * 0.5; _gapProbeAt = t1; }
            _lastPresent = t1;
        }
        bool TooSoon(double now) => _minGap > 0 && now - _lastPresent < _minGap - 6;   // 틱이 15ms 단위라 조금 일찍 (기다림은 몇 ms뿐)

        static RectF Off(RectF r, float dx) => new(r.X + dx, r.Y, r.Width, r.Height);

        void DrawBg(BgRef b)
        {
            if (b.Src == null || b.Opacity <= 0) return;
            var bmp = Gpu.Bmp(_ctx, b.Src);
            if (bmp == null) return;
            var ps = bmp.PixelSize;
            float s = Math.Max(b.Rect.Width / ps.Width, b.Rect.Height / ps.Height);
            float dw = ps.Width * s, dh = ps.Height * s;
            var dst = new RectF(b.Rect.X + (b.Rect.Width - dw) / 2, b.Rect.Y + (b.Rect.Height - dh) / 2, dw, dh);
            _ctx.PushAxisAlignedClip(b.Rect, AntialiasMode.Aliased);
            _ctx.DrawBitmap(bmp, dst, b.Opacity, Vortice.Direct2D1.InterpolationMode.Linear, null, null);
            _ctx.PopAxisAlignedClip();
        }

        void DrawBar(ID2D1RenderTarget rt, ID2D1SolidColorBrush br)
        {
            var fmtN = Gpu.Fmt(UiFont, 12, 400);
            var fmtS = Gpu.Fmt(UiFont, 12, 600);
            ID2D1SolidColorBrush B(Color4 c) { br.Color = c; br.Opacity = 1; return br; }
            foreach (var it in _barItems)
            {
                if (it.Tool)
                {
                    if (it == _barHover) rt.FillRoundedRectangle(new RoundedRectangle(it.R, 4, 4), B(Gpu.C("#222222")));
                    var geo = Gpu.Icon(it.Icon);
                    if (geo == null) continue;
                    var old = rt.Transform;
                    rt.Transform = Matrix3x2.CreateScale(14f / 24f) * Matrix3x2.CreateTranslation(it.R.X + (it.R.Width - 14) / 2, it.R.Y + (it.R.Height - 14) / 2);
                    rt.DrawGeometry(geo, B(it.IconColor), 2.2f, Gpu.RoundStroke);
                    rt.Transform = old;
                    continue;
                }
                using var l = Gpu.DW.CreateTextLayout(it.Text, it.Strong ? fmtS : fmtN, 10000, 100);
                var m = l.Metrics;
                rt.DrawTextLayout(new Vector2(it.R.X + 6, it.R.Y + (BarH - m.Height) / 2), l, B(it.Strong ? CText : CDim));
            }
        }

        void DrawToast(double now)
        {
            double o = ToastOpacity(now);
            if (o <= 0 || string.IsNullOrEmpty(_toastMsg)) return;
            var f = Gpu.Fmt(UiFont, 12, 400);
            using var l = Gpu.DW.CreateTextLayout(_toastMsg, f, Math.Max(20, _area.Width - 42), 100);
            var m = l.Metrics;
            float w = m.Width + 22, h = m.Height + 12;
            var r = new RectF(_area.X + (_area.Width - w) / 2, _area.Y + _area.Height - 10 - h, w, h);
            var rr = new RoundedRectangle(r, 4, 4);
            var b = Solid(Gpu.C("#202020")); b.Opacity = (float)o;
            _ctx.FillRoundedRectangle(rr, b);
            var bb = Solid(_toastErr ? CErr : CLine); bb.Opacity = (float)o;
            _ctx.DrawRoundedRectangle(new RoundedRectangle(new RectF(r.X + .5f, r.Y + .5f, w - 1, h - 1), 3.5f, 3.5f), bb, 1);
            var tb = Solid(CText); tb.Opacity = (float)o;
            _ctx.DrawTextLayout(new Vector2(r.X + 11, r.Y + 6), l, tb);
        }
    }
}
