using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using System.Windows.Threading;
using WF = System.Windows.Forms;

namespace MyDeck
{
    /// 마우스: 위 막대, 누르기, 넘기기(휠·끌기), 꾹 눌러 옮기기, 다른 장으로 들고 가기, 오른쪽 클릭 메뉴, 이미지 끌어다 놓기
    sealed partial class DeckForm
    {
        Vector2 _mouse;              // 마지막 마우스 자리 (DIP)
        KeyItem _hover;              // 커서 아래 키
        KeyItem _capKey;             // 누른 채 붙잡은 슬라이더 키
        Vector2 Dip(System.Drawing.Point p) => new(p.X / Scale, p.Y / Scale);

        /// 칸 기준 좌표 (첫 칸 왼쪽 위가 0,0)
        Vector2 GridPt(Vector2 p) => new(p.X - _area.X - _gridX, p.Y - _area.Y - _gridY);

        /// 그 자리의 칸 (칸 사이 틈이면 null)
        Slot SlotAt(Vector2 p, double fill = 1)
        {
            if (!_area.Contains(p) || _step <= 0) return null;
            var g = GridPt(p);
            if (g.X < 0 || g.Y < 0) return null;
            int col = (int)(g.X / _step), row = (int)(g.Y / _step);
            if (col >= Cols) return null;
            double lim = fill >= 1 ? _size : _step * fill;
            if (g.X - col * _step > lim || g.Y - row * _step > lim) return null;
            int i = row * Cols + col;
            return i >= 0 && i < _slots.Count ? _slots[i] : null;
        }
        int SlotIndex(int pos) => pos < 0 ? -1 : _slots.FindIndex(s => s.Pos == pos);
        Vector2 CellOffset(int a, int b) => new((float)((b % Cols - a % Cols) * _step), (float)((b / Cols - a / Cols) * _step));
        Vector2 KeyLocal(KeyItem k, Vector2 p) => p - CellPos(k.Index);

        // ---------- 위 막대 ----------
        bool _wdrag; System.Drawing.Point _wdStart; int _wl0, _wt0;
        readonly WF.ToolTip _tip = new() { ShowAlways = true, InitialDelay = 500 };
        DispatcherTimer _tipTimer;
        BarItem BarAt(Vector2 p) => p.Y < Border + BarH ? _barItems.FirstOrDefault(b => b.R.Contains(p)) : null;

        void SetBarHover(BarItem it)
        {
            if (it == _barHover) return;
            _barHover = it;
            InvalidateBar();
            _tip.Hide(this);
            _tipTimer?.Stop();
            if (it?.Tip != null)
            {
                _tipTimer ??= new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
                _tipTimer.Tick -= TipTick; _tipTimer.Tick += TipTick;
                _tipTimer.Start();
            }
            Invalidate2();
        }
        void TipTick(object s, EventArgs e)
        {
            _tipTimer.Stop();
            var it = _barHover;
            if (it?.Tip == null || !Visible) return;
            float sc = Scale;
            _tip.Show(it.Tip, this, (int)(it.R.X * sc), (int)((it.R.Bottom + 6) * sc), 4000);
        }

        // ---------- 마우스 ----------
        protected override void OnMouseDown(WF.MouseEventArgs e)
        {
            base.OnMouseDown(e);
            var p = _mouse = Dip(e.Location);
            _tip.Hide(this);
            if (e.Button != WF.MouseButtons.Left) return;
            if (p.Y < Border + BarH)
            {
                var it = BarAt(p);
                if (it?.Click != null) { _barDown = it; return; }
                _wdrag = true; _wdStart = WF.Cursor.Position; _wl0 = Left; _wt0 = Top;   // 빈 곳: 창 옮기기
                return;
            }
            if (_carry != null) return;
            if (!_swSettling && !_swiping && !_arrange) _swStart = p;
            var s = SlotAt(p);
            if (s is KeyItem k) { if (k.MouseDown(KeyLocal(k, p)) && k.Captured) _capKey = k; }
            else if (_arrange) ExitArrange();
        }

        protected override void OnMouseMove(WF.MouseEventArgs e)
        {
            base.OnMouseMove(e);
            var p = _mouse = Dip(e.Location);
            if (_wdrag)
            {
                var c = WF.Cursor.Position;
                SetWindowPos(Handle, IntPtr.Zero, _wl0 + c.X - _wdStart.X, _wt0 + c.Y - _wdStart.Y, 0, 0, SWP_NOSIZE | SWP_NOZORDER | SWP_NOACTIVATE);
                return;
            }
            SetBarHover(e.Button == WF.MouseButtons.None ? BarAt(p) : null);
            if (_carry != null) { CarryMove(p); Invalidate2(); return; }
            if (_arrKey != null) { DragMove(p); return; }
            if (SwMove(p)) return;
            if (_capKey != null && !_capKey.Captured) _capKey = null;
            if (_capKey != null) { _capKey.MouseMove(KeyLocal(_capKey, p)); return; }
            var k = SlotAt(p) as KeyItem;
            if (k != _hover)
            {
                var old = _hover; _hover = k;
                old?.MouseLeave();
                k?.MouseEnter();
            }
            _hover?.MouseMove(KeyLocal(_hover, p));
            UpdateCursor(p);
        }

