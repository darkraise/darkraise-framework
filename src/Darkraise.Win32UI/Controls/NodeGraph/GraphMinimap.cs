namespace Darkraise.Win32UI.Controls;

using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

/// <summary>
/// A scaled overview of the graph with the current viewport outlined. Paints one rectangle per
/// visible node and no edges, matching xyflow — which is what keeps a repaint cheap enough to run
/// on every pan frame.
/// </summary>
internal sealed class GraphMinimap : Control
{
    [ThemeExempt("minimap panel size in logical units - chrome geometry, not a themed spacing step")]
    private const int DefaultWidth = 180;

    [ThemeExempt("minimap panel size in logical units")]
    private const int DefaultHeight = 120;

    // Named FitPadding, not Padding — Control already declares a public Padding property (the box
    // model's inner spacing), and a same-named internal const here would silently hide it (CS0108).
    [ThemeExempt("free space around the fitted graph inside the minimap, as a fraction")]
    internal const float FitPadding = 0.1f;

    private readonly NodeGraph _graph;
    private float _scale = 1f;
    private float _offsetX;
    private float _offsetY;
    private bool _dragging;

    internal GraphMinimap(NodeGraph graph)
    {
        _graph = graph;
        IsVisualNode = true;
        UsesBoxModel = true;
        Width = DefaultWidth;
        Height = DefaultHeight;
        Cursor = graph.Options.Cursors.Minimap.Type;
        CustomCursor = graph.Options.Cursors.Minimap.Custom;
    }

    internal int NodeRectCountForTests { get; private set; }

    internal int ViewportRectCountForTests { get; private set; }

    protected override BoxStyle ComputeBoxStyle() =>
        new()
        {
            Background = Tokens.SurfaceSunken,
            BorderColor = Tokens.Border,
            BorderWidth = 1f,
            Radius = new CornerRadius(Tokens.RadiusMd),
        };

    /// <summary>
    /// The border the box model draws. Content is painted inside it, so the fit and the input
    /// mapping have to agree about it — folding it into the offsets here rather than adding it at
    /// paint time is what keeps a click landing on what it looks like it hits.
    /// </summary>
    internal const float ContentInset = 1f;

    /// <summary>Recompute the fit. Mirrors FitView's bounds maths rather than duplicating intent.</summary>
    private void RecomputeScale()
    {
        float minX = float.MaxValue,
            minY = float.MaxValue,
            maxX = float.MinValue,
            maxY = float.MinValue;

        foreach (var node in _graph.Nodes)
        {
            if (!node.Visible)
                continue;
            var bounds = _graph.VisualBounds(node);
            minX = MathF.Min(minX, bounds.X);
            minY = MathF.Min(minY, bounds.Y);
            maxX = MathF.Max(maxX, bounds.Right);
            maxY = MathF.Max(maxY, bounds.Bottom);
        }

        if (minX > maxX)
        {
            _scale = 1f;
            _offsetX = _offsetY = ContentInset;
            return;
        }

        float boundsW = MathF.Max(maxX - minX, 1f);
        float boundsH = MathF.Max(maxY - minY, 1f);
        float contentW = MathF.Max(Width - 2f * ContentInset, 1f);
        float contentH = MathF.Max(Height - 2f * ContentInset, 1f);
        float availableW = contentW * (1f - 2f * FitPadding);
        float availableH = contentH * (1f - 2f * FitPadding);
        _scale = MathF.Min(availableW / boundsW, availableH / boundsH);
        _offsetX = ContentInset + contentW / 2f - (minX + maxX) / 2f * _scale;
        _offsetY = ContentInset + contentH / 2f - (minY + maxY) / 2f * _scale;
    }

    /// <summary>
    /// Maps using whatever <see cref="_scale"/>/<see cref="_offsetX"/>/<see cref="_offsetY"/> are
    /// currently in effect, without recomputing them. <see cref="OnPaintContent"/> calls
    /// <see cref="RecomputeScale"/> exactly once per frame and then reuses this for every node plus
    /// the viewport rectangle — recomputing per call would make a repaint of N nodes redo the
    /// O(N) bounds scan N times over, an O(N²) cost that runs on every pan.
    /// </summary>
    private GraphPoint MapToMinimap(GraphPoint p) => new(p.X * _scale + _offsetX, p.Y * _scale + _offsetY);

    /// <summary>
    /// Recomputes the scale before mapping. Safe for the low call-rate, possibly-stale-scale
    /// callers outside a paint — external consumers and the drag handler — but never call this
    /// from inside <see cref="OnPaintContent"/>'s per-node loop; use <see cref="MapToMinimap"/> there.
    /// </summary>
    internal GraphPoint GraphToMinimap(GraphPoint p)
    {
        RecomputeScale();
        return MapToMinimap(p);
    }

    internal GraphPoint MinimapToGraph(float x, float y)
    {
        RecomputeScale();
        return new GraphPoint((x - _offsetX) / _scale, (y - _offsetY) / _scale);
    }

    protected internal override void OnPaintContent(IDrawingContext ctx, Rectangle contentArea)
    {
        RecomputeScale();
        NodeRectCountForTests = 0;
        ViewportRectCountForTests = 0;

        foreach (var node in _graph.Nodes)
        {
            if (!node.Visible)
                continue;
            var bounds = _graph.VisualBounds(node);
            var topLeft = MapToMinimap(new GraphPoint(bounds.X, bounds.Y));
            ctx.FillRectangle(
                topLeft.X,
                topLeft.Y,
                bounds.Width * _scale,
                bounds.Height * _scale,
                node.Selected ? Tokens.Primary.Base : Tokens.Border
            );
            NodeRectCountForTests++;
        }

        var viewTopLeft = _graph.ScreenToGraph(0f, 0f);
        var viewBottomRight = _graph.ScreenToGraph(_graph.Width, _graph.Height);
        var a = MapToMinimap(viewTopLeft);
        var b = MapToMinimap(viewBottomRight);
        ctx.DrawRectangle(a.X, a.Y, b.X - a.X, b.Y - a.Y, Tokens.Primary.Base, 1f);
        ViewportRectCountForTests++;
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

    /// <summary>Put the graph point under the minimap cursor at the centre of the canvas.</summary>
    private void CentreOn(int x, int y)
    {
        var target = MinimapToGraph(x, y);
        float zoom = _graph.Viewport.Zoom;
        _graph.SetViewport(new GraphViewport(_graph.Width / 2f - target.X * zoom, _graph.Height / 2f - target.Y * zoom, zoom));
    }
}
