namespace Darkraise.Win32UI.Controls;

using Darkraise.Mvvm;
using Darkraise.Win32UI.Controls.LayoutPrimitives;

/// <summary>
/// Zoom in, zoom out, fit view and an interactivity lock. Every button drives public NodeGraph
/// API that Spec 1 already shipped, so this control owns layout and nothing else.
/// </summary>
internal sealed class GraphZoomControls : Stack
{
    private readonly NodeGraph _graph;
    private readonly Button _lock;

    internal GraphZoomControls(NodeGraph graph)
    {
        _graph = graph;
        // Stack is vertical by default. StackOrientation is `private protected virtual`, NOT an
        // assignable property — horizontal stacking is the separate `Inline` subclass.
        Gap = StackGap.Xs;

        Add(IconButton(IconKind.Plus, () => _graph.ZoomIn()));
        Add(IconButton(IconKind.Minus, () => _graph.ZoomOut()));
        Add(IconButton(IconKind.Maximize, () => _graph.FitView()));
        _lock = IconButton(IconKind.Lock, ToggleLock);
        Add(_lock);

        // The cluster can be switched on long after the graph was locked, and the Interactive
        // setter's own sync call found nothing to talk to back then. Read the current state rather
        // than trusting the glyph the button was built with.
        SyncLockIcon();
    }

    /// <summary>
    /// Called by the option change router when <c>Interaction.Interactive</c> moves, not only from
    /// this button, so a programmatic lock cannot leave the icon showing the opposite state.
    /// </summary>
    internal void SyncLockIcon()
    {
        _lock.Icon = _graph.Options.Interaction.Interactive ? IconKind.Lock : IconKind.LockOpen;
        _lock.Invalidate();
    }

    private void ToggleLock() => _graph.Options.Interaction.Interactive = !_graph.Options.Interaction.Interactive;

    private static Button IconButton(IconKind icon, Action onClick) =>
        new()
        {
            Icon = icon,
            Variant = ButtonVariant.Secondary,
            Command = new RelayCommand(onClick),
        };
}