        void UpdateCursor(Vector2 p)
        {
            var it = BarAt(p);
            WF.Cursor c = it?.Click != null ? WF.Cursors.Hand
                : _hover != null && !_hover.Preview ? (_hover.IsSliderKey ? WF.Cursors.SizeNS : WF.Cursors.Hand) : WF.Cursors.Default;
            if (Cursor != c) Cursor = c;
        }

        protected override void OnMouseUp(WF.MouseEventArgs e)
        {
            base.OnMouseUp(e);
            var p = _mouse = Dip(e.Location);
            if (e.Button == WF.MouseButtons.Right)
            {
                if (_carry != null || _arrKey != null || _swiping) return;
                switch (SlotAt(p))
                {
                    case KeyItem k: ShowMenu(k.Pos, k.Pos >= 0 ? k.Data : null); break;
                    case EmptySlot es: ShowMenu(es.Pos, null); break;
                }
                return;
            }
            if (e.Button != WF.MouseButtons.Left) return;
            if (_wdrag) { _wdrag = false; RememberPos(); return; }
            if (_barDown != null)
            {
                var d = _barDown; _barDown = null;
                if (BarAt(p) == d) d.Click?.Invoke();
                return;
            }
            if (_carry != null) { CarryDrop(); return; }
            if (_arrKey != null) { DragEnd(); return; }
            if (_swiping) { SwEnd(); return; }
            _swStart = null;
            var target = _capKey ?? SlotAt(p) as KeyItem;
            _capKey = null;
            target?.MouseUp();
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            if (_capKey != null || _arrKey != null || _carry != null) return;
            SetBarHover(null);
            var old = _hover; _hover = null;
            old?.MouseLeave();
        }

        protected override void OnMouseCaptureChanged(EventArgs e)
        {
            base.OnMouseCaptureChanged(e);
            // 메뉴 등으로 마우스를 뺏기면 하던 걸 마무리
            _disp.BeginInvoke(new Action(() =>
            {
                if (Capture || LeftDown) return;
                if (_carry != null) CarryDrop();
                else if (_arrKey != null) DragEnd();
                else if (_swiping) SwEnd();
                _wdrag = false;
            }));
        }

        long _wheelAt;
        protected override void OnMouseWheel(WF.MouseEventArgs e)
        {
            base.OnMouseWheel(e);
            var p = _mouse = Dip(e.Location);
            if (_arrKey != null || _carry != null)
            {
                var t = Environment.TickCount64;
                if (t - _wheelAt < 300) return;
                _wheelAt = t;
                StopDwell();
                CarryFlip(e.Delta < 0 ? 1 : -1);
                return;
            }
            if (SlotAt(p) is KeyItem k && k.Wheel(e.Delta)) return;
            if (_swiping || _swSettling) return;
            var now = Environment.TickCount64;
            if (now - _wheelAt < 250) return;
            _wheelAt = now;
            Flip(e.Delta < 0 ? 1 : -1);
        }

        // ---------- 이미지 끌어다 놓기 ----------
        static string ImageFile(WF.DragEventArgs e) =>
            e.Data?.GetData(WF.DataFormats.FileDrop) is string[] files && files.Length > 0 && Icons.IsImageFile(files[0]) ? files[0] : null;
        int DropPos(WF.DragEventArgs e) => SlotAt(Dip(PointToClient(new System.Drawing.Point(e.X, e.Y)))) is Slot s && s.Pos >= 0 ? s.Pos : -1;
        protected override void OnDragEnter(WF.DragEventArgs e) { base.OnDragEnter(e); OnDragOver(e); }
        protected override void OnDragOver(WF.DragEventArgs e)
        {
            base.OnDragOver(e);
            e.Effect = ImageFile(e) != null && DropPos(e) >= 0 ? WF.DragDropEffects.Copy : WF.DragDropEffects.None;
        }
        protected override void OnDragDrop(WF.DragEventArgs e)
        {
            base.OnDragDrop(e);
            var f = ImageFile(e); int pos = DropPos(e);
            if (f != null && pos >= 0) ImageTo(pos, f);
        }

        // ---------- 넘기기 ----------
        readonly AnimVal _flipX = new(0);
        void Flip(int d)
        {
            if (_swiping || _swSettling) return;
            if (_subPages > 1)
            {
                int k = Math.Clamp(_sub + d, 0, _subPages - 1);
                if (k == _sub) return;
                _sub = k;
            }
            else if (!InFolder && PageCount > 1)
            {
                int k = Math.Clamp(_pageIdx + d, 0, PageCount - 1);
                if (k == _pageIdx) return;
                _pageIdx = k;
                BuildItems();
                _bgSrc = BgSource(BgNow());
            }
            else return;
            Layout(force: true);
            BuildBar();
            _flipX.Set(d * Math.Max(40, _area.Width * 0.4));
            _flipX.To(0, 200, Ease.CubicOut);
            Invalidate2();
        }

