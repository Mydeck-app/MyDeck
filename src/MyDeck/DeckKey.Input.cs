using System;
using System.Numerics;
using System.Text.Json.Nodes;
using System.Windows.Threading;

namespace MyDeck
{
    /// 키 하나의 누르기: 한 번·두 번·길게·계속 누르기, 슬라이더(위아래로 끌기·휠), 꾹 눌러 옮기기 시작
    sealed partial class KeyItem
    {
        DispatcherTimer _repeat, _holdTimer, _dblTimer, _arrTimer, _localReset;
        readonly AnimVal _pz = new(1);   // 누름 크기: 누르면 0.96, 떼면 살짝 튕기며 1
        protected override double PressK(double now) => _pz.Get(now);
        void PressIn() { if (!IsSlider) _pz.To(0.96, 90); }
        void PressOut() { if (_pz.Target != 1) _pz.To(1, 260, t => 1 - Math.Pow(1 - t, 3) * Math.Cos(t * 4.2)); }
        bool _down, _moved, _repeated, _held, _waitDouble;
        double _startY, _startX; int _startVol, _localVol = -1;
        /// 슬라이더를 누른 채 붙잡고 있음 (창 밖으로 나가도 계속 받음)
        public bool Captured;

        bool Repeats => Data.Bool("repeat") && !IsSlider && !HasHold;
        bool HasDouble => Data["logic"]?["double"] is JsonObject;
        bool HasHold => Data["logic"]?["hold"] is JsonObject || Data.Str("id") == "__back"
                     || (A.Str("type") == "program" && A.Str("hold", "none") != "none") || A.Str("type") == "timer";
        int Step => Math.Clamp(A.Int("step", 2), 1, 20);
        int CurVol => _localVol >= 0 ? _localVol : DeckWindow.LevelOf(A);
        public bool IsSliderKey => IsSlider;
        /// 슬라이더를 위아래로 끄는 중
        public bool Sliding => _down && _moved && IsSlider;

