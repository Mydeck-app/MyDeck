using System;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text.Json.Nodes;
using System.Windows.Threading;
using WF = System.Windows.Forms;

namespace MyDeck
{
    /// 창 동작: 보이기·숨기기·항상 위·불투명도·단축키·포커스 없이 앞으로·크기 조절 메시지
    sealed partial class DeckForm
    {
        // ---------- Win32 ----------
        const uint SWP_NOSIZE = 0x1, SWP_NOMOVE = 0x2, SWP_NOZORDER = 0x4, SWP_NOACTIVATE = 0x10;
        const int GWL_EXSTYLE = -20;
        [StructLayout(LayoutKind.Sequential)] struct POINT { public int X, Y; }
        [StructLayout(LayoutKind.Sequential)] struct GRECT { public int L, T, R, B; }
        [StructLayout(LayoutKind.Sequential)] struct WINDOWPOS { public IntPtr hwnd, hwndInsertAfter; public int x, y, cx, cy; public uint flags; }
        delegate IntPtr LowLevelProc(int code, IntPtr w, IntPtr l);

        [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int cx, int cy, uint flags);
        [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr h, int attr, ref int v, int size);
        [DllImport("dwmapi.dll")] static extern int DwmGetWindowAttribute(IntPtr h, int attr, out int v, int size);
        [DllImport("user32.dll")] static extern int GetWindowLong(IntPtr h, int i);
        [DllImport("user32.dll")] static extern int SetWindowLong(IntPtr h, int i, int v);
        [DllImport("user32.dll")] static extern bool SetLayeredWindowAttributes(IntPtr h, uint key, byte alpha, uint flags);
        [DllImport("user32.dll")] static extern bool IsIconic(IntPtr h);
        [DllImport("user32.dll")] static extern bool RegisterHotKey(IntPtr h, int id, uint mods, uint vk);
        [DllImport("user32.dll")] static extern bool UnregisterHotKey(IntPtr h, int id);
        [DllImport("user32.dll")] static extern bool GetCursorPos(out POINT p);
        [DllImport("user32.dll")] static extern short GetAsyncKeyState(int vk);
        [DllImport("user32.dll")] static extern IntPtr SetWindowsHookEx(int id, LowLevelProc proc, IntPtr mod, uint thread);
        [DllImport("user32.dll")] static extern bool UnhookWindowsHookEx(IntPtr h);
        [DllImport("user32.dll")] static extern IntPtr CallNextHookEx(IntPtr h, int code, IntPtr w, IntPtr l);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern IntPtr GetModuleHandle(string name);
        [DllImport("user32.dll")] static extern IntPtr WindowFromPoint(POINT p);
        [DllImport("user32.dll")] static extern IntPtr GetAncestor(IntPtr h, uint flags);
        [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetClassName(IntPtr h, System.Text.StringBuilder s, int n);
        [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] static extern IntPtr GetWindow(IntPtr h, uint cmd);
        [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr h, out GRECT r);
        [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr h);

        /// 왼쪽 버튼이 지금 눌려 있음
        internal static bool LeftDown => (GetAsyncKeyState(0x01) & 0x8000) != 0;
        internal void BeginInvokeUI(Action a) => _disp.BeginInvoke(a);

        // ---------- 불투명도 ----------
        double _winAlpha = 1;
        /// 창 불투명도: 100%면 보통 창, 그보다 낮으면 창 전체를 그 알파로 (윈도우가 합성)
        void ApplyAlpha()
        {
            if (!IsHandleCreated) return;
            var h = Handle;
            int ex = GetWindowLong(h, GWL_EXSTYLE);
            if (_winAlpha >= 0.999) { if ((ex & WS_EX_LAYERED) != 0) SetWindowLong(h, GWL_EXSTYLE, ex & ~WS_EX_LAYERED); return; }
            if ((ex & WS_EX_LAYERED) == 0) SetWindowLong(h, GWL_EXSTYLE, ex | WS_EX_LAYERED);
            SetLayeredWindowAttributes(h, 0, (byte)Math.Round(_winAlpha * 255), 2);   // LWA_ALPHA
        }

        // ---------- 움짤: 숨었거나 다른 창에 완전히 덮이면 멈춤 ----------
        readonly DispatcherTimer _coverTimer = new() { Interval = TimeSpan.FromSeconds(1) };
        bool? _animOn;
        void UpdateAnim()
        {
            bool on = IsHandleCreated && Visible && WindowState != WF.FormWindowState.Minimized && !Covered();
            if (on == _animOn) return;
            _animOn = on;
            if (on) Invalidate2();
        }
        bool Covered()
        {
            if (!IsHandleCreated || !GetWindowRect(Handle, out var me)) return false;
            // 버튼판은 포커스 없이 앞으로 올 수 있으므로 실제로 위에 있는 창만 검사.
            int n = 0;
            for (var h = GetWindow(Handle, 3); h != IntPtr.Zero && n++ < 256; h = GetWindow(h, 3))
            {
                if (!IsWindowVisible(h) || IsIconic(h) || (GetWindowLong(h, GWL_EXSTYLE) & 0x80020) != 0) continue;
                if (!GetWindowRect(h, out var f) || f.L > me.L || f.T > me.T || f.R < me.R || f.B < me.B) continue;
                if (DwmGetWindowAttribute(h, 14, out int cloaked, 4) == 0 && cloaked != 0) continue;
                var cls = new System.Text.StringBuilder(64);
                GetClassName(h, cls, 64);
                if (cls.ToString() is "Progman" or "WorkerW" or "Shell_TrayWnd") continue;
                return true;
            }
            return false;
        }

        // ---------- 누른 버튼판은 앞에 그대로 ----------
        DispatcherTimer _guard;
        IntPtr _guardFg;
        void StartGuard()
        {
            if (_topmost || !IsHandleCreated) return;
            if (App.ActiveEditor != IntPtr.Zero) return;
            _guardFg = GetForegroundWindow();
            if (_guard == null)
            {
                _guard = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(120) };
                _guard.Tick += (o, a) => GuardTick();
            }
            _guard.Start();
        }
        void StopGuard() => _guard?.Stop();
        void GuardTick()
        {
            if (_topmost || !IsHandleCreated || !Visible || WindowState == WF.FormWindowState.Minimized) { StopGuard(); return; }
            var me = Handle;
            var fg = GetForegroundWindow();
            if (fg == IntPtr.Zero || fg == me) return;
            GetWindowThreadProcessId(fg, out var pid);
            if (pid == (uint)Environment.ProcessId) { StopGuard(); return; }
            if (fg != _guardFg) { SetDeckActive(false); return; }
            bool above = false;
            for (var h = GetWindow(me, 3); h != IntPtr.Zero; h = GetWindow(h, 3))
                if (h == fg) { above = true; break; }
            if (!above || !IsWindowVisible(fg)) return;
            if (!GetWindowRect(fg, out var a) || !GetWindowRect(me, out var b)) return;
            if (a.L < b.R && b.L < a.R && a.T < b.B && b.T < a.B) BringUp();
        }

