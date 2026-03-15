namespace Darkraise.Automation.Types;

/// <summary>
/// Lightweight rectangle structure for automation bounds.
/// </summary>
public readonly record struct AutoRect(int Left, int Top, int Right, int Bottom)
{
    public static readonly AutoRect Empty = default;

    public int Width => Right - Left;
    public int Height => Bottom - Top;
    public int X => Left;
    public int Y => Top;
    public bool IsEmpty => Left == 0 && Top == 0 && Right == 0 && Bottom == 0;
    public AutoPoint Center => new(Left + Width / 2, Top + Height / 2);
    public AutoPoint Location => new(Left, Top);

    public static AutoRect FromXYWH(int x, int y, int width, int height)
        => new(x, y, x + width, y + height);

    public bool Contains(int x, int y)
        => x >= Left && x < Right && y >= Top && y < Bottom;

    public bool Contains(AutoPoint point) => Contains(point.X, point.Y);

    public bool IntersectsWith(AutoRect other)
        => Left < other.Right && Right > other.Left && Top < other.Bottom && Bottom > other.Top;

    public AutoRect Offset(int dx, int dy)
        => new(Left + dx, Top + dy, Right + dx, Bottom + dy);

    public AutoRect Inflate(int dx, int dy)
        => new(Left - dx, Top - dy, Right + dx, Bottom + dy);

    public override string ToString() => $"({Left}, {Top}, {Width}x{Height})";
}
