namespace Darkraise.Win32UI.Layout;

/// <summary>
/// Lays children into equally-sized cells, row-major — the WPF
/// <c>UniformGrid</c> equivalent. <see cref="Rows"/> and <see cref="Columns"/>
/// may be left at 0 to auto-derive a near-square grid from the child count,
/// or set <see cref="CellWidth"/> to derive the column count from the
/// available width instead (a CSS-grid <c>repeat(auto-fill, minmax(...))</c>
/// equivalent) — used by galleries/cover grids that want a stable tile size
/// rather than a fixed column count.
/// </summary>
public class UniformGridLayout : ILayoutManager
{
    /// <summary>Fixed row count, or 0 to derive from the child count.</summary>
    public int Rows { get; set; }

    /// <summary>Fixed column count, or 0 to derive from the child count.</summary>
    public int Columns { get; set; }

    /// <summary>
    /// Target cell width in pixels. When &gt; 0, the column count is derived from the available
    /// width — <c>max(1, floor((available + HSpacing) / (CellWidth + HSpacing)))</c> — instead of
    /// <see cref="Columns"/> or the near-square child-count derivation; <see cref="Rows"/> and
    /// <see cref="Columns"/> are ignored while this is set.
    /// </summary>
    public int CellWidth { get; set; }

    /// <summary>Empty leading cells in the first row (WPF <c>FirstColumn</c>).</summary>
    public int FirstColumn { get; set; }

    /// <summary>Optional gap between cells. WPF's UniformGrid has none; defaults to 0.</summary>
    public int HSpacing { get; set; }
    public int VSpacing { get; set; }

    private (int Rows, int Cols) Resolve(int visibleCount, int contentWidth)
    {
        int slots = visibleCount + Math.Max(FirstColumn, 0);

        if (CellWidth > 0)
        {
            int colsFromWidth = Math.Max(1, (contentWidth + HSpacing) / (CellWidth + HSpacing));
            int rowsFromWidth = Math.Max(1, (int)Math.Ceiling(slots / (double)colsFromWidth));
            return (rowsFromWidth, colsFromWidth);
        }

        int rows = Rows,
            cols = Columns;

        if (rows <= 0 && cols <= 0)
        {
            cols = Math.Max(1, (int)Math.Ceiling(Math.Sqrt(slots)));
            rows = Math.Max(1, (int)Math.Ceiling(slots / (double)cols));
        }
        else if (cols <= 0)
        {
            rows = Math.Max(1, rows);
            cols = Math.Max(1, (int)Math.Ceiling(slots / (double)rows));
        }
        else if (rows <= 0)
        {
            cols = Math.Max(1, cols);
            rows = Math.Max(1, (int)Math.Ceiling(slots / (double)cols));
        }

        return (Math.Max(1, rows), Math.Max(1, cols));
    }

    private static int CountVisible(IReadOnlyList<Controls.Control> children)
    {
        int n = 0;
        foreach (var c in children)
            if (c.Visible)
                n++;
        return n;
    }

    public Size Measure(IReadOnlyList<Controls.Control> children, Size available, Padding padding)
    {
        // Under an unbounded width (a hug-measuring ancestor) `available.Width` is ~int.MaxValue; the
        // per-cell math below must not see it either (it would hand every child an equally unbounded
        // cellW), so contentW/cellW fall back to 0 and children are measured fully unconstrained instead.
        bool unboundedWidth = available.Width >= int.MaxValue / 2;
        int contentW = unboundedWidth ? 0 : Math.Max(available.Width - padding.Horizontal, 0);
        var (rows, cols) = Resolve(CountVisible(children), contentW);

        int cellW = cols > 0 ? (contentW - HSpacing * (cols - 1)) / cols : contentW;
        if (cellW < 0)
            cellW = 0;

        int maxCellW = 0;
        int maxCellH = 0;
        foreach (var child in children)
        {
            if (!child.Visible)
                continue;
            var m = child.Margin;
            var desired = child.Measure(
                unboundedWidth ? new Size(int.MaxValue, int.MaxValue) : new Size(Math.Max(cellW - m.Horizontal, 0), int.MaxValue)
            );
            maxCellW = Math.Max(maxCellW, desired.Width + m.Horizontal);
            maxCellH = Math.Max(maxCellH, desired.Height + m.Vertical);
        }

        int totalH = rows * maxCellH + VSpacing * Math.Max(rows - 1, 0) + padding.Vertical;
        int totalW = unboundedWidth ? cols * maxCellW + HSpacing * Math.Max(cols - 1, 0) + padding.Horizontal : available.Width;
        return new Size(totalW, totalH);
    }

    public void Arrange(IReadOnlyList<Controls.Control> children, Rectangle bounds, Padding padding)
    {
        int contentW = Math.Max(bounds.Width - padding.Horizontal, 0);
        var (rows, cols) = Resolve(CountVisible(children), contentW);

        int contentH = Math.Max(bounds.Height - padding.Vertical, 0);
        int cellW = cols > 0 ? (contentW - HSpacing * (cols - 1)) / cols : contentW;
        int cellH = rows > 0 ? (contentH - VSpacing * (rows - 1)) / rows : contentH;
        if (cellW < 0)
            cellW = 0;
        if (cellH < 0)
            cellH = 0;

        int index = Math.Max(FirstColumn, 0);
        foreach (var child in children)
        {
            if (!child.Visible)
                continue;

            int row = index / cols;
            int col = index % cols;
            index++;

            int cellX = bounds.X + padding.Left + col * (cellW + HSpacing);
            int cellY = bounds.Y + padding.Top + row * (cellH + VSpacing);

            var cell = MarginMath.Deflate(new Rectangle(cellX, cellY, cellW, cellH), child.Margin);
            child.ArrangeOverride(child.HasExplicitWidth || child.HasExplicitHeight ? AlignInCell(child, cell) : cell);
        }
    }

    /// <summary>
    /// Explicit Width/Height beats the stretch: that axis keeps the child's measured size, capped at the cell, at the
    /// cell's start, as Grid and StackLayout place it. An axis without one fills the cell.
    /// </summary>
    private static Rectangle AlignInCell(Controls.Control child, Rectangle cell)
    {
        var desired = child.Measure(new Size(cell.Width, cell.Height));
        int w = child.HasExplicitWidth ? Math.Min(desired.Width, cell.Width) : cell.Width;
        int h = child.HasExplicitHeight ? Math.Min(desired.Height, cell.Height) : cell.Height;
        return new Rectangle(cell.X, cell.Y, w, h);
    }
}