        // ---------- 끌어서 넘기기 ----------
        Vector2? _swStart;
        bool _swiping, _swSettling, _swSub, _swHasPrev, _swHasNext;
        int _swCur;
        float _swDist;
        AnimVal _swTr;
        readonly List<PageView> _swPreviews = new();
        readonly List<(double x, double t)> _swHist = new();

        (int total, int cur, bool sub) PagesInfo() =>
            _subPages > 1 ? (_subPages, _sub, true) : !InFolder ? (PageCount, _pageIdx, false) : (1, 0, false);

        bool SwMove(Vector2 p)
        {
            if (_swStart == null || _swSettling || _arrKey != null) return false;
            if (!LeftDown) { if (_swiping) SwEnd(); else _swStart = null; return false; }
            float dx = p.X - _swStart.Value.X, dy = p.Y - _swStart.Value.Y;
            if (!_swiping)
            {
                if (Math.Abs(dx) < 8 && Math.Abs(dy) < 8) return false;
                var info = PagesInfo();
                if (Math.Abs(dx) < Math.Abs(dy) || info.total < 2 || _slots.OfType<KeyItem>().Any(k => k.Sliding)) { _swStart = null; return false; }
                SwBegin(info.cur, info.total, info.sub);
                _swStart = p;
                dx = 0;
            }
            if ((dx > 0 && !_swHasPrev) || (dx < 0 && !_swHasNext)) dx *= 0.3f;
            _swTr.Set(dx);
            _swHist.Add((p.X, Now));
            if (_swHist.Count > 8) _swHist.RemoveAt(0);
            Invalidate2();
            return true;
        }

        void SwBegin(int cur, int total, bool sub)
        {
            foreach (var k in _slots.OfType<KeyItem>()) k.CancelPress();
            _capKey = null;
            _swCur = cur; _swSub = sub;
            _flipX.Set(0);
            _swDist = _area.Width;
            _swTr = new AnimVal(0);
            _swHasPrev = cur > 0; _swHasNext = cur < total - 1;
            if (_swHasPrev) SwAddPreview(cur - 1, -_swDist);
            if (_swHasNext) SwAddPreview(cur + 1, _swDist);
            _swHist.Clear();
            _swiping = true;
        }

        /// i번째 장을 키로 만들어 dx만큼 옆에 둠 (누를 수는 없음)
        void SwAddPreview(int i, float dx)
        {
            int savePage = _pageIdx, saveSub = _sub, saveSubPages = _subPages;
            var saveItems = _items; var saveSig = _autoSig;
            try
            {
                if (_swSub) _sub = i;
                else { _pageIdx = i; _items = new(); BuildItems(); }
                int n = _items.Count == 0 ? 0 : _items.Max(t => t.pos) + 1;
                int k = _sub;
                var cells = DeckWindow.PageCells(n, Cols * Rows, InFolder, ref k, out var pages);
                _sub = k; _subPages = pages;
                var slots = MakeSlots(cells);
                for (int j = 0; j < slots.Count; j++) { slots[j].Index = j; slots[j].Size = _size; if (slots[j] is KeyItem ki) ki.Preview = true; }
                _swPreviews.Add(new PageView { Slots = slots, Bg = BgFixed ? null : BgSource(BgNow()), Dx = dx });
            }
            finally
            {
                _pageIdx = savePage; _sub = saveSub; _subPages = saveSubPages; _items = saveItems; _autoSig = saveSig;
            }
        }

        void SwEnd()
        {
            _swStart = null;
            if (!_swiping) return;
            _swiping = false; _swSettling = true;
            double v = 0;
            if (_swHist.Count >= 2)
            {
                var b = _swHist[^1];
                var a = _swHist.FirstOrDefault(h => b.t - h.t <= 100);
                if (b.t > a.t) v = (b.x - a.x) / (b.t - a.t);
            }
            double x = _swTr.Get(Now);
            int dir = 0;
            if ((x < -_swDist * 0.25 || v < -0.45) && _swHasNext) dir = 1;
            else if ((x > _swDist * 0.25 || v > 0.45) && _swHasPrev) dir = -1;
            _swTr.To(dir == 0 ? 0 : -dir * _swDist, 240, Ease.CubicOut);
            After(240, () => SwFinish(dir));
            Invalidate2();
        }

        void SwFinish(int dir)
        {
            if (dir != 0)
            {
                if (_swSub) _sub = _swCur + dir;
                else { _pageIdx = _swCur + dir; BuildItems(); _bgSrc = BgSource(BgNow()); }
                Layout(force: true);
                BuildBar();
            }
            foreach (var v in _swPreviews) foreach (var s in v.Slots) s.Dispose();
            _swPreviews.Clear();
            _swTr = null;
            _swSettling = false;
            Invalidate2();
        }

