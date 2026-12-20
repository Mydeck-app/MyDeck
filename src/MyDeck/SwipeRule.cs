using System;
using System.Collections.Generic;

namespace MyDeck
{
    /// PC 버튼판을 마우스로 밀어 넘기기: 어디까지 밀면 넘어가는지 (폰에서 손가락으로 미는 만큼이면 넘어가게)
    static class SwipeRule
    {
        public const double Far = 90, Fast = .3;   // px, px/ms

        /// 손을 뗄 때 속도 (px/ms): 마지막 0.1초 동안. 마우스가 1초에 몇 번 움직임을 보내든 같게
        public static double Speed(List<(double x, double t)> hist, double now)
        {
            if (hist.Count < 2 || now - hist[^1].t > 100) return 0;   // 멈췄다가 뗌
            var b = hist[^1];
            var a = hist.Find(h => b.t - h.t <= 100);
            return b.t - a.t >= 4 ? (b.x - a.x) / (b.t - a.t) : 0;
        }

        public static void Add(List<(double x, double t)> hist, double x, double t)
        {
            hist.Add((x, t));
            int old = hist.FindIndex(h => t - h.t <= 150);
            if (old > 0) hist.RemoveRange(0, old);
        }

        /// 1: 다음, -1: 이전, 0: 제자리. 밀다가 반대로 튕기면 제자리
        public static int Dir(double x, double speed, double width, bool prev, bool next)
        {
            double far = Math.Min(Far, width * .25);
            if (next && x < 0 && speed < Fast && (x < -far || speed < -Fast)) return 1;
            if (prev && x > 0 && speed > -Fast && (x > far || speed > Fast)) return -1;
            return 0;
        }
    }
}