        /// 포커스 없이 맨 앞으로 (잠깐 항상 위로 올렸다가 바로 풂)
        void BringUp()
        {
            if (_topmost || !IsHandleCreated) return;
            SetWindowPos(Handle, new IntPtr(-1), 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE);
            SetWindowPos(Handle, new IntPtr(-2), 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE);
            if (_animOn == false) UpdateAnim();
        }

        // ---------- 마우스 감시: 메뉴 닫기, 테두리 색, 누른 창 밑으로 ----------
        IntPtr _mouseHook;
        LowLevelProc _mouseProc;
        WF.ContextMenuStrip _menu;
        void ShowStrip(WF.ContextMenuStrip m)
        {
            _menu?.Close();
            _menu = m;
            m.Closed += (s, e) => { if (_menu == m) _menu = null; _disp.BeginInvoke(new Action(m.Dispose)); };
            m.Show(WF.Cursor.Position);
        }
        void CloseMenuOutside(POINT pt)
        {
            var m = _menu;
            if (m == null || m.IsDisposed || !m.Visible) return;
            if (!m.Bounds.Contains(pt.X, pt.Y)) m.Close();
        }

        IntPtr MouseLL(int code, IntPtr w, IntPtr l)
        {
            int m = w.ToInt32();
            if (code >= 0 && (m == 0x201 || m == 0x204 || m == 0x207) && Visible)
            {
                var pt = Marshal.PtrToStructure<POINT>(l);
                _disp.BeginInvoke(new Action(() => { CloseMenuOutside(pt); MarkActive(pt); SinkBelowClicked(pt); }));
            }
            return CallNextHookEx(IntPtr.Zero, code, w, l);
        }

