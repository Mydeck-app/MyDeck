using System;
using System.Runtime.InteropServices;

namespace MyDeck;

/// 창 크기를 끄는 동안 창 위에 띄우는 "늘린 화면".
/// 윈도우 화면 합성기(DWM, 그래픽카드)에게 진짜 창의 화면을 새 크기로 늘려 보여 달라고 맡김 (작업 표시줄 미리보기와 같은 기능).
/// 진짜 창은 원래 크기로 그대로 두고(움짤도 계속 움직임) 그 화면만 늘려 보여 주므로, CPU는 거의 안 쓰고 떨리지도 않음.
/// 늘린 화면을 띄우는 창은 모든 모니터를 덮는 투명한 창이라 창 자체는 안 움직이고, 그 안의 그림 위치·크기만 바뀜.
/// 위쪽 바는 늘리지 않음: 왼쪽 끝·오른쪽 끝을 원래 크기로 붙이고 가운데만 바 배경으로 채움.
sealed class ResizeGhost : IDisposable
{
    IntPtr _wnd;
    readonly IntPtr[] _th = new IntPtr[4];   // 0 버튼판, 1 바 왼쪽, 2 바 오른쪽, 3 바 가운데 채움
    int _sw, _sh, _bar, _vx, _vy;            // 진짜 창 크기 / 바 높이 / 덮는 창의 왼쪽 위(화면 좌표)

    public static ResizeGhost Start(IntPtr target, bool topmost, int barPx = 0)
    {
        if (!GetWindowRect(target, out var r)) return null;
        int w = r.right - r.left, h = r.bottom - r.top;
        if (w <= 0 || h <= 0) return null;
        var g = new ResizeGhost { _sw = w, _sh = h, _bar = Math.Clamp(barPx, 0, h / 2) };
        g._vx = GetSystemMetrics(76); g._vy = GetSystemMetrics(77);   // 모든 모니터를 합친 영역
        int vw = GetSystemMetrics(78), vh = GetSystemMetrics(79);

        const int WS_POPUP = unchecked((int)0x80000000);
        const int WS_EX_NOREDIRECTIONBITMAP = 0x00200000, WS_EX_TRANSPARENT = 0x20, WS_EX_TOOLWINDOW = 0x80, WS_EX_NOACTIVATE = 0x08000000, WS_EX_TOPMOST = 0x8;
        // 자기 그림판이 없는 창: 늘린 화면 말고는 아무것도 안 그려져서 나머지는 그대로 비침
        g._wnd = CreateWindowEx(WS_EX_NOREDIRECTIONBITMAP | WS_EX_TRANSPARENT | WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE | (topmost ? WS_EX_TOPMOST : 0),
            "STATIC", "", WS_POPUP, g._vx, g._vy, vw, vh, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero);
        if (g._wnd == IntPtr.Zero) { g.Dispose(); return null; }
        for (int i = 0; i < g._th.Length; i++)
            if (DwmRegisterThumbnail(g._wnd, target, out g._th[i]) != 0) { g.Dispose(); return null; }
        g.Move(r.left, r.top, w, h);
        const uint SWP_NOMOVE = 2, SWP_NOSIZE = 1, SWP_NOACTIVATE = 0x10;
        var above = GetWindow(target, 3);   // GW_HWNDPREV: 진짜 창 바로 위에 놓음
        SetWindowPos(g._wnd, topmost || above == IntPtr.Zero ? IntPtr.Zero : above, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE);
        ShowWindow(g._wnd, 4);   // SW_SHOWNOACTIVATE
        if (!topmost) SetWindowPos(target, g._wnd, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE);
        return g;
    }

