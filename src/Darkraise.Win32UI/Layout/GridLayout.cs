namespace Darkraise.Win32UI.Layout;

public enum GridSizeMode
{
    Auto,
    Star,
    Pixel,
}

public record GridDefinition(GridSizeMode Mode, float Value = 1f)
{
    public static GridDefinition Auto => new(GridSizeMode.Auto);

    public static GridDefinition Star(float weight = 1f) => new(GridSizeMode.Star, weight);

    public static GridDefinition Pixel(float size) => new(GridSizeMode.Pixel, size);
}

public class GridLayout : ILayoutManager
{
    public List<GridDefinition> RowDefinitions { get; } = [];
    public List<GridDefinition> ColumnDefinitions { get; } = [];

    private readonly Dictionary<Controls.Control, (int Row, int Col, int RowSpan, int ColSpan)> _positions = [];

    public void SetPosition(Controls.Control control, int row, int col, int rowSpan = 1, int colSpan = 1) =>
        _positions[control] = (row, col, rowSpan, colSpan);

    public (int Row, int Col, int RowSpan, int ColSpan) GetPosition(Controls.Control control) =>
        _positions.GetValueOrDefault(control, (0, 0, 1, 1));

    public Size Measure(IReadOnlyList<Controls.Control> children, Size available, Padding padding)
    {
        var area = new Size(available.Width - padding.Horizontal, available.Height - padding.Vertical);

        var colWidths = CalculateSizes(ColumnDefinitions, area.Width, area.Height, children, isRow: false);
        var rowHeights = CalculateSizes(RowDefinitions, area.Height, area.Width, children, isRow: true, colWidths);

        int totalWidth = SafeTotal(colWidths.Sum(), padding.Horizontal);
        int totalHeight = SafeTotal(rowHeights.Sum(), padding.Vertical);

        return new Size(totalWidth, totalHeight);
    }

    // A Star track's own hug measure is the only way this float sum could ever approach int.MaxValue
    // (see the unbounded fallback in CalculateSizes below); clamp before the cast instead of letting an
    // unchecked (int) conversion of an out-of-range float wrap to int.MinValue.
    private static int SafeTotal(float sum, int extra)
    {
        if (sum <= 0f)
            return extra;
        if (sum >= int.MaxValue - extra)
            return int.MaxValue;
        return (int)sum + extra;
    }

    public void Arrange(IReadOnlyList<Controls.Control> children, Rectangle bounds, Padding padding)
    {
        var area = new Rectangle(
            bounds.X + padding.Left,
            bounds.Y + padding.Top,
            bounds.Width - padding.Horizontal,
            bounds.Height - padding.Vertical
        );

        var colWidths = CalculateSizes(ColumnDefinitions, area.Width, area.Height, children, isRow: false);
        var rowHeights = CalculateSizes(RowDefinitions, area.Height, area.Width, children, isRow: true, colWidths);

        var colEdges = BuildEdges(colWidths, area.X);
        var rowEdges = BuildEdges(rowHeights, area.Y);

        foreach (var child in children)
        {
            if (!child.Visible)
                continue;

            var (row, col, rowSpan, colSpan) = GetPosition(child);

            int colStart = Math.Clamp(col, 0, colEdges.Length - 1);
            int colEnd = Math.Clamp(col + colSpan, 0, colEdges.Length - 1);
            int rowStart = Math.Clamp(row, 0, rowEdges.Length - 1);
            int rowEnd = Math.Clamp(row + rowSpan, 0, rowEdges.Length - 1);

            int x = colEdges[colStart];
            int y = rowEdges[rowStart];
            int w = colEdges[colEnd] - x;
            int h = rowEdges[rowEnd] - y;

            child.ArrangeOverride(MarginMath.Deflate(new Rectangle(x, y, w, h), child.Margin));
        }
    }

