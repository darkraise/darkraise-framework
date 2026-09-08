namespace Darkraise.Win32UI.Controls;

using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;

internal sealed class MinimapResizeGrip : Control
{
    private readonly NodeGraph _graph;
    private readonly Tooltip _tip;
    private bool _resizing;
    private float _startX,
        _startY;
    private int _startWidth,
        _startHeight;

    internal MinimapResizeGrip(NodeGraph graph)
    {
        _graph = graph;
        Width = Height = 16;
        IsVisualNode = true;
        UsesBoxModel = true;
        _tip = new Tooltip { Target = this, Text = "Resize minimap" };
    }

    internal bool GrowsRight =>
        _graph.Options.Chrome.MinimapPosition is GraphPanelPosition.TopLeft or GraphPanelPosition.BottomLeft;
    internal bool GrowsDown =>
        _graph.Options.Chrome.MinimapPosition
            is GraphPanelPosition.TopLeft
                or GraphPanelPosition.TopCenter
                or GraphPanelPosition.TopRight;

    protected internal override void OnPaintContent(IDrawingContext ctx, Rectangle area)
    {
        for (int i = 0; i < 3; i++)
        {
            float x = GrowsRight ? Width - 4 - i * 4 : 2 + i * 4;
            float y = GrowsDown ? Height - 4 - i * 4 : 2 + i * 4;
            ctx.FillRectangle(x, y, 2, 2, Tokens.ForegroundMuted);
        }
    }

    protected internal override void OnMouseDown(MouseButton button, int x, int y)
    {
        if (button != MouseButton.Left)
            return;
        (_startX, _startY) = CoordinateMapper.ToWindow(this, x, y);
        _startWidth = _graph.Options.Chrome.MinimapWidth;
        _startHeight = _graph.Options.Chrome.MinimapHeight;
        _resizing = true;
        CaptureMouse();
    }

    protected internal override void OnMouseMove(int x, int y)
    {
        if (!_resizing)
            return;
        var point = CoordinateMapper.ToWindow(this, x, y);
        _graph.Options.Chrome.MinimapWidth = _startWidth + (int)MathF.Round((point.X - _startX) * (GrowsRight ? 1 : -1));
        _graph.Options.Chrome.MinimapHeight = _startHeight + (int)MathF.Round((point.Y - _startY) * (GrowsDown ? 1 : -1));
    }

    protected internal override void OnMouseUp(MouseButton button, int x, int y)
    {
        if (button != MouseButton.Left || !_resizing)
            return;
        Complete();
        ReleaseMouseCapture();
    }

    protected internal override void OnMouseCaptureLost() => Complete();

    private void Complete()
    {
        if (!_resizing)
            return;
        _resizing = false;
        _graph.CompleteMinimapResize();
    }

    protected override void OnDisposing()
    {
        _tip.Dispose();
        base.OnDisposing();
    }
}
