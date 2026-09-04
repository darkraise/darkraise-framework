namespace Darkraise.Win32UI.Layout.Graph;

/// <summary>
/// How a result reads, counted on its final geometry. <see cref="Crossings"/> and
/// <see cref="Occlusions"/> follow the step-shaped path (out of the source's exit side, across to
/// the gap before the target, into the target's entry side); <see cref="StraightCrossings"/>
/// follows centre-to-centre lines. <see cref="Repaired"/> is how many anchors the order repair
/// had to move — zero for a layout that is order-safe by construction.
/// </summary>
public sealed record LayoutMetrics(
    int Crossings,
    int StraightCrossings,
    int Occlusions,
    float Width,
    float Height,
    float EdgeLength,
    int Repaired
)
{
    public static LayoutMetrics Empty { get; } = new(0, 0, 0, 0f, 0f, 0f, 0);
}
