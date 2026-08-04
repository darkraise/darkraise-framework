namespace Darkraise.Win32UI.Controls;

using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;

/// <summary>
/// Hosts one <see cref="GraphNode"/>'s content. Its own bounds are the node's screen rectangle,
/// rounded once; its children are always arranged at the node's logical size and scaled to the
/// viewport zoom by <see cref="GetChildRenderTransform"/>, so zooming never re-lays-out content.
/// </summary>
internal sealed class GraphNodeHost : ContainerControl
{
    internal GraphNodeHost(GraphNode node)
    {
        Node = node;
        UsesBoxModel = true;
        IsVisualNode = true;
    }

    internal GraphNode Node { get; }

    private float _zoom = 1f;

    private float _logicalWidth;

    private float _logicalHeight;

    internal override ChildRenderTransform? GetChildRenderTransform() => new(_zoom, _zoom, 0f, 0f);

    internal void InvalidateBoxStyleForSelection() => InvalidateBoxStyle(animate: false, StateChangeKind.Toggle);

    protected internal override void OnMouseDown(MouseButton button, int x, int y) =>
        (Parent as NodeGraph)?.OnHostPressed(this, button, x, y);

    /// <summary>Recompute this host's screen rectangle from the model. Rounds exactly once.</summary>
    internal void SyncBounds(NodeGraph graph)
    {
        _zoom = graph.Viewport.Zoom;
        float previousWidth = _logicalWidth;
        float previousHeight = _logicalHeight;
        _logicalWidth = Node.EffectiveWidth;
        _logicalHeight = Node.EffectiveHeight;

        // Content is added before its logical size is known, so it would otherwise stay
        // arranged at 0 x 0 forever in production.
        if (_logicalWidth != previousWidth || _logicalHeight != previousHeight)
            PerformLayout();

        var origin = graph.GraphToScreen(Node.X, Node.Y);
        X = (int)MathF.Round(origin.X);
        Y = (int)MathF.Round(origin.Y);
        Width = (int)MathF.Round(_logicalWidth * _zoom);
        Height = (int)MathF.Round(_logicalHeight * _zoom);
        Visible = Node.Visible;
    }

    /// <summary>
    /// Children occupy the node's logical box, never the scaled one — the child render transform
    /// does the scaling at paint time.
    /// </summary>
    public override void PerformLayout()
    {
        int w = (int)MathF.Round(_logicalWidth);
        int h = (int)MathF.Round(_logicalHeight);
        foreach (var child in Children)
            child.ArrangeOverride(new Rectangle(0, 0, w, h));
    }

    protected override BoxStyle ComputeBoxStyle() =>
        new()
        {
            Background = Tokens.SurfaceRaised,
            BorderColor = Node.Selected ? Tokens.Primary.Base : Tokens.Border,
            BorderWidth = Node.Selected ? 2f : 1f,
            Radius = new CornerRadius(Tokens.RadiusMd),
            ClipChildren = true,
        };
}