        // ---------- 꾹 눌러서 옮기기 ----------
        bool _arrange;
        KeyItem _arrKey;
        Vector2 _arrFrom;
        int _arrTo = -1;
        bool _arrToEmpty, _arrDropping;
        const double ArrScale = 0.9;
        internal bool Arranging => _arrange;
        internal KeyItem ArrKey => _arrKey;
        bool LayoutLocked => _dev?.Bool("layoutLocked") ?? false;

        /// 옮길 수 있는 키: 이 페이지(폴더)에 실제로 있는 키. 고정 키·뒤로/이전/다음은 안 됨
        internal bool Movable(KeyItem k)
        {
            if (k.Pos < 0 || k.Preview) return false;
            var c = Container(_cfg);
            if (InFolder && c.Str("auto") != "") return true;
            var id = k.Data.Str("id");
            if (id.StartsWith("__")) return false;
            return Model.Keys(c).Any(x => x.key.Str("id") == id);
        }
        internal bool CanArrange(KeyItem k) => !_arrange && !LayoutLocked && Movable(k);

        internal void EnterArrange()
        {
            if (_arrange) return;
            _arrange = true;
            foreach (var k in _slots.OfType<KeyItem>()) k.CancelPress();
            _capKey = null;
            BuildBar();
            ApplyWiggle();
        }
        internal void ExitArrange()
        {
            if (!_arrange) return;
            if (_carry != null) { _arrTo = -1; CarryDrop(); }
            if (_arrKey != null) DragEnd(false);
            _arrange = false;
            BuildBar();
            ApplyWiggle();
        }

        /// 옮기기 중: 모든 버튼이 조금 작아짐 (커서 아래 버튼만 원래 크기). 끝나면 원래대로
        void ApplyWiggle(KeyItem only = null)
        {
            foreach (var k in _slots.OfType<KeyItem>())
            {
                if (k == _arrKey || (only != null && k != only)) continue;
                if (_arrange) k.Scale.To(k == _hover ? 1 : ArrScale, 150);
                else { k.Scale.Set(1); k.Tx.Set(0); k.Ty.Set(0); }
            }
            Invalidate2();
        }

        internal void ArrHover(KeyItem k, bool over)
        {
            if (!_arrange || _arrKey != null || k == _arrKey) return;
            k.Scale.To(over ? 1 : ArrScale, 150);
            Invalidate2();
        }

        internal void StartDrag(KeyItem k)
        {
            _srcAuto = InFolder && Container(_cfg).Str("auto") != "";
            _arrKey = k;
            _arrTo = -1;
            _arrFrom = _mouse;
            _capKey = null;
            k.Z = 100;
            k.Scale.Set(1); k.Tx.Set(0); k.Ty.Set(0);
            k.Opacity = 0.92f;
            Invalidate2();
        }

        void DragMove(Vector2 p)
        {
            if (_arrKey == null || _arrDropping) return;
            DwellCheck(p);
            if (_arrKey == null) return;   // 넘어가면서 들고 다니기로 바뀜
            _arrKey.Tx.Set(p.X - _arrFrom.X); _arrKey.Ty.Set(p.Y - _arrFrom.Y);
            Invalidate2();
            var el = SlotAt(p);
            if (el == null) return;
            int to;
            if (el == _arrKey) to = _arrKey.Pos;
            else if (el is EmptySlot es) to = es.Pos;
            else if (el is KeyItem ok && Movable(ok)) to = ok.Pos;
            else return;
            if (to == _arrTo) return;
            _arrTo = to;
            _arrToEmpty = el is EmptySlot;
            Reflow();
        }

        /// 들고 있는 키가 들어갈 자리를 비워 주도록 사이 키들을 한 칸씩 밀어 줌
        void Reflow()
        {
            int from = _arrKey.Pos, to = _arrTo;
            foreach (var k in _slots.OfType<KeyItem>())
            {
                if (k == _arrKey) continue;
                int np = DeckWindow.NewPos(k.Pos, from, to, _arrToEmpty);
                var off = Vector2.Zero;
                if (np != k.Pos) { int a = SlotIndex(k.Pos), b = SlotIndex(np); if (a >= 0 && b >= 0) off = CellOffset(a, b); }
                k.Tx.To(off.X, 220); k.Ty.To(off.Y, 220);
            }
            Invalidate2();
        }

        void DragEnd(bool drop = true)
        {
            StopDwell();
            var k = _arrKey;
            if (k == null || _arrDropping) return;
            int from = k.Pos, to = _arrTo;
            bool toEmpty = _arrToEmpty;
            if (!drop || to < 0 || to == from)
            {
                _arrTo = -1;
                if (drop && to == from) Reflow();
                _arrKey = null;
                k.Opacity = 1; k.Z = 0;
                k.Tx.To(0, 150); k.Ty.To(0, 150);
                ApplyWiggle(k);
                return;
            }
            int ia = SlotIndex(from), ib = SlotIndex(to);
            var off = ia >= 0 && ib >= 0 ? CellOffset(ia, ib) : Vector2.Zero;
            _arrDropping = true;
            k.Scale.To(1, 150); k.Tx.To(off.X, 150); k.Ty.To(off.Y, 150);
            Invalidate2();
            After(150, () =>
            {
                _arrDropping = false;
                _arrKey = null;
                _arrTo = -1;
                try
                {
                    var mid = k.Data.Str("id");
                    Store.I.Mutate(cfg => ReorderIn(Container(cfg), from, to, toEmpty, mid));
                }
                catch (Exception e) { Toast(e.Message, true); k.Opacity = 1; k.Z = 0; ApplyWiggle(); }
            });
        }