    /// 진짜 창 화면을 화면 좌표 (x,y,w,h)에 늘려 보여 줌
    public void Move(int x, int y, int w, int h)
    {
        if (_wnd == IntPtr.Zero || w <= 0 || h <= 0) return;
        int ox = x - _vx, oy = y - _vy;
        int bar = Math.Min(_bar, h / 2);
        // 아래 버튼판만 늘림
        Set(0, true, ox, oy + bar, w, h - bar, 0, _bar, _sw, _sh - _bar);
        if (bar <= 0) { Set(1, false); Set(2, false); Set(3, false); return; }
        int half = Math.Min(_sw, w) / 2;
        Set(1, true, ox, oy, half, bar, 0, 0, half, bar);   // 바 왼쪽 (이름·쪽) 그대로
        int rw = w - half;
        if (rw <= _sw - half)
        {
            Set(2, true, ox + half, oy, rw, bar, _sw - rw, 0, rw, bar);   // 바 오른쪽 끝 (버튼들) 그대로
            Set(3, false);
        }
        else
        {
            int keep = _sw - half;
            Set(2, true, ox + w - keep, oy, keep, bar, half, 0, keep, bar);
            Set(3, true, ox + half, oy, w - keep - half, bar, half, 0, 1, bar);   // 늘어난 가운데는 바 배경으로
        }
    }

    /// 진짜 창이 (w,h)로 바뀐 직후: 이제 진짜 창 화면을 그대로(1:1) 보여 줌 (안 그러면 예전 비율로 늘려 한 번 커졌다/작아졌다 튐)
    public void Resized(int x, int y, int w, int h)
    {
        _sw = w; _sh = h;
        Move(x, y, w, h);
    }

    void Set(int i, bool on, int dx = 0, int dy = 0, int dw = 0, int dh = 0, int sx = 0, int sy = 0, int sw = 0, int sh = 0)
    {
        if (_th[i] == IntPtr.Zero) return;
        var p = new DWM_THUMBNAIL_PROPERTIES { dwFlags = 0x8 | 0x10 | 0x4, fVisible = on ? 1 : 0, fSourceClientAreaOnly = 0, opacity = 255 };
        if (on && dw > 0 && dh > 0 && sw > 0 && sh > 0)
        {
            p.dwFlags |= 0x1 | 0x2;
            p.rcDestination = new RECT { left = dx, top = dy, right = dx + dw, bottom = dy + dh };
            p.rcSource = new RECT { left = sx, top = sy, right = sx + sw, bottom = sy + sh };
        }
        else p.fVisible = 0;
        DwmUpdateThumbnailProperties(_th[i], ref p);
    }

    public void Dispose()
    {
        for (int i = 0; i < _th.Length; i++) if (_th[i] != IntPtr.Zero) { DwmUnregisterThumbnail(_th[i]); _th[i] = IntPtr.Zero; }
        if (_wnd != IntPtr.Zero) { DestroyWindow(_wnd); _wnd = IntPtr.Zero; }
    }

    struct RECT { public int left, top, right, bottom; }
    [StructLayout(LayoutKind.Sequential)]
    struct DWM_THUMBNAIL_PROPERTIES
    {
        public uint dwFlags;
        public RECT rcDestination, rcSource;
        public byte opacity;
        public int fVisible, fSourceClientAreaOnly;
    }

    [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr h, out RECT r);
    [DllImport("user32.dll")] static extern IntPtr GetWindow(IntPtr h, uint cmd);
    [DllImport("user32.dll")] static extern int GetSystemMetrics(int i);
    [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int cx, int cy, uint flags);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr CreateWindowEx(int ex, string cls, string name, int style, int x, int y, int w, int h, IntPtr parent, IntPtr menu, IntPtr inst, IntPtr param);
    [DllImport("user32.dll")] static extern bool ShowWindow(IntPtr h, int cmd);
    [DllImport("user32.dll")] static extern bool DestroyWindow(IntPtr h);
    [DllImport("dwmapi.dll")] static extern int DwmRegisterThumbnail(IntPtr dest, IntPtr src, out IntPtr thumb);
    [DllImport("dwmapi.dll")] static extern int DwmUnregisterThumbnail(IntPtr thumb);
    [DllImport("dwmapi.dll")] static extern int DwmUpdateThumbnailProperties(IntPtr thumb, ref DWM_THUMBNAIL_PROPERTIES p);
}
