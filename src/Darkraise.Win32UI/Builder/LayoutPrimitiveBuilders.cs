namespace Darkraise.Win32UI.Builder;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Controls.LayoutPrimitives;
using Darkraise.Win32UI.Layout;

// Fluent builders for the seven layout primitives shipped in Phase 3.
// Each follows the same shape as PanelBuilder — a thin wrapper that takes
// children at construction and exposes setter-style chain methods for the
// primitive's prop surface.

public class BoxBuilder : ViewBuilder<Box, BoxBuilder>
{
    public BoxBuilder(params Control[] children)
        : base(new Box())
    {
        foreach (var c in children)
            Control.Add(c);
    }

    public BoxBuilder Spacing(Box.BoxPadding p)
    {
        Control.Spacing = p;
        return this;
    }

    public BoxBuilder Variant(Box.BoxSurfaceVariant v)
    {
        Control.Variant = v;
        return this;
    }

    public BoxBuilder Bordered(bool b = true)
    {
        Control.Bordered = b;
        return this;
    }

    public BoxBuilder Rounded(Box.BoxRounded r)
    {
        Control.Rounded = r;
        return this;
    }
}

public class StackPrimitiveBuilder : ViewBuilder<Stack, StackPrimitiveBuilder>
{
    public StackPrimitiveBuilder(params Control[] children)
        : base(new Stack())
    {
        foreach (var c in children)
            Control.Add(c);
    }

    public StackPrimitiveBuilder Gap(StackGap g)
    {
        Control.Gap = g;
        return this;
    }

    public StackPrimitiveBuilder Align(StackAlign a)
    {
        Control.Align = a;
        return this;
    }

    public StackPrimitiveBuilder Justify(StackJustify j)
    {
        Control.Justify = j;
        return this;
    }

    public StackPrimitiveBuilder Wrap(bool w = true)
    {
        Control.Wrap = w;
        return this;
    }
}

public class InlineBuilder : ViewBuilder<Inline, InlineBuilder>
{
    public InlineBuilder(params Control[] children)
        : base(new Inline())
    {
        foreach (var c in children)
            Control.Add(c);
    }

    public InlineBuilder Gap(StackGap g)
    {
        Control.Gap = g;
        return this;
    }

    public InlineBuilder Align(StackAlign a)
    {
        Control.Align = a;
        return this;
    }

    public InlineBuilder Justify(StackJustify j)
    {
        Control.Justify = j;
        return this;
    }

    public InlineBuilder Wrap(bool w = true)
    {
        Control.Wrap = w;
        return this;
    }
}

public class CenterBuilder : ViewBuilder<Center, CenterBuilder>
{
    public CenterBuilder(Control child)
        : base(new Center())
    {
        Control.Add(child);
    }

    public CenterBuilder Inline(bool inline = true)
    {
        Control.Inline = inline;
        return this;
    }

    public CenterBuilder MinHeight(Center.CenterMinHeight m)
    {
        Control.MinHeight = m;
        return this;
    }
}

public class ContainerBuilder : ViewBuilder<Container, ContainerBuilder>
{
    public ContainerBuilder(params Control[] children)
        : base(new Container())
    {
        foreach (var c in children)
            Control.Add(c);
    }

    public ContainerBuilder Size(Container.ContainerSize s)
    {
        Control.Size = s;
        return this;
    }

    public ContainerBuilder PaddingScale(Container.ContainerPadding p)
    {
        Control.PaddingScale = p;
        return this;
    }
}

public class SectionBuilder : ViewBuilder<Section, SectionBuilder>
{
    public SectionBuilder(params Control[] children)
        : base(new Section())
    {
        foreach (var c in children)
            Control.Add(c);
    }

    public SectionBuilder Spacing(Section.SectionSpacing s)
    {
        Control.Spacing = s;
        return this;
    }

    public SectionBuilder Bordered(bool b = true)
    {
        Control.Bordered = b;
        return this;
    }
}

