using System;

namespace MyDeck
{
    /// 버튼판 창 하나 (트레이·설정 화면·조명 색 창이 쓰는 것만)
    interface IDeck
    {
        string DeviceId { get; }
        event Action<string> OpenEditor;
        event Action HiddenChanged;
        bool AllowClose { get; set; }
        bool IsTop { get; set; }
        /// 화면에 떠 있음 (숨김·최소화 아님)
        bool Shown { get; }
        /// 화면 위 자리 (WPF 좌표). 숨었으면 null
        System.Windows.Rect? ScreenRect { get; }
        void ShowDeck(bool atCursor = false);
        void HideDeck();
        void ToggleDeck();
        void MinimizeDeck();
        void CloseDeck();
        void Toast(string msg, bool err);
    }
}
