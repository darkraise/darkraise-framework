namespace Darkraise.Win32UI.Controls;

/// <summary>
/// Every knob a consumer turns to decide what kind of diagram tool a <see cref="NodeGraph"/>
/// behaves like, grouped by concern. Presets are factories returning a populated instance —
/// inspect one, assign it, then override what you like.
/// </summary>
public sealed partial class GraphOptions
{
    public GraphInteractionOptions Interaction { get; } = new();

    public GraphViewportOptions Viewport { get; } = new();

    public GraphEdgeOptions Edges { get; } = new();

    public GraphNodeOptions Nodes { get; } = new();

    public GraphChromeOptions Chrome { get; } = new();

    /// <summary>Routes every group's notification to one handler, which the control installs.</summary>
    internal void Subscribe(Action<string> changed)
    {
        Interaction.Changed = changed;
        Viewport.Changed = changed;
        Edges.Changed = changed;
        Nodes.Changed = changed;
        Chrome.Changed = changed;
    }
}
