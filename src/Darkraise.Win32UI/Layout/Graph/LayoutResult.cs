namespace Darkraise.Win32UI.Layout.Graph;

using Darkraise.Win32UI.Controls;

/// <summary>
/// Positions of the anchors (top-left corners) and the metrics of the drawing. A non-null
/// <see cref="Refusal"/> means the order constraints could not be satisfied; then
/// <see cref="Positions"/> is empty and nothing should be applied.
/// </summary>
public sealed record LayoutResult(IReadOnlyDictionary<string, GraphPoint> Positions, LayoutMetrics Metrics, string? Refusal = null)
{
    private static readonly IReadOnlyDictionary<string, GraphPoint> None = new Dictionary<string, GraphPoint>();

    /// <summary>The deterministic organic bodies that placement must preserve as units.</summary>
    public IReadOnlyList<LayoutRigidGroup> RigidGroups { get; init; } = [];

    public bool Applied => Refusal is null;

    public static LayoutResult Refused(string reason)
    {
        ArgumentException.ThrowIfNullOrEmpty(reason);
        return new LayoutResult(None, LayoutMetrics.Empty, reason);
    }
}
