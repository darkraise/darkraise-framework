namespace Darkraise.Win32UI.Controls;

using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

internal sealed partial class GraphMinimap : ContainerControl
{
    [ThemeExempt("free space around the fitted graph inside the minimap, as a fraction")]
    internal const float FitPadding = 0.1f;

    internal const float ContentInset = 1f;
    private readonly NodeGraph _graph;
    private readonly MinimapResizeGrip _grip;
    private float _scale = 1f;
    private float _offsetX;
    private float _offsetY;
    private bool _dragging;

    internal GraphMinimap(NodeGraph graph)
    {
        _graph = graph;
        IsVisualNode = true;
        UsesBoxModel = true;
        Width = graph.Options.Chrome.MinimapWidth;
        Height = graph.Options.Chrome.MinimapHeight;
        Cursor = graph.Options.Cursors.Minimap.Type;
        CustomCursor = graph.Options.Cursors.Minimap.Custom;
        _grip = new MinimapResizeGrip(graph);
        Add(_grip);
    }

    internal int NodeRectCountForTests { get; private set; }
    internal int ViewportRectCountForTests { get; private set; }
    internal Control ResizeGripForTests => _grip;

    protected override BoxStyle ComputeBoxStyle() =>
        new()
        {
            Background = Tokens.SurfaceSunken,
            BorderColor = Tokens.Border,
            BorderWidth = 1f,
            Radius = new CornerRadius(Tokens.RadiusMd),
            ClipContent = true,
        };

    public override Size MeasureOverride(Size available) => new(Width, Height);

    public override void PerformLayout()
    {
        _grip.X = _grip.GrowsRight ? Width - _grip.Width - 1 : 1;
        _grip.Y = _grip.GrowsDown ? Height - _grip.Height - 1 : 1;
        _grip.Cursor = _grip.GrowsRight == _grip.GrowsDown ? CursorType.SizeNWSE : CursorType.SizeNESW;
    }

    private GraphPoint MapToMinimap(GraphPoint p) => new(p.X * _scale + _offsetX, p.Y * _scale + _offsetY);

    internal GraphPoint GraphToMinimap(GraphPoint p)
    {
        EnsureProjection();
        return MapToMinimap(p);
    }

    internal GraphPoint MinimapToGraph(float x, float y)
    {
        EnsureProjection();
        return new GraphPoint((x - _offsetX) / _scale, (y - _offsetY) / _scale);
    }

    protected internal override void OnPaintContent(IDrawingContext ctx, Rectangle contentArea)
    {
        if (!Visible)
            return;
        EnsureProjection();
        NodeRectCountForTests = 0;
        ViewportRectCountForTests = 0;
        foreach (var marker in _markers)
        {
            var bounds = marker.Bounds;
            var color = marker.Selected ? Tokens.Primary.Base : Tokens.ForegroundMuted;
            ctx.FillRectangle(bounds.X, bounds.Y, bounds.Width, bounds.Height, color);
            if (marker.Selected)
                ctx.DrawRectangle(bounds.X, bounds.Y, bounds.Width, bounds.Height, Tokens.Foreground, 1f);
            if (marker.Label is { } count)
            {
                float width = MathF.Max(Tokens.FontSizeCaption * count.Length, Tokens.FontSizeCaption * 2);
                float height = Tokens.FontSizeCaption + Tokens.SpacingXs;
                float x = bounds.X + (bounds.Width - width) / 2;
                float y = bounds.Y + (bounds.Height - height) / 2;
                ctx.FillRectangle(x, y, width, height, Tokens.SurfaceSunken);
                ctx.DrawRectangle(x, y, width, height, color, 1f);
                ctx.DrawText(count, Tokens.FontFamily, Tokens.FontSizeCaption, 0, Tokens.Foreground, x, y, width, height, 1, 1);
            }
            NodeRectCountForTests++;
        }
        var a = MapToMinimap(_graph.ScreenToGraph(0, 0));
        var b = MapToMinimap(_graph.ScreenToGraph(_graph.Width, _graph.Height));
        float left = Math.Clamp(a.X, ContentInset, Math.Max(ContentInset, Width - ContentInset));
        float top = Math.Clamp(a.Y, ContentInset, Math.Max(ContentInset, Height - ContentInset));
        float right = Math.Clamp(b.X, ContentInset, Math.Max(ContentInset, Width - ContentInset));
        float bottom = Math.Clamp(b.Y, ContentInset, Math.Max(ContentInset, Height - ContentInset));
        if (right > left && bottom > top)
        {
            ctx.DrawRectangle(left, top, right - left, bottom - top, Tokens.Primary.Base, 1f);
            ViewportRectCountForTests++;
        }
    }

    protected internal override void OnMouseDown(MouseButton button, int x, int y)
    {
        if (button != MouseButton.Left)
            return;
        _dragging = true;
        CaptureMouse();
        CentreOn(x, y);
    }

    protected internal override void OnMouseMove(int x, int y)
    {
        if (_dragging)
            CentreOn(x, y);
    }

    protected internal override void OnMouseUp(MouseButton button, int x, int y)
    {
        if (button != MouseButton.Left || !_dragging)
            return;
        _dragging = false;
        ReleaseMouseCapture();
    }

    protected internal override void OnMouseCaptureLost() => _dragging = false;

    private void CentreOn(int x, int y)
    {
        var target = MinimapToGraph(x, y);
        float zoom = _graph.Viewport.Zoom;
        _graph.SetViewport(new GraphViewport(_graph.Width / 2f - target.X * zoom, _graph.Height / 2f - target.Y * zoom, zoom));
    }
}
