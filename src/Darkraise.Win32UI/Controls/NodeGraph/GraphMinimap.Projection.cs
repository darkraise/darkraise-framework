namespace Darkraise.Win32UI.Controls;

using Darkraise.Win32UI.Theming;

internal sealed partial class GraphMinimap
{
    private long _cachedRevision = -1;
    private int _cachedWidth,
        _cachedHeight;
    private float _cachedInset;
    private ThemeTokens? _cachedTheme;
    private bool _selectionDirty = true;
    private List<MinimapMarker> _markers = [];

    internal int GeometryBuildCountForTests { get; private set; }
    internal IReadOnlyList<MinimapMarker> MarkersForTests => _markers;

    internal void InvalidateSelection() => _selectionDirty = true;

    internal sealed class MinimapMarker(GraphBounds bounds, GraphNode node, int order)
    {
        internal GraphBounds Bounds = bounds;
        internal List<GraphNode> Nodes = [node];
        internal int Order = order;
        internal bool Selected;
        internal string? Label;
        internal int Count => Nodes.Count;
    }

    private void EnsureProjection()
    {
        float inset = _graph.Options.Chrome.MinimapMarkerInset;
        if (
            _cachedRevision != _graph.MinimapGeometryRevision
            || _cachedWidth != Width
            || _cachedHeight != Height
            || _cachedInset != inset
            || !ReferenceEquals(_cachedTheme, Tokens)
        )
        {
            var nodes = _graph
                .Nodes.Where(node => node.Visible)
                .Select(node => (Node: node, Bounds: _graph.VisualBounds(node)))
                .ToArray();
            float minX = 0,
                minY = 0,
                maxX = 1,
                maxY = 1;
            if (nodes.Length > 0)
            {
                minX = nodes.Min(item => item.Bounds.X);
                minY = nodes.Min(item => item.Bounds.Y);
                maxX = nodes.Max(item => item.Bounds.Right);
                maxY = nodes.Max(item => item.Bounds.Bottom);
            }
            float contentW = MathF.Max(Width - 2 * ContentInset, 1);
            float contentH = MathF.Max(Height - 2 * ContentInset, 1);
            _scale = MathF.Min(
                contentW * (1 - 2 * FitPadding) / MathF.Max(maxX - minX, 1),
                contentH * (1 - 2 * FitPadding) / MathF.Max(maxY - minY, 1)
            );
            _offsetX = ContentInset + contentW / 2 - (minX + maxX) / 2 * _scale;
            _offsetY = ContentInset + contentH / 2 - (minY + maxY) / 2 * _scale;

            var cells = new Dictionary<(int X, int Y), HashSet<MinimapMarker>>();
            var groups = new HashSet<MinimapMarker>();
            int order = 0;
            foreach (var (node, bounds) in nodes)
            {
                var center = MapToMinimap(new GraphPoint(bounds.X + bounds.Width / 2, bounds.Y + bounds.Height / 2));
                float width = MathF.Max(1, bounds.Width * _scale - 2 * inset);
                float height = MathF.Max(1, bounds.Height * _scale - 2 * inset);
                var marker = new MinimapMarker(
                    new GraphBounds(center.X - width / 2, center.Y - height / 2, width, height),
                    node,
                    order++
                );
                while (true)
                {
                    var overlaps = new HashSet<MinimapMarker>();
                    foreach (var cell in Cells(marker.Bounds))
                        if (cells.TryGetValue(cell, out var candidates))
                            foreach (var candidate in candidates)
                                if (Intersects(marker.Bounds, candidate.Bounds))
                                    overlaps.Add(candidate);
                    if (overlaps.Count == 0)
                        break;
                    foreach (var other in overlaps)
                    {
                        foreach (var cell in Cells(other.Bounds))
                            cells[cell].Remove(other);
                        groups.Remove(other);
                        marker.Bounds = Union(marker.Bounds, other.Bounds);
                        // Reuse the larger list so a dense cluster does not copy all prior members for every new node.
                        if (marker.Nodes.Count < other.Nodes.Count)
                            (marker.Nodes, other.Nodes) = (other.Nodes, marker.Nodes);
                        marker.Nodes.AddRange(other.Nodes);
                        marker.Order = Math.Min(marker.Order, other.Order);
                    }
                }
                groups.Add(marker);
                foreach (var cell in Cells(marker.Bounds))
                {
                    if (!cells.TryGetValue(cell, out var bucket))
                        cells[cell] = bucket = [];
                    bucket.Add(marker);
                }
            }
            _markers = groups.OrderBy(marker => marker.Order).ToList();
            foreach (var marker in _markers)
                marker.Label = marker.Count > 1 ? marker.Count.ToString(System.Globalization.CultureInfo.InvariantCulture) : null;
            _cachedRevision = _graph.MinimapGeometryRevision;
            _cachedWidth = Width;
            _cachedHeight = Height;
            _cachedInset = inset;
            _cachedTheme = Tokens;
            _selectionDirty = true;
            GeometryBuildCountForTests++;
        }
        if (!_selectionDirty)
            return;
        foreach (var marker in _markers)
            marker.Selected = marker.Nodes.Any(node => node.Selected);
        _selectionDirty = false;
    }

    private static bool Intersects(GraphBounds a, GraphBounds b) =>
        a.X < b.Right && a.Right > b.X && a.Y < b.Bottom && a.Bottom > b.Y;

    private static GraphBounds Union(GraphBounds a, GraphBounds b)
    {
        float x = MathF.Min(a.X, b.X),
            y = MathF.Min(a.Y, b.Y);
        return new GraphBounds(x, y, MathF.Max(a.Right, b.Right) - x, MathF.Max(a.Bottom, b.Bottom) - y);
    }

    private static IEnumerable<(int X, int Y)> Cells(GraphBounds bounds)
    {
        const int cellSize = 16;
        for (int y = (int)MathF.Floor(bounds.Y / cellSize); y <= (int)MathF.Floor(bounds.Bottom / cellSize); y++)
        for (int x = (int)MathF.Floor(bounds.X / cellSize); x <= (int)MathF.Floor(bounds.Right / cellSize); x++)
            yield return (x, y);
    }
}
