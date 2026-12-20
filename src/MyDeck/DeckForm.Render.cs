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
        bool AnimActive(double now) => now < _animUntil || _dwellKind != null || ToastOpacity(now) > 0;
        bool HasAnim(double now) => AnimActive(now) || _done.Count > 0;

        // ---------- 흐린 배경 (배경 그림·크기·흐림 정도별로 한 번) ----------
        readonly Dictionary<(WMI.BitmapSource, int, int, int, Vector3), (WMI.BitmapSource bs, ID2D1Bitmap1 bmp)> _blurCache = new();
        readonly HashSet<(WMI.BitmapSource, int, int, int, Vector3)> _blurPending = new();
        internal (WMI.BitmapSource bs, ID2D1Bitmap1 bmp)? BlurOf(WMI.BitmapSource bg, int blur, Vector3 fit = default)
        {
            if (bg == null || _area.Width < 4 || _area.Height < 4) return null;
            if (fit.X <= 0) fit = new Vector3(1, .5f, .5f);
            const int RefW = 1600;
            int h = (int)Math.Max(8, Math.Round(RefW * _area.Height / _area.Width / 8) * 8);
            var ck = (bg, RefW, h, blur, fit);
            if (_blurCache.TryGetValue(ck, out var hit)) return hit;
            // 창 크기가 바뀌어 새로 만드는 동안: 같은 그림·같은 흐림의 다른 크기를 늘려 씀 (없으면 null → 버튼이 순간 투명해 보였음)
            (WMI.BitmapSource bs, ID2D1Bitmap1 bmp)? near = null;
            foreach (var kv in _blurCache) if (ReferenceEquals(kv.Key.Item1, bg) && kv.Key.Item4 == blur && kv.Key.Item5 == fit) { near = kv.Value; break; }
            if (!_blurPending.Add(ck)) return near;
            DeckWindow.BgWork(() =>
            {
                var bmp = DeckWindow.MakeBlur(bg, new System.Windows.Size(RefW, h), blur, fit);
                _disp.BeginInvoke(new Action(() =>
                {
                    _blurPending.Remove(ck);
                    if (bmp == null || IsDisposed || _ctx == null) return;
                    if (_blurCache.Count > 24)   // 오래된 크기만 버림 (다 비우면 한꺼번에 다시 만드느라 버튼이 투명해짐)
                        foreach (var old in _blurCache.Keys.Where(x => x.Item3 != ck.Item3).ToList()) _blurCache.Remove(old);
                    _blurCache[ck] = (bmp, Gpu.Bmp(_ctx, bmp));
                    Invalidate2();
                }));
            });
            return near;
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
                foreach (var b in levels) BlurOf(s, b, ReferenceEquals(s, _bgSrc) ? _bgFit : default);
            }
        }
        void PrewarmSoon() => _disp.BeginInvoke(new Action(() => { PrewarmBlur(); PrewarmPages(); }), System.Windows.Threading.DispatcherPriority.ApplicationIdle);

        ID2D1SolidColorBrush _solid;
        internal ID2D1SolidColorBrush Solid(Color4 c) { _solid ??= _ctx.CreateSolidColorBrush(c); _solid.Color = c; _solid.Opacity = 1; return _solid; }

        /// 한 장(페이지)의 배경 그림과 그 그림이 깔린 자리
        internal struct BgRef
        {
            public WMI.BitmapSource Src; public RectF Rect; public float Opacity;
            public Vector3 Fit;   // 배경 위치·크기 (z 배, x·y 0~1). 0이면 기본(1배 가운데)
            public Vector3 F => Fit.X <= 0 ? new Vector3(1, .5f, .5f) : Fit;
            /// 그림(pw×ph)이 깔리는 자리: 꽉 채운 크기 × z, 남는 부분 중 x·y 자리 (웹 background-position %와 같은 뜻)
            public RectF Dst(float pw, float ph) => FitDst(Rect, pw, ph, F);
        }
        internal static RectF FitDst(RectF area, float pw, float ph, Vector3 f)
        {
            float s = Math.Max(area.Width / pw, area.Height / ph) * Math.Max(1, f.X), dw = pw * s, dh = ph * s;
            return new RectF(area.X + (area.Width - dw) * f.Y, area.Y + (area.Height - dh) * f.Z, dw, dh);
        }
        /// 배경 위치·크기 (웹 편집 화면 '배경 위치·크기'에서 저장: bgZoom 100~300, bgX·bgY 0~100)
        static Vector3 FitOf(System.Text.Json.Nodes.JsonNode h) => h == null ? new Vector3(1, .5f, .5f)
            : new Vector3((float)Math.Clamp(h.Num("bgZoom", 100), 100, 300) / 100f, (float)Math.Clamp(h.Num("bgX", 50), 0, 100) / 100f, (float)Math.Clamp(h.Num("bgY", 50), 0, 100) / 100f);
        Vector3 FitNow() => FitOf(BgFixed ? Profile(_cfg) : InFolder ? null : PageOf(_cfg));

        // ---------- 그리기 ----------
        readonly List<(Slot s, Vector2 p, BgRef bg)> _drawSlots = new();
        readonly List<BgRef> _drawBackgrounds = new();

        ID2D1Bitmap1 _overlay;
        readonly HashSet<KeyItem> _cached = new();
        internal bool BuildingOverlay { get; private set; }
        bool _noOverlay;
        float _overlayScale;

        void ReleaseOverlay()
        {
            _cached.Clear();
            _overlay?.Dispose();
            _overlay = null;
        }

        internal bool DrawOverlay(KeyItem key, Vector2 p)
        {
            if (BuildingOverlay || !_cached.Contains(key)) return false;
            float sc = Scale;
            float x = MathF.Floor(p.X * sc), y = MathF.Floor((p.Y - OffY) * sc);
            float right = MathF.Ceiling((p.X + (float)key.Size) * sc);
            float bottom = MathF.Ceiling((p.Y - OffY + (float)key.Size) * sc);
            var r = new RectF(x / sc, y / sc, (right - x) / sc, (bottom - y) / sc);
            _ctx.Transform = Matrix3x2.Identity;
            _ctx.DrawBitmap(_overlay, r, 1, Vortice.Direct2D1.InterpolationMode.NearestNeighbor, r, null);
            _ctx.Transform = Base;
            return true;
        }

        void CacheOverlay(double now, float sc)
        {
            if (sc != _overlayScale) { ReleaseOverlay(); _overlayScale = sc; }
            if (_noOverlay || _cached.Count > 0 || (long)_bufW * _bufH > 8388608) return;
            foreach (var (s, p, _) in _drawSlots)
                if (s is KeyItem k && k.CanCacheOverlay(now) && k.Z == 0 && p.Y >= OffY &&
                    p.X >= 0 && (p.X + k.Size) * sc <= _bufW && (p.Y - OffY + k.Size) * sc <= _bufH)
                    _cached.Add(k);
            if (_cached.Count == 0) return;
            try
            {
                var props = new BitmapProperties1(new Vortice.DCommon.PixelFormat(Format.B8G8R8A8_UNorm,
                    Vortice.DCommon.AlphaMode.Premultiplied), 96 * sc, 96 * sc, BitmapOptions.Target);
                _overlay ??= _ctx.CreateBitmap(new SizeI(_bufW, _bufH), IntPtr.Zero, 0, props);
                _ctx.Target = _overlay;
                BuildingOverlay = true;
                _ctx.BeginDraw();
                try
                {
                    _ctx.Clear(new Color4(0f, 0f, 0f, 0f));
                    foreach (var (s, p, bg) in _drawSlots)
                        if (s is KeyItem k && _cached.Contains(k)) k.Draw(this, _ctx, p, bg, now);
                }
                finally { _ctx.EndDraw().CheckError(); }
            }
            catch (Exception ex)
            {
                _noOverlay = true;
                _cached.Clear();
                Log.Write("버튼 캐시 해제: " + ex.Message);
            }
            finally { BuildingOverlay = false; _ctx.Target = _target; }
        }

        void Render(bool idle = false)
        {
            if (_ctx == null || _target == null || IsDisposed) return;
            if (WindowState == System.Windows.Forms.FormWindowState.Minimized) return;
            double now = Now;
            _renderAt = now;
            _dirty = false;
            _nextGifAt = double.MaxValue;
            float sc = Scale;
            Layout();
            BuildBar();
            float W = Wd, H = Hd;

            // 그릴 칸 목록 (지금 장 + 넘기는 중이면 옆 장들)
            var list = _drawSlots;
            list.Clear();
            float flipX = (float)_flipX.Get(now), swX = _swTr != null ? (float)_swTr.Get(now) : 0;
            var bgMain = new BgRef { Src = _bgSrc, Rect = _area, Opacity = (float)Op("bg"), Fit = _bgFit };
            // 배경 하나로이거나 옆 장들도 같은 배경이면 배경은 제자리, 버튼만 넘어감 (같은 파일은 같은 그림 개체로 불러옴)
            bool bgMoves = !BgFixed && _swPreviews.Any(v => !ReferenceEquals(v.Bg, _bgSrc) || v.Fit != _bgFit);
            var mainBg = bgMain;
            if (_swiping || _swSettling) { if (bgMoves) mainBg.Rect = Off(_area, swX); }
            foreach (var s in _slots)
            {
                var p = CellPos(s.Index) + new Vector2(flipX + swX, 0);
                list.Add((s, p, mainBg));
            }
            var pre = _drawBackgrounds;
            pre.Clear();
            foreach (var v in _swPreviews)
            {
                float dx = v.Dx + swX;
                var b = bgMoves ? new BgRef { Src = v.Bg, Rect = Off(_area, dx), Opacity = (float)Op("bg"), Fit = v.Fit } : bgMain;
                pre.Add(b);
                foreach (var s in v.Slots) list.Add((s, CellPos(s.Index) + new Vector2(dx, 0), b));
            }
            if (!idle) _cached.Clear();
            foreach (var (s, p, bg) in list) if (s is KeyItem k && !_cached.Contains(k)) { k.Prepare(_ctx, p, bg, now); }
            var ghost = _carry?.Ghost;
            if (ghost != null) ghost.Prepare(_ctx, GhostPos(), bgMain, now);

            _ctx.SetDpi(96 * sc, 96 * sc);
            Base = Matrix3x2.CreateTranslation(0, -OffY);
            if (idle) CacheOverlay(now, sc);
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
                foreach (var b in pre) DrawBg(b);
            }
            else DrawBg(bgMain);
            if (_arrange)
            {
                foreach (var (slot, pos, _) in list)
                {
                    if (slot is not EmptySlot && slot != _arrKey) continue;
                    float side = (float)slot.Size - 4;
                    if (side <= 0) continue;
                    float radius = Math.Clamp(side * .1f, 4, 12);
                    var guide = new RoundedRectangle(new RectF(pos.X + 2, pos.Y + 2, side, side), radius, radius);
                    _ctx.FillRoundedRectangle(guide, Solid(new Color4(0f, 0f, 0f, .24f)));
                    _ctx.DrawRoundedRectangle(guide, Solid(new Color4(0f, 0f, 0f, .55f)), 3f);
                    _ctx.DrawRoundedRectangle(guide, Solid(new Color4(1f, 1f, 1f, .88f)), 1.7f, Gpu.SlotDash);
                }
            }
            // 옮기는 중인 키는 맨 위에
            if (list.Exists(static item => item.s.Z != 0))
            {
                foreach (var (s, p, bg) in list.OrderBy(x => x.s.Z)) s.Draw(this, _ctx, p, bg, now);
            }
            else foreach (var (s, p, bg) in list) s.Draw(this, _ctx, p, bg, now);
            list.Clear(); pre.Clear();
            if (ghost != null) ghost.Draw(this, _ctx, GhostPos(), bgMain, now, 0.92f);
            DrawDrop();
            DrawDwell(now);
            DrawToast(now);
            _ctx.PopAxisAlignedClip();

            // 창 테두리 (아랫부분)
            _ctx.Transform = Base;
            _ctx.DrawRoundedRectangle(new RoundedRectangle(new RectF(Border / 2, Border / 2, W - Border, H - Border), Corner - Border / 2, Corner - Border / 2), Solid(_frameColor), Border);

            var r = _ctx.EndDraw();
            if (r.Failure) { Log.Write("그리기 실패 " + r); return; }
            double tp = Now;
            // 장면 시점은 화면 시계(DwmFlush)·창 타이머가 정함. 여기서 또 화면 갱신(1)을 기다리면 한 장에 두 번 기다려
            // 초당 장면 수가 반으로 묶임 (예: 60 → 30). 플립 방식이라 0이어도 찢어지지 않음
            _swap.Present(0, PresentFlags.None);
            Paced(tp);
            NoteFps(tp, Now - tp);
            NoteMove(Now);
        }

        // 다른 모니터로 옮긴 뒤 3초 동안 장면을 따로 기록 (옮길 때 버벅이는 원인 찾기용)
        double _renderAt, _moveUntil, _moveFrom, _movePrev, _moveGap, _moveDraw; int _moveN; string _moveWhat;
        internal void WatchMove(string what) { _moveWhat = what; _moveFrom = Now; _moveUntil = _moveFrom + 3000; _moveN = 0; _movePrev = 0; _moveGap = 0; _moveDraw = 0; ResetPace(); }
        void NoteMove(double t)
        {
            if (_moveWhat == null) return;
            if (t < _moveUntil)
            {
                _moveN++; _moveDraw = Math.Max(_moveDraw, t - _renderAt);
                if (_movePrev > 0) _moveGap = Math.Max(_moveGap, t - _movePrev);
                _movePrev = t;
                return;
            }
            Log.Write($"{_moveWhat} 뒤 3초: 장면 {_moveN * 1000 / Math.Max(1, t - _moveFrom):0}/초, 가장 긴 간격 {_moveGap:0}ms, 가장 긴 그리기 {_moveDraw:0}ms, 묶임 {_minGap:0}ms");
            _moveWhat = null;
        }

        // 움직이는 동안(움짤 포함) 초당 장면 수를 가끔 기록 (버벅임 원인 찾기용, 1분에 한 번까지). 앞/뒤 = MyDeck 창이 맨 앞인지
        int _fpsN; double _fpsFrom, _fpsSlow, _fpsLogAt;
        void NoteFps(double t, double took)
        {
            if (!_clockOn && !(_animOn == true && _nextGifAt != double.MaxValue)) { _fpsN = 0; _fpsFrom = 0; _fpsSlow = 0; return; }
            if (_fpsFrom == 0) { _fpsFrom = t; _fpsN = 0; _fpsSlow = 0; return; }
            _fpsN++; _fpsSlow = Math.Max(_fpsSlow, took);
            double span = t - _fpsFrom;
            if (span < 1000) return;
            if (t - _fpsLogAt > 60000)
            {
                _fpsLogAt = t;
                GetWindowThreadProcessId(GetForegroundWindow(), out uint fgPid);
                Log.Write($"버튼판 장면 {_fpsN * 1000 / span:0}/초 ({(_clockOn ? "움직임" : "움짤")}, {(fgPid == (uint)Environment.ProcessId ? "앞" : "뒤")}, 가장 긴 보여주기 {_fpsSlow:0}ms, 묶임 {_minGap:0}ms)");
            }
            _fpsFrom = t; _fpsN = 0; _fpsSlow = 0;
        }

        // ---------- 장면 간격 ----------
        // 그래픽 드라이버가 '뒤에 있는 프로그램'의 장면 수를 묶어 두면(예: 초당 20장) 보여주기(Present)가
        // 다음 차례까지 CPU를 돌리며 기다림. 단, GIF 사이의 빈 시간은 묶임 간격으로 세지 않음.
        // 한 번 느린 건(창 옮김·다른 프로그램 순간 부하) 묶임으로 치지 않음 → 세 번 잇따라 느릴 때만
        double _lastPresent, _minGap, _gapProbeAt;
        int _slowRun;
        internal void ResetPace() { _minGap = 0; _slowRun = 0; }
        void Paced(double t0)
        {
            double t1 = Now, took = t1 - t0;
            if (took > 26)
            {
                if (++_slowRun >= 3) { _minGap = Math.Clamp(took, 26, 67); _gapProbeAt = t1; }
            }
            else
            {
                _slowRun = 0;
                if (_minGap > 0 && t1 - _gapProbeAt > 600)
                {
                    _minGap = t1 - _gapProbeAt > 1500 || _minGap * 0.5 < 12 ? 0 : _minGap * 0.5;
                    _gapProbeAt = t1;
                }
            }
            _lastPresent = t1;
        }
        bool TooSoon(double now) => _minGap > 0 && now - _lastPresent < _minGap - 4;

        static RectF Off(RectF r, float dx) => new(r.X + dx, r.Y, r.Width, r.Height);

        void DrawBg(BgRef b)
        {
            if (b.Src == null || b.Opacity <= 0) return;
            var bmp = Gpu.Bmp(_ctx, b.Src);
            if (bmp == null) return;
            var ps = bmp.PixelSize;
            var dst = b.Dst(ps.Width, ps.Height);
            _ctx.PushAxisAlignedClip(b.Rect, AntialiasMode.Aliased);
            _ctx.DrawBitmap(bmp, dst, b.Opacity, Vortice.Direct2D1.InterpolationMode.Linear, null, null);
            _ctx.PopAxisAlignedClip();
        }

        void DrawBar(ID2D1RenderTarget rt, ID2D1SolidColorBrush br)
        {
            var fmtN = Gpu.Fmt(UiFont, 12, 400);
            var fmtS = Gpu.Fmt(UiFont, 12, 600);
            var fmtA = Gpu.Fmt(UiFont, 20, 600);   // ‹ ›
            ID2D1SolidColorBrush B(Color4 c) { br.Color = c; br.Opacity = 1; return br; }
            foreach (var it in _barItems)
            {
                if (it == _barHover && it.Click != null)
                    rt.FillRoundedRectangle(new RoundedRectangle(it.R, 6, 6), B(Gpu.C("#343940")));
                using var l = Gpu.DW.CreateTextLayout(it.Text, it.Page && it.Text.Length == 1 ? fmtA : it.Strong ? fmtS : fmtN, 10000, 100);
                var m = l.Metrics;
                rt.DrawTextLayout(new Vector2(it.R.X + Math.Max(0, (it.R.Width - m.Width) / 2), it.R.Y + (BarH - m.Height) / 2), l, B(it.Text == "편집" ? CAccent : it.Strong && !it.Dim ? CText : CDim));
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
