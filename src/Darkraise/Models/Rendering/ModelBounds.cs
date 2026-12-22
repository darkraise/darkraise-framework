using System.Numerics;

namespace Darkraise.Models.Rendering;

/// <summary>An axis-aligned box; <see cref="Empty"/> holds no point.</summary>
/// <param name="Min">The smallest coordinate on each axis.</param>
/// <param name="Max">The largest coordinate on each axis.</param>
public readonly record struct ModelBounds(Vector3 Min, Vector3 Max)
{
    /// <summary>The box that holds no point: including a point makes the box of that point.</summary>
    public static ModelBounds Empty { get; } = new(new Vector3(float.PositiveInfinity), new Vector3(float.NegativeInfinity));

    /// <summary>Whether the box holds no point.</summary>
    public bool IsEmpty => Min.X > Max.X || Min.Y > Max.Y || Min.Z > Max.Z;

    /// <summary>The box's centre.</summary>
    public Vector3 Center => (Min + Max) / 2;

    /// <summary>The box's extent on each axis.</summary>
    public Vector3 Size => Max - Min;

    /// <summary>The smallest box holding this one and <paramref name="point"/>.</summary>
    public ModelBounds Include(Vector3 point) => new(Vector3.Min(Min, point), Vector3.Max(Max, point));

    /// <summary>The smallest box holding this one and <paramref name="other"/>.</summary>
    public ModelBounds Include(ModelBounds other) =>
        other.IsEmpty ? this : new(Vector3.Min(Min, other.Min), Vector3.Max(Max, other.Max));

    /// <summary>The box's eight corners; none when it is empty.</summary>
    public IEnumerable<Vector3> Corners()
    {
        if (IsEmpty)
            yield break;
        for (int i = 0; i < 8; i++)
            yield return new Vector3((i & 1) == 0 ? Min.X : Max.X, (i & 2) == 0 ? Min.Y : Max.Y, (i & 4) == 0 ? Min.Z : Max.Z);
    }

    /// <summary>The smallest box holding this box's corners transformed by <paramref name="transform"/> (row vectors).</summary>
    public ModelBounds Transform(Matrix4x4 transform)
    {
        ModelBounds result = Empty;
        foreach (Vector3 corner in Corners())
            result = result.Include(Vector3.Transform(corner, transform));
        return result;
    }
}
