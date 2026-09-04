namespace Darkraise.Win32UI.Layout.Graph;

/// <summary>An axis-aligned rectangle in graph units.</summary>
public readonly record struct GraphRect(float X, float Y, float Width, float Height)
{
    public float Right => X + Width;

    public float Bottom => Y + Height;

    /// <summary>
    /// Whether two rectangles overlap under the one tolerance every graph geometry predicate uses.
    /// Touching counts, and so does a gap too small to have been meant: the validator treats a
    /// tangency as an intersection so float noise cannot pass off a degenerate drawing as valid.
    /// <para/>
    /// Published because a consumer that has to place rectangles the validator will accept must ask
    /// the same question it will be asked. Answering a stricter one - "do these strictly overlap?" -
    /// puts cards flush against each other and the validator then rejects the result.
    /// </summary>
    public bool Overlaps(GraphRect other)
    {
        float minX = MathF.Min(X, Right);
        float maxX = MathF.Max(X, Right);
        float minY = MathF.Min(Y, Bottom);
        float maxY = MathF.Max(Y, Bottom);
        float otherMinX = MathF.Min(other.X, other.Right);
        float otherMaxX = MathF.Max(other.X, other.Right);
        float otherMinY = MathF.Min(other.Y, other.Bottom);
        float otherMaxY = MathF.Max(other.Y, other.Bottom);
        return minX <= otherMaxX + GraphGeometry.Epsilon
            && otherMinX <= maxX + GraphGeometry.Epsilon
            && minY <= otherMaxY + GraphGeometry.Epsilon
            && otherMinY <= maxY + GraphGeometry.Epsilon;
    }

    public GraphRect Union(GraphRect other)
    {
        float x = MathF.Min(X, other.X);
        float y = MathF.Min(Y, other.Y);
        return new GraphRect(x, y, MathF.Max(Right, other.Right) - x, MathF.Max(Bottom, other.Bottom) - y);
    }
}