        void InitInput()
        {
            _repeat = new DispatcherTimer();
            _holdTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
            _dblTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(280) };
            _arrTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(550) };   // 꾹 누르면 옮기기
            _arrTimer.Tick += (s, e) =>
            {
                _arrTimer.Stop();
                if (!_down || !DeckForm.LeftDown) return;
                _down = false; _repeat.Stop(); _holdTimer.Stop();
                Captured = false; _pz.Set(1);
                SetShade(null);
                _w.EnterArrange();
                _w.StartDrag(this);
            };
            _repeat.Tick += (s, e) =>
            {
                if (!_down || !DeckForm.LeftDown) { _repeat.Stop(); _down = false; return; }
                _repeated = true;
                _repeat.Interval = TimeSpan.FromMilliseconds(Math.Clamp(_repeat.Interval.TotalMilliseconds * 0.8, 45, 130));
                _w.PressQuiet(this);
            };
            _holdTimer.Tick += (s, e) =>
            {
                _holdTimer.Stop();
                if (!_down || !DeckForm.LeftDown) return;
                _held = true;
                _w.Press(this, "hold");
            };
            _dblTimer.Tick += (s, e) => { _dblTimer.Stop(); if (_waitDouble) { _waitDouble = false; _w.Press(this, "press"); } };
        }

        public void StopTimers()
        {
            _repeat?.Stop(); _holdTimer?.Stop(); _dblTimer?.Stop(); _arrTimer?.Stop(); _localReset?.Stop();
            _down = false; Captured = false;
        }

        /// 끌어서 넘기기·옮기기가 시작되면 누르기를 취소
        public void CancelPress()
        {
            _down = false; _moved = false; Captured = false; PressOut();
            _repeat.Stop(); _holdTimer.Stop(); _arrTimer.Stop();
            SetShade(null);
        }

        void SetShade(Vortice.Mathematics.Color4? c) { _shade = c; _w.Invalidate2(); }

        public void MouseEnter()
        {
            if (Preview) return;
            _w.ArrHover(this, true);
            if (!State.IsOff(Data)) SetShade(Gpu.W(18 / 255.0));
        }

        public void MouseLeave()
        {
            if (Preview) return;
            _w.ArrHover(this, false);
            SetLight(null);
            if (Captured) return;
            _down = false; _repeat.Stop(); _holdTimer.Stop(); _arrTimer.Stop();
            SetShade(null);
        }

        /// 왼쪽 버튼 누름 (local: 키 왼쪽 위 기준 DIP). 받았으면 true
        public bool MouseDown(Vector2 local)
        {
            if (Preview) return false;
            // 옮기는 중: 누르면 바로 끌기 (누르기 동작은 안 함)
            if (_w.Arranging) { if (_w.Movable(this)) _w.StartDrag(this); else _w.ExitArrange(); return true; }
            if (State.IsOff(Data)) return true;
            if (_w.CanArrange(this) && !HasHold && !Repeats)
            {
                _startX = local.X; _startY = local.Y;
                _arrTimer.Start();
            }
            _down = true; _moved = false; _repeated = false; _held = false;
            SetShade(Gpu.K(70 / 255.0));
            NotePress(local); SetLight(local); PressIn();
            if (IsSlider) { Captured = true; _startY = local.Y; _startX = local.X; _startVol = Math.Max(0, CurVol); }
            else if (HasHold) _holdTimer.Start();
            else if (Repeats) { _repeat.Interval = TimeSpan.FromMilliseconds(400); _repeat.Start(); }
            return true;
        }

        public void MouseMove(Vector2 local)
        {
            if (Preview) return;
            SetLight(local);
            if (_down && _arrTimer.IsEnabled && (Math.Abs(local.X - _startX) > 8 || Math.Abs(local.Y - _startY) > 8)) _arrTimer.Stop();
            if (!_down || !IsSlider || !Captured) return;
            double dy = _startY - local.Y, dx = local.X - _startX;
            if (!_moved)
            {
                // 방향을 먼저 봄: 위아래면 슬라이더 조절, 옆이면 페이지 넘기기에 양보
                if (Math.Abs(dx) < 8 && Math.Abs(dy) < 8) return;
                if (Math.Abs(dx) >= Math.Abs(dy)) { CancelPress(); return; }
            }
            _moved = true;
            var v = Math.Clamp((int)Math.Round(_startVol + dy * 100 / (Size * 2)), 0, 100);
            if (v != _localVol) { _localVol = v; Refresh(); _w.QueueLevel((JsonObject)A, v); }
        }

        public void MouseUp()
        {
            if (Preview) return;
            _repeat.Stop(); _holdTimer.Stop(); _arrTimer.Stop();
            Captured = false; PressOut();
            SetShade(State.IsOff(Data) ? null : Gpu.W(18 / 255.0));
            var wasDown = _down; _down = false;
            if (!wasDown) return;
            if (IsSlider && _moved) { ResetLocalSoon(); return; }
            if (_repeated || _held) return;
            if (HasDouble)
            {
                if (_waitDouble) { _waitDouble = false; _dblTimer.Stop(); _w.Press(this, "double"); }
                else { _waitDouble = true; _dblTimer.Start(); }
                return;
            }
            _w.Press(this, "press");
        }

        /// 휠: 슬라이더면 값 조절 (받았으면 true)
        public bool Wheel(int delta)
        {
            if (Preview || !IsSlider || State.IsOff(Data) || _w.ArrKey == this) return false;
            var v = Math.Clamp(Math.Max(0, CurVol) + (delta > 0 ? Step : -Step), 0, 100);
            _localVol = v; Refresh(); _w.QueueLevel((JsonObject)A, v);
            ResetLocalSoon();
            return true;
        }

        void ResetLocalSoon()
        {
            _localReset?.Stop();
            _localReset ??= new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(800) };
            _localReset.Tick -= LocalResetTick; _localReset.Tick += LocalResetTick;
            _localReset.Start();
        }
        void LocalResetTick(object s, EventArgs e) { _localReset.Stop(); if (!_down) { _localVol = -1; Refresh(); } }
    }
}
