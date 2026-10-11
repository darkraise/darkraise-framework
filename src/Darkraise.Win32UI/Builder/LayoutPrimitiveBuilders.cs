namespace Darkraise.Win32UI.Builder;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Controls.LayoutPrimitives;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Layout.Responsive;

// Fluent builders for the seven layout primitives shipped in Phase 3.
// Each follows the same shape as PanelBuilder — a thin wrapper that takes
// children at construction and exposes setter-style chain methods for the
// primitive's prop surface.

/// <summary>Fluent builder for <see cref="Box"/> — a padded surface block with token-driven presets.</summary>
public class BoxBuilder : ViewBuilder<Box, BoxBuilder>
{
    public BoxBuilder(params Control[] children)
        : base(new Box())
    {
        foreach (var c in children)
            Control.Add(c);
    }

    /// <summary>Sets the padding preset.</summary>
    public BoxBuilder Spacing(Box.BoxPadding p)
    {
        Control.Spacing = p;
        return this;
    }

    /// <summary>Sets the surface variant.</summary>
    public BoxBuilder Variant(Box.BoxSurfaceVariant v)
    {
        Control.Variant = v;
        return this;
    }

    /// <summary>Toggles the 1px border.</summary>
    public BoxBuilder Bordered(bool b = true)
    {
        Control.Bordered = b;
        return this;
    }

    /// <summary>Sets the corner-radius preset (resolved through theme tokens).</summary>
    public BoxBuilder Rounded(Box.BoxRounded r)
    {
        Control.Rounded = r;
        return this;
    }

    /// <summary>Set the border colour variant (distinct from <see cref="Variant"/>, which sets the surface).</summary>
    public BoxBuilder BorderVariant(SemanticVariant variant)
    {
        Control.BorderVariant = variant;
        return this;
    }

    /// <summary>Set a custom border colour (selects <see cref="SemanticVariant.Custom"/>).</summary>
    public BoxBuilder CustomBorder(Color color)
    {
        Control.CustomBorderColor = color;
        Control.BorderVariant = SemanticVariant.Custom;
        return this;
    }
}

/// <summary>Fluent builder for the vertical <see cref="StackPanel"/> primitive.</summary>
public class StackPrimitiveBuilder : ViewBuilder<StackPanel, StackPrimitiveBuilder>
{
    public StackPrimitiveBuilder(params Control[] children)
        : base(new StackPanel())
    {
        foreach (var c in children)
            Control.Add(c);
    }

    /// <summary>Sets the gap preset between children.</summary>
    public StackPrimitiveBuilder Gap(StackGap g)
    {
        Control.Gap = g;
        return this;
    }

    /// <summary>Sets cross-axis alignment of children.</summary>
    public StackPrimitiveBuilder Align(StackAlign a)
    {
        Control.Align = a;
        return this;
    }

    /// <summary>Sets main-axis distribution of children.</summary>
    public StackPrimitiveBuilder Justify(StackJustify j)
    {
        Control.Justify = j;
        return this;
    }

    /// <summary>Allows children to wrap onto additional lines.</summary>
    [Obsolete("No-op — wrapping is WrapPanel/FlowLayout's job (§13.5).")]
    public StackPrimitiveBuilder Wrap(bool w = true)
    {
        Control.Wrap = w;
        return this;
    }
}

/// <summary>Fluent builder for the horizontal <see cref="Inline"/> primitive.</summary>
public class InlineBuilder : ViewBuilder<Inline, InlineBuilder>
{
    public InlineBuilder(params Control[] children)
        : base(new Inline())
    {
        foreach (var c in children)
            Control.Add(c);
    }

    /// <summary>Sets the gap preset between children.</summary>
    public InlineBuilder Gap(StackGap g)
    {
        Control.Gap = g;
        return this;
    }

    /// <summary>Sets cross-axis alignment of children.</summary>
    public InlineBuilder Align(StackAlign a)
    {
        Control.Align = a;
        return this;
    }

    /// <summary>Sets main-axis distribution of children.</summary>
    public InlineBuilder Justify(StackJustify j)
    {
        Control.Justify = j;
        return this;
    }

    /// <summary>Allows children to wrap onto additional lines.</summary>
    [Obsolete("No-op — wrapping is WrapPanel/FlowLayout's job (§13.5).")]
    public InlineBuilder Wrap(bool w = true)
    {
        Control.Wrap = w;
        return this;
    }
}

/// <summary>Fluent builder for <see cref="Center"/> — centers its single child.</summary>
public class CenterBuilder : ViewBuilder<Center, CenterBuilder>
{
    public CenterBuilder(Control child)
        : base(new Center())
    {
        Control.Add(child);
    }

    /// <summary>Switches centering to the horizontal orientation.</summary>
    public CenterBuilder Inline(bool inline = true)
    {
        Control.Inline = inline;
        return this;
    }
}

/// <summary>Fluent builder for the equal-column <see cref="Grid"/> primitive.</summary>
public class GridBuilder : ViewBuilder<Grid, GridBuilder>
{
    public GridBuilder(params Control[] children)
        : base(new Grid())
    {
        foreach (var c in children)
            Control.Add(c);
    }

