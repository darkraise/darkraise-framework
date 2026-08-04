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
    /// <summary>Free space left around the graph, as a fraction of the viewport. Defaults to 10%.</summary>
    [ThemeExempt("fit-view free-space ratio is a graph-fit algorithm parameter, not themed UI chrome padding")]
    public float Padding { get; init; } = 0.1f;
}
