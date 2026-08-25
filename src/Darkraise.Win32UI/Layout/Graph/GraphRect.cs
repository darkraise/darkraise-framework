namespace Darkraise.Win32UI.Layout.Graph;

/// <summary>An axis-aligned rectangle in graph units.</summary>
public readonly record struct GraphRect(float X, float Y, float Width, float Height)
{
    public float Right => X + Width;

    public float Bottom => Y + Height;

    public GraphRect Union(GraphRect other)
    {
        float x = MathF.Min(X, other.X);
        float y = MathF.Min(Y, other.Y);
        return new GraphRect(x, y, MathF.Max(Right, other.Right) - x, MathF.Max(Bottom, other.Bottom) - y);
    }
}
