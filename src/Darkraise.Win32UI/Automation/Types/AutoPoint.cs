namespace Darkraise.Win32UI.Automation.Types;

/// <summary>
/// Lightweight point structure for automation coordinates.
/// </summary>
public readonly record struct AutoPoint(int X, int Y)
{
    public static readonly AutoPoint Empty = default;

    public bool IsEmpty => X == 0 && Y == 0;

    public AutoPoint Offset(int dx, int dy) => new(X + dx, Y + dy);

    public static AutoPoint operator +(AutoPoint a, AutoPoint b) => new(a.X + b.X, a.Y + b.Y);

    public static AutoPoint operator -(AutoPoint a, AutoPoint b) => new(a.X - b.X, a.Y - b.Y);

    public override string ToString() => $"({X}, {Y})";
}