        // ---------- 들고 다른 페이지·폴더로 ----------
        sealed class Carry { public int Page; public List<string> Folders; public int From; public string Id; public KeyItem Ghost; public Vector2 Grab; }
        Carry _carry;
        bool _srcAuto;
        DispatcherTimer _dwellTimer;
        string _dwellKind;
        Action _dwellRun;
        KeyItem _dwellNav;
        double _dwellAt;

        void InitDwell()
        {
            _dwellTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(600) };
            _dwellTimer.Tick += (s, e) =>
            {
                _dwellTimer.Stop();
                var run = _dwellRun; var kind = _dwellKind;
                _dwellKind = null; _dwellRun = null; _dwellNav = null;
                run?.Invoke();
                Invalidate2();
                if ((kind == "L" || kind == "R") && (_carry != null || _arrKey != null)) DwellCheck(_mouse);   // 끝에 계속 대고 있으면 또 넘어감
            };
        }

        bool SameCtx(Carry c) => c.Page == _pageIdx && c.Folders.SequenceEqual(_folders);
        Vector2 GhostPos() => _mouse - _carry.Grab;

        JsonObject ContainerAt(JsonObject cfg, int page, List<string> folders)
        {
            var pages = Profile(cfg)?.Objs("pages").ToList();
            if (pages == null || page < 0 || page >= pages.Count) return null;
            JsonObject c = pages[page];
            foreach (var fid in folders)
            {
                var next = Model.Keys(c).Select(x => x.key).FirstOrDefault(k => k.Str("id") == fid);
                if (next == null) return null;
                c = next;
            }
            return c;
        }

        /// 끄는 중이던 키를 그림(같은 모양의 키)으로 바꿔 들기
        void BeginCarry()
        {
            if (_carry != null) return;
            var k = _arrKey;
            if (k == null) return;
            var at = CellPos(k.Index) + new Vector2((float)k.Tx.Get(Now), (float)k.Ty.Get(Now));
            var ghost = new KeyItem(this, k.Data, k.Pos) { Index = k.Index, Size = k.Size, Preview = true };
            _carry = new Carry { Page = _pageIdx, Folders = _folders.ToList(), From = k.Pos, Id = k.Data.Str("id"), Ghost = ghost, Grab = _mouse - at };
            k.Opacity = 1; k.Z = 0; k.Tx.Set(0); k.Ty.Set(0);
            _arrKey = null;
            _arrTo = -1;
            HideCarrySource();
            Invalidate2();
        }

        void CarryFlip(int d)
        {
            if (_arrKey == null && _carry == null) return;
            int p0 = _pageIdx, s0 = _sub;
            if (_srcAuto && !(_subPages > 1)) return;
            BeginCarry();
            Flip(d);
            if (p0 != _pageIdx || s0 != _sub) AfterCarryNav();
        }
        void CarryBack()
        {
            if (_srcAuto || !InFolder) return;
            BeginCarry();
            _folders.RemoveAt(_folders.Count - 1); _sub = 0;
            Rebuild();
            AfterCarryNav();
        }
        void AfterCarryNav() { _arrTo = -1; HideCarrySource(); }

        /// 원래 자리(같은 화면으로 돌아왔을 때)의 키는 안 보이게
        void HideCarrySource()
        {
            if (_carry == null || !SameCtx(_carry)) return;
            foreach (var k in _slots.OfType<KeyItem>()) if (k.Pos == _carry.From && k.Data.Str("id") == _carry.Id) k.CarryHide = 0;
        }

        KeyItem NavAt(Vector2 p) => SlotAt(p) is KeyItem k && k.Pos < 0 ? k : null;

        /// 끝·뒤로·이전·다음 위에 잠깐 대고 있는지
        void DwellCheck(Vector2 p)
        {
            string kind = null; Action run = null; var nav = NavAt(p);
            if (nav != null)
            {
                var id = nav.Data.Str("id");
                if (id == "__back" && !_srcAuto) { kind = "back"; run = CarryBack; }
                else if (id == "__next") { kind = "next"; run = () => CarryFlip(1); }
                else if (id == "__prev") { kind = "prev"; run = () => CarryFlip(-1); }
                else nav = null;
            }
            float W = _area.Width, edge = Math.Clamp(W * 0.07f, 14, 36), ax = p.X - _area.X;
            if (kind == null && ax < edge) { kind = "L"; run = () => CarryFlip(-1); }
            else if (kind == null && ax > W - edge) { kind = "R"; run = () => CarryFlip(1); }
            if (kind == _dwellKind) return;
            _dwellTimer.Stop();
            _dwellKind = kind; _dwellRun = run; _dwellNav = nav; _dwellAt = Now;
            if (kind != null) _dwellTimer.Start();
            Invalidate2();
        }
        void StopDwell() { _dwellTimer?.Stop(); _dwellKind = null; _dwellRun = null; _dwellNav = null; Invalidate2(); }

