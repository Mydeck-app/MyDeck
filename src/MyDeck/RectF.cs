using Vortice;

namespace MyDeck
{
    /// 위치·크기로 적는 네모 (Direct2D는 좌·위·우·아래로 받음)
    readonly struct RectF
    {
        public readonly float X, Y, Width, Height;
        public static readonly RectF Empty = new(0, 0, 0, 0);
        public RectF(float x, float y, float w, float h) { X = x; Y = y; Width = w; Height = h; }
        public float Left => X;
        public float Top => Y;
        public float Right => X + Width;
        public float Bottom => Y + Height;
        public bool Contains(float x, float y) => x >= X && y >= Y && x < X + Width && y < Y + Height;
        public bool Contains(System.Numerics.Vector2 p) => Contains(p.X, p.Y);
        public static implicit operator System.Drawing.RectangleF(RectF r) => new(r.X, r.Y, r.Width, r.Height);
        public static implicit operator RawRectF(RectF r) => new(r.X, r.Y, r.X + r.Width, r.Y + r.Height);
        public override string ToString() => $"{X},{Y} {Width}x{Height}";
    }
}
