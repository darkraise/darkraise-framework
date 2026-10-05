namespace Darkraise.Imaging.Primitives;

public readonly record struct SizeI(int Width, int Height);

public readonly record struct PointI(int X, int Y);

public readonly record struct PointD(double X, double Y);

public readonly record struct RectI(int X, int Y, int Width, int Height)
{
    public int Right => X + Width;
    public int Bottom => Y + Height;
    public bool IsEmpty => Width <= 0 || Height <= 0;

    public bool Contains(PointI p) => p.X >= X && p.X < Right && p.Y >= Y && p.Y < Bottom;

    public static RectI Intersect(RectI a, RectI b)
    {
        int x = Math.Max(a.X, b.X),
            y = Math.Max(a.Y, b.Y);
        int r = Math.Min(a.Right, b.Right),
            btm = Math.Min(a.Bottom, b.Bottom);
        return r > x && btm > y ? new RectI(x, y, r - x, btm - y) : default;
    }

    public static RectI Union(RectI a, RectI b)
    {
        if (a.IsEmpty)
            return b;
        if (b.IsEmpty)
            return a;
        int x = Math.Min(a.X, b.X),
            y = Math.Min(a.Y, b.Y);
        return new RectI(x, y, Math.Max(a.Right, b.Right) - x, Math.Max(a.Bottom, b.Bottom) - y);
    }
}

public readonly record struct RectD(double X, double Y, double Width, double Height);

public readonly record struct SizeD(double Width, double Height);