public class GridBuilder : ViewBuilder<Grid, GridBuilder>
{
    public GridBuilder(params Control[] children)
        : base(new Grid())
    {
        foreach (var c in children)
            Control.Add(c);
    }

    public GridBuilder Cols(Grid.GridCols c)
    {
        Control.Cols = c;
        return this;
    }

    public GridBuilder Gap(Grid.GridGap g)
    {
        Control.Gap = g;
        return this;
    }

    public GridBuilder Responsive(bool r = true)
    {
        Control.Responsive = r;
        return this;
    }
}

// ── WPF-style layout panels ──

public class GridPanelBuilder : ViewBuilder<GridPanel, GridPanelBuilder>
{
    public GridPanelBuilder()
        : base(new GridPanel()) { }

    public GridPanelBuilder Rows(params GridDefinition[] defs)
    {
        foreach (var d in defs)
            Control.AddRow(d);
        return this;
    }

    public GridPanelBuilder Columns(params GridDefinition[] defs)
    {
        foreach (var d in defs)
            Control.AddColumn(d);
        return this;
    }

    public GridPanelBuilder Cell(Control child, int row, int col, int rowSpan = 1, int colSpan = 1)
    {
        Control.Add(child);
        Control.SetCell(child, row, col, rowSpan, colSpan);
        return this;
    }
}

public class DockPanelBuilder : ViewBuilder<DockPanel, DockPanelBuilder>
{
    public DockPanelBuilder()
        : base(new DockPanel()) { }

    public DockPanelBuilder LastChildFill(bool fill = true)
    {
        Control.LastChildFill = fill;
        return this;
    }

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

public class WrapPanelBuilder : ViewBuilder<WrapPanel, WrapPanelBuilder>
{
    public WrapPanelBuilder(params Control[] children)
        : base(new WrapPanel())
    {
        foreach (var c in children)
            Control.Add(c);
    }

    public WrapPanelBuilder Orientation(Orientation o)
    {
        Control.Orientation = o;
        return this;
    }

    public WrapPanelBuilder Spacing(int h, int v)
    {
        Control.HSpacing = h;
        Control.VSpacing = v;
        return this;
    }
}

public class UniformGridBuilder : ViewBuilder<UniformGrid, UniformGridBuilder>
{
    public UniformGridBuilder(params Control[] children)
        : base(new UniformGrid())
    {
        foreach (var c in children)
            Control.Add(c);
    }

    public UniformGridBuilder Rows(int rows)
    {
        Control.Rows = rows;
        return this;
    }

    public UniformGridBuilder Columns(int cols)
    {
        Control.Columns = cols;
        return this;
    }

    public UniformGridBuilder FirstColumn(int n)
    {
        Control.FirstColumn = n;
        return this;
    }

    public UniformGridBuilder Spacing(int h, int v)
    {
        Control.HSpacing = h;
        Control.VSpacing = v;
        return this;
    }
}

public class CanvasBuilder : ViewBuilder<Canvas, CanvasBuilder>
{
    public CanvasBuilder()
        : base(new Canvas()) { }

    /// <summary>Add a child anchored at (<paramref name="left"/>, <paramref name="top"/>).</summary>
    public CanvasBuilder At(Control child, float left, float top)
    {
        Control.Place(child, left, top);
        return this;
    }

    /// <summary>Add a child with arbitrary edge anchors (Left/Top/Right/Bottom).</summary>
    public CanvasBuilder Anchor(Control child, float? left = null, float? top = null, float? right = null, float? bottom = null)
    {
        Control.Add(child);
        Control.SetPosition(child, left, top, right, bottom);
        return this;
    }
}

public class ViewboxBuilder : ViewBuilder<Viewbox, ViewboxBuilder>
{
    public ViewboxBuilder(Control child)
        : base(new Viewbox())
    {
        Control.Add(child);
    }

    public ViewboxBuilder Stretch(ViewboxStretch s)
    {
        Control.Stretch = s;
        return this;
    }

    public ViewboxBuilder StretchDirection(ViewboxStretchDirection d)
    {
        Control.StretchDirection = d;
        return this;
    }
}