    // Each interior edge is rounded exactly once and stored in a shared array, so a cell's right edge
    // is always the literal same int as its neighbor's left edge — no per-cell truncation to disagree;
    // the final edge anchors to the rounded SUM of all tracks (not the container's own extent), so a
    // lone Auto/Pixel track still sizes to its content instead of being stretched to fill the area.
    //
    // The anchored final edge is computed independently of the cumulative interior edges (round(sum) vs.
    // a chain of round(size)), so pathological sub-pixel star weights can round the interior chain PAST
    // the anchor (e.g. many tracks at x.5px each rounding up) — clamping every edge to at least the
    // previous one keeps the array monotonic non-decreasing, which guarantees every cell (and every span,
    // since a span's width is just a difference of two edges in the same array) has a non-negative width.
    private static int[] BuildEdges(float[] sizes, int origin)
    {
        var edges = new int[sizes.Length + 1];
        edges[0] = origin;
        float sum = 0f;
        for (int i = 0; i < sizes.Length; i++)
        {
            sum += sizes[i];
            int candidate = i < sizes.Length - 1 ? edges[i] + (int)MathF.Round(sizes[i]) : origin + (int)MathF.Round(sum);
            edges[i + 1] = Math.Max(candidate, edges[i]);
        }
        return edges;
    }

    private float[] CalculateSizes(
        List<GridDefinition> definitions,
        int totalSize,
        int crossBudget,
        IReadOnlyList<Controls.Control> children,
        bool isRow,
        float[]? crossSizes = null
    )
    {
        if (definitions.Count == 0)
            return [totalSize];

        // Under an unbounded budget (a hug-measuring ancestor) `totalSize` is ~int.MaxValue — a Star
        // track has no natural total to claim a share of, so it falls back to Auto-style sizing below
        // instead of the second pass dividing an unbounded `remaining` across weights.
        bool unbounded = totalSize >= int.MaxValue / 2;

        var sizes = new float[definitions.Count];
        var remaining = (float)totalSize;
        var totalStarWeight = 0f;

        // First pass: pixel and auto sizes (and, when unbounded, star sizes too — see below)
        for (int i = 0; i < definitions.Count; i++)
        {
            var def = definitions[i];
            switch (def.Mode)
            {
                case GridSizeMode.Pixel:
                    sizes[i] = def.Value;
                    remaining -= def.Value;
                    break;

                case GridSizeMode.Auto:
                    var maxSize = 0f;
                    foreach (var child in children)
                    {
                        if (!child.Visible)
                            continue;
                        var pos = GetPosition(child);
                        var idx = isRow ? pos.Row : pos.Col;
                        if (idx == i)
                        {
                            float cross = crossSizes is null ? crossBudget : crossSizes.Skip(pos.Col).Take(pos.ColSpan).Sum();
                            var constraint = isRow ? new Size((int)cross, (int)remaining) : new Size((int)remaining, (int)cross);
                            var margin = child.Margin;
                            var desired = MarginMath.Grow(child.Measure(MarginMath.Shrink(constraint, margin)), margin);
                            maxSize = Math.Max(maxSize, isRow ? desired.Height : desired.Width);
                        }
                    }
                    sizes[i] = maxSize;
                    remaining -= maxSize;
                    break;

                case GridSizeMode.Star:
                    if (unbounded)
                    {
                        var maxStarSize = 0f;
                        foreach (var child in children)
                        {
                            if (!child.Visible)
                                continue;
                            var pos = GetPosition(child);
                            var idx = isRow ? pos.Row : pos.Col;
                            if (idx == i)
                            {
                                float cross = crossSizes is null ? crossBudget : crossSizes.Skip(pos.Col).Take(pos.ColSpan).Sum();
                                var constraint = isRow ? new Size((int)cross, int.MaxValue) : new Size(int.MaxValue, (int)cross);
                                var margin = child.Margin;
                                var desired = MarginMath.Grow(child.Measure(MarginMath.Shrink(constraint, margin)), margin);
                                maxStarSize = Math.Max(maxStarSize, isRow ? desired.Height : desired.Width);
                            }
                        }
                        sizes[i] = maxStarSize;
                    }
                    else
                    {
                        totalStarWeight += def.Value;
                    }
                    break;
            }
        }

        // Second pass: distribute remaining space to star sizes (skipped when unbounded — those sizes
        // were already resolved above).
        if (!unbounded && totalStarWeight > 0 && remaining > 0)
        {
            for (int i = 0; i < definitions.Count; i++)
            {
                if (definitions[i].Mode == GridSizeMode.Star)
                    sizes[i] = remaining * (definitions[i].Value / totalStarWeight);
            }
        }

        return sizes;
    }
}
