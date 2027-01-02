using System.Numerics;
using Darkraise.Models.Rendering;

namespace Darkraise.Models.Inspection;

/// <summary>Small helpers that the measures share.</summary>
internal static class Numbers
{
    /// <summary>
    /// From this share of the model's height on, the way along the ground from the first to the last frame is meant: the
    /// clip carries the figure along. A figure that only sways, or a walk in place that was cut, stays under it.
    /// </summary>
    public const double LeastTravel = 0.25;

    public static bool IsFinite(Vector2 value) => float.IsFinite(value.X) && float.IsFinite(value.Y);

    public static bool IsFinite(Vector3 value) => float.IsFinite(value.X) && float.IsFinite(value.Y) && float.IsFinite(value.Z);

    public static bool IsFinite(Vector4 value) =>
        float.IsFinite(value.X) && float.IsFinite(value.Y) && float.IsFinite(value.Z) && float.IsFinite(value.W);

    public static bool IsFinite(Quaternion value) => IsFinite(new Vector4(value.X, value.Y, value.Z, value.W));

    /// <summary>The node's name, or its number when it has none.</summary>
    public static string NameOf(Model model, int node) =>
        (uint)node < (uint)model.Nodes.Count && model.Nodes[node].Name is { Length: > 0 } name ? name : $"node {node}";

    /// <summary>
    /// The turn from one rotation to the next as an axis times degrees, in the space of the first, the shorter way
    /// round.
    /// </summary>
    public static Vector3 TurnBetween(Quaternion from, Quaternion to)
    {
        Quaternion turn = Quaternion.Conjugate(from) * to;
        var axis = new Vector3(turn.X, turn.Y, turn.Z);
        double sine = axis.Length();
        if (!(sine > 0))
            return Vector3.Zero;
        double degrees = 2 * Math.Atan2(sine, Math.Abs(turn.W)) * 180 / Math.PI;
        return axis * (float)(Math.CopySign(degrees, turn.W) / sine);
    }

    /// <summary>The height of the model at rest, or its longest side when it is flat; 1 when it draws nothing.</summary>
    public static double HeightOf(ModelBounds bounds)
    {
        if (bounds.IsEmpty)
            return 1;
        Vector3 size = bounds.Size;
        double longest = Math.Max(size.X, Math.Max(size.Y, size.Z));
        double height = size.Y > longest * 1e-3 ? size.Y : longest;
        return height > 0 && double.IsFinite(height) ? height : 1;
    }

    /// <summary>The rate a clip is sampled at, checked.</summary>
    public static void CheckRate(double perSecond)
    {
        if (!(perSecond > 0) || !double.IsFinite(perSecond))
            throw new ArgumentOutOfRangeException(nameof(perSecond), "The rate must be above 0.");
    }
}
