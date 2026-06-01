namespace Darkraise.Win32UI.Controls.LayoutPrimitives;

using Darkraise.Win32UI.Layout;

/// <summary>
/// WPF-style <c>UniformGrid</c>: arranges children into equally-sized cells,
/// row-major. Leave <see cref="Rows"/> / <see cref="Columns"/> at 0 to derive a
/// near-square grid from the child count.
/// </summary>
public class UniformGrid : Panel
{
    private readonly UniformGridLayout _grid = new();

    public UniformGrid() => Layout = _grid;

    public int Rows
    {
        get => _grid.Rows;
        set
        {
            _grid.Rows = value;
            Relayout();
        }
    }

    public int Columns
    {
        get => _grid.Columns;
        set
        {
            _grid.Columns = value;
            Relayout();
        }
    }

    /// <summary>Empty leading cells in the first row.</summary>
    public int FirstColumn
    {
        get => _grid.FirstColumn;
        set
        {
            _grid.FirstColumn = value;
            Relayout();
        }
    }

    public int HSpacing
    {
        get => _grid.HSpacing;
        set
        {
            _grid.HSpacing = value;
            Relayout();
        }
    }

    public int VSpacing
    {
        get => _grid.VSpacing;
        set
        {
            _grid.VSpacing = value;
            Relayout();
        }
    }

    private void Relayout()
    {
        if (IsVisualNode)
            PerformLayout();
    }
}
