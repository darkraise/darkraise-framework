namespace Darkraise.Win32UI.Controls.LayoutPrimitives;

using Darkraise.Win32UI.Layout;

/// <summary>
/// WPF-style <c>Grid</c>: lays children into explicit rows and columns with
/// Auto / Star / Pixel sizing and row/column spans. Each child declares its
/// cell via <see cref="SetCell"/>; unplaced children default to cell (0, 0).
/// </summary>
/// <remarks>
/// Distinct from the equal-column <see cref="Grid"/> primitive. Use
/// <see cref="GridPanel"/> when you need named row/column tracks, star sizing,
/// or spanning (app shells, form layouts); use <see cref="Grid"/> for a simple
/// N-up gallery of equal cells.
/// </remarks>
public class GridPanel : Panel
{
    private readonly GridLayout _grid = new();

    public GridPanel() => Layout = _grid;

    public List<GridDefinition> RowDefinitions => _grid.RowDefinitions;
    public List<GridDefinition> ColumnDefinitions => _grid.ColumnDefinitions;

    public void AddRow(GridDefinition definition)
    {
        _grid.RowDefinitions.Add(definition);
        Relayout();
    }

    public void AddColumn(GridDefinition definition)
    {
        _grid.ColumnDefinitions.Add(definition);
        Relayout();
    }

    public void SetCell(Control child, int row, int column, int rowSpan = 1, int columnSpan = 1)
    {
        if (_grid.GetPosition(child) == (row, column, rowSpan, columnSpan))
            return;
        _grid.SetPosition(child, row, column, rowSpan, columnSpan);
        Relayout();
    }

    private void Relayout()
    {
        RequestHostLayout();
        Invalidate();
    }
}
