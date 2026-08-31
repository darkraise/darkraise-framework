namespace Darkraise.Win32UI.Controls;

using Darkraise.Win32UI.Theming;

/// <summary>
/// The canvas viewport: <c>screen = graph * Zoom + (X, Y)</c>. Mirrors xyflow's
/// <c>[tx, ty, k]</c> transform.
/// </summary>
public readonly record struct GraphViewport(float X, float Y, float Zoom)
{
    public static GraphViewport Identity => new(0f, 0f, 1f);
}

/// <summary>Options for <see cref="NodeGraph.FitView"/>.</summary>
public sealed class FitViewOptions
{
    /// <summary>
    /// Free space left around the graph on EACH side, as a fraction of the viewport. A fit is meant
    /// to fill the canvas, so this is deliberately thin — enough to keep a selection ring, a node
    /// shadow or an outside caption off the frame, and no more. It is doubled in the arithmetic
    /// (both sides), so the default gives the graph 92% of each axis.
    /// </summary>
    [ThemeExempt("fit-view free-space ratio is a graph-fit algorithm parameter, not themed UI chrome padding")]
    public float Padding { get; init; } = 0.04f;
}
