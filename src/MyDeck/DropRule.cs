using System;
using System.Text.Json.Nodes;

namespace MyDeck
{
    /// 버튼을 옮겨 놓을 때: 다른 버튼 한가운데면 둘이 맞바꾸고, 옆쪽(버튼 사이)이면 그 자리에 끼워 넣고 한 칸씩 밀림. 웹 dropRule과 같음
    static class DropRule
    {
        /// 칸 양옆 이만큼(0~1)은 '버튼 사이'
        public const double Side = 0.25;

        /// cell: 들고 있는 버튼 가운데가 놓인 칸, fx: 그 칸 안 가로 자리(0~1), from: 원래 칸(다른 화면에서 왔으면 -1)
        /// has(칸): 화면에 있는 칸인지, used(칸): 버튼이 있는지, sameRow: 같은 줄인지
        public static (int to, bool empty, bool swap) At(int cell, double fx, int from, Func<int, bool> has, Func<int, bool> used, Func<int, int, bool> sameRow)
        {
            if (cell == from) return (from, false, false);
            if (!used(cell)) return (cell, true, false);
            if (fx >= Side && fx <= 1 - Side) return (cell, false, true);
            bool left = fx < Side;
            int b = left ? cell : cell + 1, side = left ? cell - 1 : cell + 1;   // b: 이 칸 앞에 끼움
            if (from >= 0 && (b == from || b - 1 == from)) return (from, false, false);   // 바로 옆 = 제자리
            if (has(side) && !used(side) && sameRow(side, cell)) return (side, true, false);   // 옆이 빈 칸이면 거기로
            if (from >= 0 && from < b) return (b - 1, false, false);
            return !has(b) ? (cell, false, true) : (b, !used(b), false);
        }

        /// from 칸의 버튼을 to 칸에 놓을 때 pos 칸의 버튼이 갈 자리. 빈 칸에 넣으면 아무도 안 움직임
        public static int NewPos(int pos, int from, int to, bool empty, bool swap)
        {
            if (to < 0 || to == from || empty) return pos;
            if (swap) return pos == to ? from : pos;
            if (from < to && pos > from && pos <= to) return pos - 1;
            if (from > to && pos >= to && pos < from) return pos + 1;
            return pos;
        }

        /// 같은 화면 안에서 설정의 버튼 자리 바꾸기
        public static void Move(JsonObject keys, int from, int to, bool empty, bool swap)
        {
            if (from == to || keys[from.ToString()] is not JsonObject moving) return;
            var rest = new System.Collections.Generic.List<(int pos, JsonNode key)>();
            foreach (var kv in System.Linq.Enumerable.ToList(keys))
                if (int.TryParse(kv.Key, out var p) && p != from && NewPos(p, from, to, empty, swap) is var np && np != p) { keys.Remove(kv.Key); rest.Add((np, kv.Value)); }
            keys.Remove(from.ToString());
            foreach (var (p, k) in rest) keys[p.ToString()] = k;
            keys[to.ToString()] = moving;
        }
    }
}
