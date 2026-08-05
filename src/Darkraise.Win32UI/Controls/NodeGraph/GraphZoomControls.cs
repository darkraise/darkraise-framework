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
    }

    internal void ZoomInForTests() => _graph.ZoomIn();

    internal void ToggleLockForTests() => ToggleLock();

    private void ToggleLock()
    {
        _graph.Interactive = !_graph.Interactive;
        _lock.Icon = _graph.Interactive ? IconKind.Lock : IconKind.LockOpen;
        _lock.Invalidate();
    }

    private static Button IconButton(IconKind icon, Action onClick) =>
        new()
        {
            Icon = icon,
            Variant = ButtonVariant.Secondary,
            Command = new RelayCommand(onClick),
        };
}