        void MarkActive(POINT pt)
        {
            if (!IsHandleCreated) return;
            var root = GetAncestor(WindowFromPoint(pt), 2);
            if (root == IntPtr.Zero) return;
            GetWindowThreadProcessId(root, out var pid);
            SetDeckActive(root == Handle || pid == (uint)Environment.ProcessId);
        }

        void SinkBelowClicked(POINT pt)
        {
            if (_topmost || !IsHandleCreated) return;
            var me = Handle;
            var root = GetAncestor(WindowFromPoint(pt), 2);
            if (root == me) { BringUp(); return; }
            if (root == IntPtr.Zero) return;
            if (root == App.ActiveEditor)
            {
                StopGuard();
                SetWindowPos(root, IntPtr.Zero, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE);
                return;
            }
            GetWindowThreadProcessId(root, out var pid);
            if (pid == (uint)Environment.ProcessId) return;
            if ((GetWindowLong(root, GWL_EXSTYLE) & 0x8) != 0) return;
            var cls = new System.Text.StringBuilder(64);
            GetClassName(root, cls, 64);
            if (cls.ToString() is "Progman" or "WorkerW") return;
            if (!IsBelowMe(me, root)) return;
            SetWindowPos(root, IntPtr.Zero, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE);
            if (IsBelowMe(me, root)) SetWindowPos(me, root, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE);
        }

        static bool IsBelowMe(IntPtr me, IntPtr w)
        {
            for (var h = GetWindow(me, 2); h != IntPtr.Zero; h = GetWindow(h, 2))
                if (h == w) return true;
            return false;
        }

        // ---------- 단축키 ----------
        string _hotkey;
        void RegisterHotkey()
        {
            if (!IsHandleCreated || _dev == null) return;
            var hk = Vsd.Str("hotkey").Trim();
            if (hk == _hotkey) return;
            UnregisterHotKey(Handle, 1);
            _hotkey = hk;
            if (hk == "") return;
            try
            {
                uint mods = 0x4000;
                int vk = 0;
                foreach (var part in hk.Split('+').Select(x => x.Trim().ToLowerInvariant()).Where(x => x != ""))
                {
                    switch (part)
                    {
                        case "ctrl": case "control": mods |= 2; break;
                        case "alt": mods |= 1; break;
                        case "shift": mods |= 4; break;
                        case "win": mods |= 8; break;
                        default: vk = Input.VkOf(part); break;
                    }
                }
                if (vk == 0 || !RegisterHotKey(Handle, 1, mods, (uint)vk))
                {
                    Log.Write("단축키 등록 실패: " + hk);
                    _disp.BeginInvoke(new Action(() => App.Notify($"단축키 {hk} 등록 실패 (다른 프로그램이 사용 중일 수 있음)")));
                }
            }
            catch (Exception ex) { Log.Write("단축키 해석 실패: " + ex.Message); }
        }

