using System;
using System.Numerics;
using Vortice.Direct2D1;
using Vortice.DXGI;
using Vortice.Mathematics;
using WF = System.Windows.Forms;

namespace MyDeck
{
    /// 창 안을 둘로 나눔: 위 막대(크기가 바뀌면 바로 그 크기로 다시 그림)와 버튼판(출력판, 끄는 동안 늘려 보임).
    /// 둘 다 마우스는 그대로 창으로 넘김
    sealed partial class DeckForm
    {
        sealed class Host : WF.Control
        {
            readonly Action<WF.PaintEventArgs> _paint;
            public Host(Action<WF.PaintEventArgs> paint, bool buffered)
            {
                _paint = paint;
                SetStyle(WF.ControlStyles.UserPaint | WF.ControlStyles.AllPaintingInWmPaint | WF.ControlStyles.Opaque, true);
                if (buffered) SetStyle(WF.ControlStyles.OptimizedDoubleBuffer, true);
                TabStop = false;
            }
            protected override void WndProc(ref WF.Message m)
            {
                if (m.Msg == 0x0084) { m.Result = (IntPtr)(-1); return; }   // WM_NCHITTEST → HTTRANSPARENT: 마우스는 창이 받음
                if (m.Msg == 0x0014) { m.Result = (IntPtr)1; return; }       // WM_ERASEBKGND
                base.WndProc(ref m);
            }
            protected override void OnPaint(WF.PaintEventArgs e) => _paint?.Invoke(e);
            protected override void OnPaintBackground(WF.PaintEventArgs e) { }
        }

        Host _barHost, _swapHost;
        /// 버튼판 그림을 창 좌표로 그리기 위한 변환 (출력판은 위 막대 아래에서 시작)
        internal Matrix3x2 Base = Matrix3x2.Identity;
        int BarPx => (int)Math.Round((Border + BarH) * Scale);
        float OffY => BarPx / Scale;

        void InitHosts()
        {
            _swapHost = new Host(e => Invalidate2(), false);
            _barHost = new Host(PaintBar, true);
            Controls.Add(_barHost);
            Controls.Add(_swapHost);
        }

        void PlaceHosts()
        {
            if (_barHost == null) return;
            var cs = ClientSize;
            int b = Math.Min(BarPx, Math.Max(1, cs.Height - 1));
            _barHost.SetBounds(0, 0, Math.Max(1, cs.Width), b);
            _swapHost.SetBounds(0, b, Math.Max(1, cs.Width), Math.Max(1, cs.Height - b));
        }

        /// 위 막대를 지금 바로 다시 그림 (창 크기와 같은 순간에 맞춰 보이게)
        void PaintBarNow()
        {
            if (_barHost == null || !_barHost.IsHandleCreated) return;
            _barHost.Invalidate();
            _barHost.Update();
        }
        void InvalidateBar() => _barHost?.Invalidate();

        ID2D1DCRenderTarget _barRt;
        void PaintBar(WF.PaintEventArgs e)
        {
            var sz = _barHost.ClientSize;
            if (sz.Width <= 0 || sz.Height <= 0) return;
            if (_cfg == null || _dev == null) { e.Graphics.Clear(System.Drawing.Color.FromArgb(0x14, 0x14, 0x14)); return; }
            BuildBar();
            float sc = Scale;
            _barRt ??= Gpu.D2F.CreateDCRenderTarget(new RenderTargetProperties(RenderTargetType.Default,
                new Vortice.DCommon.PixelFormat(Format.B8G8R8A8_UNorm, Vortice.DCommon.AlphaMode.Ignore), 0, 0, RenderTargetUsage.None, Vortice.Direct2D1.FeatureLevel.Default));
            var hdc = e.Graphics.GetHdc();
            try
            {
                var rt = _barRt;
                rt.BindDC(hdc, new Vortice.RawRect(0, 0, sz.Width, sz.Height));
                rt.SetDpi(96 * sc, 96 * sc);
                rt.TextAntialiasMode = Vortice.Direct2D1.TextAntialiasMode.Grayscale;
                rt.BeginDraw();
                rt.Transform = Matrix3x2.Identity;
                rt.Clear(CBg);
                using var br = rt.CreateSolidColorBrush(CBar);
                float W = ClientSize.Width / sc, H = ClientSize.Height / sc;
                rt.FillRectangle(new RectF(Border, Border, W - Border * 2, BarH), br);
                DrawBar(rt, br);
                // 창 테두리의 윗부분
                br.Color = _frameColor; br.Opacity = 1;
                rt.DrawRoundedRectangle(new RoundedRectangle(new RectF(Border / 2, Border / 2, W - Border, H - Border), Corner - Border / 2, Corner - Border / 2), br, Border);
                var r = rt.EndDraw();
                if (r.Failure) { _barRt.Dispose(); _barRt = null; }
            }
            catch (Exception ex) { Log.Write("위 막대 그리기 실패: " + ex.Message); _barRt?.Dispose(); _barRt = null; }
            finally { e.Graphics.ReleaseHdc(hdc); }
        }
    }
}