        /// 넘어가기 표시: 끝이면 세로 막대, 뒤로·이전·다음이면 그 칸 둘레 (깜빡임)
        void DrawDwell(double now)
        {
            if (_dwellKind == null) return;
            double t = (now - _dwellAt) / 300 % 2;
            double o = t < 1 ? 0.35 + 0.65 * t : 1 - 0.65 * (t - 1);
            var b = Solid(CAccent); b.Opacity = (float)o;
            _ctx.Transform = Base;
            if (_dwellKind is "L" or "R")
                _ctx.FillRectangle(new RectF(_dwellKind == "L" ? _area.X : _area.Right - 4, _area.Y, 4, _area.Height), b);
            else if (_dwellNav != null)
            {
                var p = CellPos(_dwellNav.Index);
                float s = (float)_size;
                _ctx.DrawRoundedRectangle(new Vortice.Direct2D1.RoundedRectangle(new RectF(p.X - 2, p.Y - 2, s + 4, s + 4), 5, 5), b, 2);
            }
        }

        /// 다른 화면에 놓을 때: 놓은 칸부터 다음 빈 칸까지 한 칸씩 밀림 (빈 칸이 없으면 null → 맞바꿈)
        List<int> Chain(int to)
        {
            var ps = _slots.Select(s => s.Pos).Where(p => p >= 0).OrderBy(p => p).ToList();
            int i = ps.IndexOf(to);
            if (i < 0) return null;
            for (int j = i + 1; j < ps.Count; j++) if (_slots[SlotIndex(ps[j])] is EmptySlot) return ps.GetRange(i, j - i + 1);
            return null;
        }

        void CarryMove(Vector2 p)
        {
            DwellCheck(p);
            if (_carry == null) return;
            var el = SlotAt(p, 0.9);
            if (el == null) return;
            bool same = SameCtx(_carry);
            int to; bool empty;
            if (el is EmptySlot es) { to = es.Pos; empty = true; }
            else if (el is KeyItem k && k.Pos >= 0 && same && k.Data.Str("id") == _carry.Id) { to = k.Pos; empty = false; }
            else if (el is KeyItem k2 && k2.Pos >= 0 && Movable(k2)) { to = k2.Pos; empty = false; }
            else return;
            if (to == _arrTo) return;
            _arrTo = to; _arrToEmpty = empty;
            CarryReflow();
        }

        void CarryReflow()
        {
            bool same = SameCtx(_carry);
            int from = _carry.From, to = _arrTo;
            var ch = same || to < 0 || _arrToEmpty ? null : Chain(to);
            foreach (var k in _slots.OfType<KeyItem>())
            {
                if (k.Pos < 0 || (same && k.Pos == from)) continue;
                int np = k.Pos;
                if (to >= 0 && !_arrToEmpty)
                {
                    if (same) np = DeckWindow.NewPos(k.Pos, from, to, false);
                    else if (ch != null) { int i = ch.IndexOf(k.Pos); if (i >= 0 && i < ch.Count - 1) np = ch[i + 1]; }
                }
                var off = Vector2.Zero;
                if (np != k.Pos) { int a = SlotIndex(k.Pos), b = SlotIndex(np); if (a >= 0 && b >= 0) off = CellOffset(a, b); }
                k.Tx.To(off.X, 220); k.Ty.To(off.Y, 220);
            }
            Invalidate2();
        }

        void CarryDrop()
        {
            var c = _carry;
            if (c == null) return;
            StopDwell();
            _carry = null;
            c.Ghost.Dispose();
            int to = _arrTo; bool empty = _arrToEmpty;
            _arrTo = -1;
            bool same = SameCtx(c);
            if (to < 0 || (same && to == c.From))
            {
                if (!same) { _pageIdx = c.Page; _folders.Clear(); _folders.AddRange(c.Folders); _sub = 0; }
                Rebuild();
                return;
            }
            var ch = same || empty ? null : Chain(to);
            try
            {
                Store.I.Mutate(cfg =>
                {
                    var tc = Container(cfg);
                    if (same) { ReorderIn(tc, c.From, to, empty, c.Id); return; }
                    var sc = ContainerAt(cfg, c.Page, c.Folders);
                    if (sc == null) return;
                    var sm = DeckWindow.KeysOf(sc);
                    if (sm[c.From.ToString()] is not JsonObject mv || mv.Str("id") != c.Id) return;
                    sm.Remove(c.From.ToString());
                    var tm = DeckWindow.KeysOf(tc);
                    if (!empty && tm[to.ToString()] != null)
                    {
                        if (ch != null)
                            for (int i = ch.Count - 1; i > 0; i--)
                            {
                                var prev = tm[ch[i - 1].ToString()];
                                if (prev != null) { tm.Remove(ch[i - 1].ToString()); tm[ch[i].ToString()] = prev; }
                            }
                        else { var other = tm[to.ToString()]; tm.Remove(to.ToString()); sm[c.From.ToString()] = other; }
                    }
                    tm[to.ToString()] = mv;
                });
            }
            catch (Exception e) { Toast(e.Message, true); }
            Rebuild();
        }

