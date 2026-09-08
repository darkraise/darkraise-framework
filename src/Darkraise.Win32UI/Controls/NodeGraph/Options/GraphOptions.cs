namespace Darkraise.Win32UI.Controls;

/// <summary>
/// Every knob a consumer turns to decide what kind of diagram tool a <see cref="NodeGraph"/>
/// behaves like, grouped by concern. Presets are factories returning a populated instance —
/// inspect one, assign it, then override what you like.
/// <para/>
/// Assigning to <see cref="NodeGraph.Options"/> replaces the whole instance, so anything the caller
/// had already set on the graph goes with it. When a graph is being built rather than reconfigured,
/// hand the instance to the builder instead — <c>View.NodeGraph(GraphOptions.DrawIo())</c> takes it
/// at construction, where a later fluent call refines the preset rather than being discarded by it.
/// <para/>
/// An instance belongs to one graph at a time. The groups carry a single change subscription, so a
/// second graph taking the same instance would take that subscription with it and leave the first
/// silently unbound. Assigning a bound instance to another control therefore throws; give the
/// second control its own instance — call the preset factory again. An instance is released as soon
/// as its control is given a different one, and may then be assigned elsewhere.
/// </summary>
public sealed partial class GraphOptions
{
    private object? _owner;

    public GraphInteractionOptions Interaction { get; } = new();

    public GraphViewportOptions Viewport { get; } = new();

    public GraphEdgeOptions Edges { get; } = new();

    public GraphNodeOptions Nodes { get; } = new();

    public GraphChromeOptions Chrome { get; } = new();

    public GraphToolbarOptions Toolbar { get; } = new();

    public GraphCursorOptions Cursors { get; } = new();

    /// <summary>
    /// Claim this instance for one control and route every group's notification to its handler.
    /// Throws when another control already holds it, rather than stealing the subscription.
    /// </summary>
    internal void BindTo(object owner, Action<string> changed)
    {
        if (_owner is not null && !ReferenceEquals(_owner, owner))
            throw new InvalidOperationException(
                "This GraphOptions instance is already assigned to another NodeGraph, and one instance "
                    + "can drive only one graph: sharing it would silently stop the first graph responding "
                    + "to option changes. Give the second graph its own instance — call the preset factory again."
            );

        _owner = owner;
        Subscribe(changed);
    }

    /// <summary>Hand the instance back, so it may be assigned to another control.</summary>
    internal void Release()
    {
        _owner = null;
        Subscribe(null);
    }

    private void Subscribe(Action<string>? changed)
    {
        Interaction.Changed = changed;
        Viewport.Changed = changed;
        Edges.Changed = changed;
        Nodes.Changed = changed;
        Chrome.Changed = changed;
        Toolbar.Changed = changed;
        Cursors.Changed = changed;
    }
}