        // ---------- 항상 위 ----------
        public bool IsTop
        {
            get => _topmost;
            set
            {
                SetTop(value);
                try { Store.I.Mutate(cfg => { if (Model.Device(cfg, DeviceId) is JsonObject d) { if (d["vsd"] is not JsonObject v) d["vsd"] = v = new JsonObject(); v["topmost"] = value; } }); }
                catch (Exception e) { Log.Write("항상 위 저장 실패: " + e.Message); }
            }
        }
        void SetTop(bool on)
        {
            if (_topmost == on && _ws.Topmost == on) return;
            _topmost = on; _ws.Topmost = on; SaveWs();
            if (IsHandleCreated) SetWindowPos(Handle, new IntPtr(on ? -1 : -2), 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE);
            if (on) StopGuard();
            _barSig = null; Invalidate2();
        }

        // ---------- 보이기 / 숨기기 / 최소화 ----------
        public new bool Shown => Visible && WindowState != WF.FormWindowState.Minimized;
        public System.Windows.Rect? ScreenRect
        {
            get
            {
                if (!Visible) return null;
                float sc = Scale;
                return new System.Windows.Rect(Left / sc, Top / sc, Width / sc, Height / sc);
            }
        }
        public void CloseDeck() { AllowClose = true; Close(); }

        void RememberPos()
        {
            if (_popupMode || !Visible || WindowState != WF.FormWindowState.Normal) return;
            float sc = Scale;
            _ws.LeftPx = Left; _ws.TopPx = Top; _ws.Left = Left / sc; _ws.Top = Top / sc;
            SaveWs();
        }

        public void MinimizeDeck()
        {
            RememberPos();
            _popupMode = false;
            WindowState = WF.FormWindowState.Minimized;
        }

        public void ShowDeck(bool atCursor = false)
        {
            _shownOnce = true;
            _popupMode = atCursor;
            if (WindowState == WF.FormWindowState.Minimized) WindowState = WF.FormWindowState.Normal;
            int w = Width, h = Height;
            int x, y;
            if (atCursor)
            {
                GetCursorPos(out var pt);
                var wa = WF.Screen.FromPoint(new System.Drawing.Point(pt.X, pt.Y)).WorkingArea;
                x = Math.Clamp(pt.X - w / 2, wa.Left, Math.Max(wa.Left, wa.Right - w));
                y = Math.Clamp(pt.Y - h / 2, wa.Top, Math.Max(wa.Top, wa.Bottom - h));
            }
            else
            {
                x = _ws.LeftPx; y = _ws.TopPx;
                if (x == int.MinValue && !double.IsNaN(_ws.Left)) { float sc = Scale; x = (int)Math.Round(_ws.Left * sc); y = (int)Math.Round(_ws.Top * sc); }
                if (x == int.MinValue || !OnScreen(x, y))
                {
                    var wa = WF.Screen.PrimaryScreen.WorkingArea;
                    int m = (int)Math.Round(16 * Scale);
                    x = wa.Right - w - m; y = wa.Bottom - h - m;
                }
            }
            SetWindowPos(Handle, IntPtr.Zero, x, y, 0, 0, SWP_NOSIZE | SWP_NOZORDER | SWP_NOACTIVATE);
            if (!Visible) Show();
            if (WindowState == WF.FormWindowState.Minimized) WindowState = WF.FormWindowState.Normal;
            FitHeight();
            BringUp(); StartGuard();
            Invalidate2();
            HiddenChanged?.Invoke();
        }

        static bool OnScreen(int l, int t)
        {
            var v = WF.SystemInformation.VirtualScreen;
            return l >= v.Left - 50 && t >= v.Top - 10 && l < v.Right - 50 && t < v.Bottom - 30;
        }

        public void HideDeck()
        {
            RememberPos();
            _popupMode = false;
            Hide();
            HiddenChanged?.Invoke();
        }