        /// 같은 화면 안에서 from 칸의 키를 to 칸으로 (사이 키는 한 칸씩 밀림). 자동 폴더면 자리 기억(place)으로
        void ReorderIn(JsonObject c, int from, int to, bool toEmpty, string id)
        {
            if (InFolder && c.Str("auto") != "")
            {
                var dyn = State.Current["dyn"]?[c.Str("id")];
                var place = new JsonObject();
                foreach (var b in Dyn.Place(c, dyn, Cols))
                {
                    var bid = b.Str("id");
                    if (bid == "") continue;
                    place[bid] = bid == id ? to : DeckWindow.NewPos(b.Int("pos"), from, to, toEmpty);
                }
                c["place"] = place;
                return;
            }
            var m = DeckWindow.KeysOf(c);
            if (m[from.ToString()] is not JsonObject moving) return;
            m.Remove(from.ToString());
            if (!toEmpty && m[to.ToString()] != null)
            {
                if (from < to)
                    for (int q = from + 1; q <= to; q++) { if (m[q.ToString()] is JsonNode n) { m.Remove(q.ToString()); m[(q - 1).ToString()] = n; } }
                else
                    for (int q = from - 1; q >= to; q--) { if (m[q.ToString()] is JsonNode n) { m.Remove(q.ToString()); m[(q + 1).ToString()] = n; } }
            }
            m[to.ToString()] = moving;
        }

        void ToggleLock()
        {
            bool now = !LayoutLocked;
            try { Store.I.Mutate(cfg => { if (Model.Device(cfg, DeviceId) is JsonObject d) d["layoutLocked"] = now; }); }
            catch (Exception e) { Toast(e.Message, true); return; }
            if (_dev != null) _dev["layoutLocked"] = now;
            if (now) ExitArrange();
            _barSig = null; BuildBar();
            Toast(now ? "배치 잠금" : "배치 잠금 해제", false);
        }

        // ---------- 누르기 ----------
        internal async void Press(KeyItem k, string how)
        {
            var b = k.Data;
            var id = b.Str("id");
            if (id == "__prev") { Flip(-1); return; }
            if (id == "__next") { Flip(1); return; }
            if (id == "__back") { FolderUp(how == "hold"); return; }
            if (State.IsOff(b)) { Toast("연결 안 됨", true); return; }
            JsonNode a = b["action"];
            if (how == "press" && State.IsOn(b) && b["state"]?["action"] is JsonObject a2 && a2.Str("type", "none") != "none") a = a2;
            if (how != "press") a = b["logic"]?[how] ?? (how == "hold" ? a : null);
            if (a == null) return;
            var t = a.Str("type", "none");
            if (how == "press" || b["logic"]?[how] != null)
            {
                if (t == "folder") { OpenFolder(id); return; }
                if (t == "nav")
                {
                    var to = a.Str("to");
                    if (to == "next") Flip(1); else if (to == "prev") Flip(-1); else GoPage(a.Int("page", 0));
                    return;
                }
                if (t == "pageIndicator" || t == "none") return;
                if (t == "rgb" && a.Str("mode") == "pick") { ColorPick.Show(this); return; }
                if (t == "deck" && (a.Str("device") == "" || a.Str("device") == DeviceId)) { HideDeck(); return; }
            }
            var folder = InFolder ? _folders[^1] : "";
            k.Busy = true; Invalidate2();
            var res = await Task.Run(() => Runner.Press(id, how, folder, DeviceId, "PC"));
            k.Busy = false;
            k.Flash(res.ok);
            Invalidate2();
            if (!res.ok) Toast(res.message, true);
            else if (_popupMode || Vsd.Bool("autoHide")) HideDeck();
            if (t == "profile") Rebuild();
        }

        int _quietBusy;
        internal void PressQuiet(KeyItem k)
        {
            if (System.Threading.Interlocked.Exchange(ref _quietBusy, 1) == 1) return;
            var id = k.Data.Str("id"); var folder = InFolder ? _folders[^1] : "";
            Task.Run(() => { try { Runner.Press(id, "press", folder, DeviceId, "PC"); } finally { _quietBusy = 0; } });
        }