    /// <summary>Sets the column count preset.</summary>
    public GridBuilder Cols(Grid.GridCols c)
    {
        Control.Cols = c;
        return this;
    }

    /// <summary>Sets the gap preset between cells.</summary>
    public GridBuilder Gap(Grid.GridGap g)
    {
        Control.Gap = g;
        return this;
    }

    /// <summary>
    /// Column count from <paramref name="bp"/> up, measured against this grid's own content width.
    /// </summary>
    public GridBuilder ColsAt(Breakpoint bp, Grid.GridCols cols) => ColsAt((int)bp, cols);

    public GridBuilder ColsAt(int minWidth, Grid.GridCols cols)
    {
        Control.AddResponsiveRule(ResponsiveProperty.GridCols, minWidth, cols);
        return this;
    }

    /// <summary>Inter-cell gap from <paramref name="bp"/> up.</summary>
    public GridBuilder GapAt(Breakpoint bp, Grid.GridGap gap) => GapAt((int)bp, gap);

    public GridBuilder GapAt(int minWidth, Grid.GridGap gap)
    {
        Control.AddResponsiveRule(ResponsiveProperty.GridGap, minWidth, gap);
        return this;
    }
}

// ── WPF-style layout panels ──

/// <summary>Fluent builder for <see cref="GridPanel"/> — explicit row/column tracks with star sizing and spans.</summary>
public class GridPanelBuilder : ViewBuilder<GridPanel, GridPanelBuilder>
{
    public GridPanelBuilder()
        : base(new GridPanel()) { }

    /// <summary>Appends row track definitions (see <see cref="GridRow"/> for Auto/Star/Pixel).</summary>
    public GridPanelBuilder Rows(params GridDefinition[] defs)
    {
        foreach (var d in defs)
            Control.AddRow(d);
        return this;
    }

    /// <summary>Appends column track definitions.</summary>
    public GridPanelBuilder Columns(params GridDefinition[] defs)
    {
        foreach (var d in defs)
            Control.AddColumn(d);
        return this;
    }

    /// <summary>Adds a child at the given cell, optionally spanning multiple rows or columns.</summary>
    public GridPanelBuilder Cell(Control child, int row, int col, int rowSpan = 1, int colSpan = 1)
    {
        Control.Add(child);
        Control.SetCell(child, row, col, rowSpan, colSpan);
        return this;
    }
}

/// <summary>Fluent builder for <see cref="DockPanel"/> — children dock to edges in declaration order.</summary>
public class DockPanelBuilder : ViewBuilder<DockPanel, DockPanelBuilder>
{
    public DockPanelBuilder()
        : base(new DockPanel()) { }

    /// <summary>Sets whether the final child fills the remaining space.</summary>
    public DockPanelBuilder LastChildFill(bool fill = true)
    {
        Control.LastChildFill = fill;
        return this;
    }

    /// <summary>Adds a child docked to the given edge.</summary>
    public DockPanelBuilder Dock(Control child, DockPosition position)
    {
        Control.Add(child);
        Control.SetDock(child, position);
        return this;
    }

    /// <summary>Add a child without an explicit dock — fills when LastChildFill is on.</summary>
    public DockPanelBuilder Fill(Control child)
    {
        Control.Add(child);
        return this;
    }
}

/// <summary>Fluent builder for <see cref="WrapPanel"/> — children flow and wrap to new lines or columns.</summary>
public class WrapPanelBuilder : ViewBuilder<WrapPanel, WrapPanelBuilder>
{
    public WrapPanelBuilder(params Control[] children)
        : base(new WrapPanel())
    {
        foreach (var c in children)
            Control.Add(c);
    }

    /// <summary>Sets the flow axis.</summary>
    public WrapPanelBuilder Orientation(Orientation o)
    {
        Control.Orientation = o;
        return this;
    }

    /// <summary>Sets the horizontal and vertical spacing between children.</summary>
    public WrapPanelBuilder Spacing(int h, int v)
    {
        Control.HSpacing = h;
        Control.VSpacing = v;
        return this;
    }
}

/// <summary>Fluent builder for <see cref="UniformGrid"/> — equally sized cells, filled row-major.</summary>
public class UniformGridBuilder : ViewBuilder<UniformGrid, UniformGridBuilder>
{
    public UniformGridBuilder(params Control[] children)
        : base(new UniformGrid())
    {
        foreach (var c in children)
            Control.Add(c);
    }

    /// <summary>Sets the row count (0 derives it from the child count).</summary>
    public UniformGridBuilder Rows(int rows)
    {
        Control.Rows = rows;
        return this;
    }

    /// <summary>Sets the column count (0 derives it from the child count).</summary>
    public UniformGridBuilder Columns(int cols)
    {
        Control.Columns = cols;
        return this;
    }

    /// <summary>Leaves the first n cells of the first row empty.</summary>
    public UniformGridBuilder FirstColumn(int n)
    {
        Control.FirstColumn = n;
        return this;
    }

    /// <summary>Sets the horizontal and vertical spacing between cells.</summary>
    public UniformGridBuilder Spacing(int h, int v)
    {
        Control.HSpacing = h;
        Control.VSpacing = v;
        return this;
    }
}