        public void ToggleDeck()
        {
            bool dynamic = Vsd.Str("mode") == "dynamic";
            if (Visible && WindowState != WF.FormWindowState.Minimized && (_popupMode || !dynamic))
            {
                if (!_popupMode && BehindOthers()) { BringUp(); StartGuard(); }
                else HideDeck();
            }
            else ShowDeck(dynamic);
        }

        bool BehindOthers()
        {
            if (_topmost || !IsHandleCreated || !GetWindowRect(Handle, out var me)) return false;
            int n = 0;
            for (var h = GetWindow(Handle, 3); h != IntPtr.Zero && n < 500; h = GetWindow(h, 3), n++)
            {
                if (!IsWindowVisible(h) || IsIconic(h)) continue;
                int ex = GetWindowLong(h, GWL_EXSTYLE);
                if ((ex & 0x8) != 0 || (ex & 0x20) != 0) continue;
                if (DwmGetWindowAttribute(h, 14, out int cloaked, 4) == 0 && cloaked != 0) continue;
                GetWindowThreadProcessId(h, out var pid);
                if (pid == (uint)Environment.ProcessId) continue;
                if (!GetWindowRect(h, out var f) || f.R - f.L < 2 || f.B - f.T < 2) continue;
                if (f.L < me.R && f.R > me.L && f.T < me.B && f.B > me.T) return true;
            }
            return false;
        }

        // ---------- 창 메시지 ----------
        WF.FormWindowState _lastState = WF.FormWindowState.Normal;

