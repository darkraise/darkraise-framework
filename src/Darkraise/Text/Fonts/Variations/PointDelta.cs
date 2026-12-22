namespace Darkraise.Text.Fonts.Variations;

// How far a point moves.
internal readonly record struct PointDelta(float X, float Y)
{
    public static PointDelta operator +(PointDelta a, PointDelta b) => new(a.X + b.X, a.Y + b.Y);

    public static PointDelta operator *(PointDelta delta, float scale) => new(delta.X * scale, delta.Y * scale);
}