        /// 슬라이더: 끄는 동안 마지막 값만 적용
        readonly object _lvLock = new();
        (JsonObject a, int v)? _lvPending;
        bool _lvRunning;
        internal void QueueLevel(JsonObject action, int v)
        {
            lock (_lvLock)
            {
                _lvPending = (action, v);
                if (_lvRunning) return;
                _lvRunning = true;
            }
            Task.Run(() =>
            {
                while (true)
                {
                    (JsonObject a, int v) job;
                    lock (_lvLock)
                    {
                        if (_lvPending == null) { _lvRunning = false; break; }
                        job = _lvPending.Value; _lvPending = null;
                    }
                    try { DeckWindow.SetLevel(job.a, job.v); }
                    catch (Exception ex) { Log.Write("값 설정 실패: " + ex.Message); }
                }
                State.Poke();
            });
        }

        // ---------- 바로 편집 (오른쪽 클릭, 이미지 끌어다 놓기) ----------
        void Change(Action<JsonObject> f)
        {
            try { Store.I.Mutate(c => f(Container(c))); }
            catch (Exception e) { Toast(e.Message, true); }
        }

        void ImageTo(int pos, string file)
        {
            try
            {
                var url = Icons.Import(file);
                Store.I.Mutate(cfg =>
                {
                    var m = DeckWindow.KeysOf(Container(cfg));
                    var gs = cfg["settings"] as JsonObject ?? new JsonObject();
                    int op = 100; string fit = gs.Str("imageFit", "cover");
                    if (m[pos.ToString()] is JsonObject k)
                    {
                        k["image"] = url;
                        if (k["imageOpacity"] == null) k["imageOpacity"] = op;
                        if (k["imageFit"] == null) k["imageFit"] = fit;
                        return;
                    }
                    m[pos.ToString()] = new JsonObject
                    {
                        ["id"] = Defaults.NewId(), ["label"] = Path.GetFileNameWithoutExtension(file), ["icon"] = "", ["image"] = url, ["imageOpacity"] = op, ["imageFit"] = fit,
                        ["color"] = Defaults.KeyColor, ["hideLabel"] = true, ["action"] = new JsonObject { ["type"] = "none" },
                    };
                });
            }
            catch (Exception e) { Toast(e.Message, true); }
        }

        static string PickImage()
        {
            var dlg = new Microsoft.Win32.OpenFileDialog { Title = "키 이미지 선택", Filter = "이미지|*.png;*.jpg;*.jpeg;*.gif;*.webp;*.bmp" };
            return dlg.ShowDialog() == true ? dlg.FileName : null;
        }

        void ShowMenu(int pos, JsonObject key)
        {
            if (pos < 0) return;
            if (key != null && key.Str("id").StartsWith("__")) { Toast("자동 생성 키", false); return; }
            var cont = Container(_cfg);
            if (key == null && InFolder && cont.Str("auto") != "") { Toast("자동 폴더 (편집 화면에서 추가한 키는 아래 줄에 배치)", false); return; }
            bool pinned = key != null && Model.Keys(cont).All(x => x.key.Str("id") != key.Str("id"));
            var m = new WF.ContextMenuStrip { ShowImageMargin = false, Font = new System.Drawing.Font("Segoe UI", 9f) };
            void Add(string text, Action a, bool enabled = true) => m.Items.Add(new WF.ToolStripMenuItem(text, null, (s, e) => a()) { Enabled = enabled });
            var p = pos.ToString();
            if (key != null)
            {
                if (pinned) { Add("(고정 키 · 편집 화면의 고정 페이지에서 수정)", () => { }, false); }
                else
                {
                    Add("이미지 바꾸기…", () => { var f = PickImage(); if (f != null) ImageTo(pos, f); });
                    if (key.Str("image") != "") Add("이미지 빼기", () => Change(c => { if (DeckWindow.KeysOf(c)[p] is JsonObject k) k["image"] = ""; }));
                    m.Items.Add(new WF.ToolStripSeparator());
                    Add("삭제", () =>
                    {
                        var name = key.Str("label");
                        var msg = Model.IsFolderKey(key) ? $"'{name}' 폴더와 안의 키를 모두 삭제하시겠습니까?" : $"'{(name == "" ? "이름 없는 키" : name)}' 키를 삭제하시겠습니까?";
                        if (System.Windows.MessageBox.Show(msg, "My Deck", System.Windows.MessageBoxButton.YesNo, System.Windows.MessageBoxImage.Question) == System.Windows.MessageBoxResult.Yes)
                            Change(c => DeckWindow.KeysOf(c).Remove(p));
                    });
                }
            }
            else
            {
                Add("새 키…", () => OpenEditor?.Invoke(EditorHash("&new=" + pos)));
                Add("폴더 만들기", () => Change(c => DeckWindow.KeysOf(c)[p] = new JsonObject
                {
                    ["id"] = Defaults.NewId(), ["label"] = "폴더", ["icon"] = "folder", ["image"] = "", ["color"] = Defaults.KeyColor,
                    ["action"] = new JsonObject { ["type"] = "folder" }, ["keys"] = new JsonObject(),
                }));
                Add("이미지로 키 만들기…", () => { var f = PickImage(); if (f != null) ImageTo(pos, f); });
            }
            ShowStrip(m);
        }
    }
}