        protected override void WndProc(ref WF.Message m)
        {
            switch (m.Msg)
            {
                case 0x0014: m.Result = (IntPtr)1; return;   // WM_ERASEBKGND: 안 지움
                case 0x0083:   // WM_NCCALCSIZE: 윈도우 제목줄·테두리 없이 창 전체를 그림판으로
                    if (m.WParam != IntPtr.Zero) { m.Result = IntPtr.Zero; return; }
                    break;
                case 0x0084:   // WM_NCHITTEST: 가장자리는 크기 조절 (위 막대 끌기는 직접 → 화면 가장자리 붙이기 안 됨)
                {
                    int sx = unchecked((short)(long)m.LParam), sy = unchecked((short)((long)m.LParam >> 16));
                    var pt = PointToClient(new System.Drawing.Point(sx, sy));
                    int e = (int)Math.Round(6 * Scale), w = Width, h = Height;
                    bool l = pt.X < e, r = pt.X >= w - e, t = pt.Y < e, b = pt.Y >= h - e;
                    m.Result = (IntPtr)(t && l ? 13 : t && r ? 14 : b && l ? 16 : b && r ? 17 : l ? 10 : r ? 11 : t ? 12 : b ? 15 : 1);
                    return;
                }
                case 0x00A5:   // WM_NCRBUTTONUP: 시스템 메뉴 안 띄움
                case 0x007B:   // WM_CONTEXTMENU
                    m.Result = IntPtr.Zero; return;
                case 0x0200: case 0x0201: _mkLeft = ((long)m.WParam & 1) != 0; break;   // WM_MOUSEMOVE, WM_LBUTTONDOWN
                case 0x0021:   // WM_MOUSEACTIVATE: 포커스는 안 가져감 (단축키가 쓰던 창으로 가게)
                    SetDeckActive(true);
                    if (!_topmost) { BringUp(); StartGuard(); }
                    m.Result = (IntPtr)3;   // MA_NOACTIVATE
                    return;
                case 0x0231: _sizing = true; break;   // 크기 조절·이동 시작
                case 0x0232:   // 끝: 출력판을 새 크기로 바꾸고 한 번 다시 그림
                    base.WndProc(ref m);
                    if (_sizing)
                    {
                        _sizing = false;
                        try { ResizeBuffers(); Render(); } catch (Exception ex) { Log.Write("놓음 실패: " + ex); }
                        SavePos();
                    }
                    return;
                case 0x0214:   // WM_SIZING: 버튼 칸 비율에 맞춤 (잡은 가장자리 반대쪽은 그대로)
                    if (_dev != null)
                    {
                        var rc = Marshal.PtrToStructure<GRECT>(m.LParam);
                        float sc = Scale;
                        int edge = m.WParam.ToInt32();
                        int minW = (int)Math.Round(Math.Max(100, MinWidthDip) * sc);
                        if (edge == 3 || edge == 6)   // 위·아래: 높이로 너비 (왼쪽 고정)
                            rc.R = rc.L + Math.Max(minW, (int)Math.Round(WidthForHeight((rc.B - rc.T) / sc) * sc));
                        if (rc.R - rc.L < minW) { if (edge == 1 || edge == 4 || edge == 7) rc.L = rc.R - minW; else rc.R = rc.L + minW; }
                        int cy = (int)Math.Round(HeightFor((rc.R - rc.L) / sc) * sc);
                        if (edge == 3 || edge == 4 || edge == 5) rc.T = rc.B - cy; else rc.B = rc.T + cy;
                        Marshal.StructureToPtr(rc, m.LParam, false);
                        m.Result = (IntPtr)1;
                        return;
                    }
                    break;
                case 0x0046:   // WM_WINDOWPOSCHANGING: 높이는 언제나 너비에 맞춤
                {
                    var wp = Marshal.PtrToStructure<WINDOWPOS>(m.LParam);
                    bool off = (wp.flags & SWP_NOMOVE) == 0 && wp.x <= -30000 && wp.y <= -30000;
                    if (_dev != null && WindowState == WF.FormWindowState.Normal && IsHandleCreated && !IsIconic(Handle) && !off && (wp.flags & SWP_NOSIZE) == 0 && wp.cx > 0)
                    {
                        float sc = Scale;
                        int cy = (int)Math.Round(HeightFor(wp.cx / sc) * sc);
                        if (wp.cy != cy) { wp.cy = cy; Marshal.StructureToPtr(wp, m.LParam, false); }
                    }
                    break;
                }
                case 0x02E0:   // WM_DPICHANGED: 다른 배율 화면으로 옮김 → 윈도우가 권하는 자리·크기로, 다시 배치
                {
                    // 최소화하면 윈도우가 창을 화면 밖(배율 1)으로 옮기며 이 메시지를 보냄 → 무시 (예전엔 최소화·복원마다
                    // 창 크기와 출력판을 두 번씩 다시 만들어서, 그때마다 화면이 한 번 깜빡였음)
                    if (IsIconic(Handle)) { m.Result = IntPtr.Zero; return; }
                    var rc = Marshal.PtrToStructure<GRECT>(m.LParam);
                    long mt0 = System.Diagnostics.Stopwatch.GetTimestamp();
                    float scOld = Scale;
                    _layoutSig = null; _barSig = null;
                    SetWindowPos(Handle, IntPtr.Zero, rc.L, rc.T, rc.R - rc.L, rc.B - rc.T, SWP_NOZORDER | SWP_NOACTIVATE);
                    FitHeight();
                    PlaceHosts(); InvalidateBar();
                    if (!_sizing) { ResizeBuffers(); Render(); }
                    Slow("모니터 옮김 다시 그리기", mt0);
                    WatchMove($"모니터 옮김 (배율 {scOld} → {(m.WParam.ToInt64() & 0xFFFF) / 96f})");
                    m.Result = IntPtr.Zero;
                    return;
                }
                case 0x0312:   // WM_HOTKEY
                    if (m.WParam.ToInt32() == 1) { ToggleDeck(); m.Result = IntPtr.Zero; return; }
                    break;
                case 0x001A: case 0x0320:   // 설정·강조색 바뀜
                    _disp.BeginInvoke(new Action(UpdateFrame));
                    break;
            }
            base.WndProc(ref m);
        }
    }
}
