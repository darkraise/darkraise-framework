using Darkraise.Css;
using Darkraise.Css.Values;
using Darkraise.Layout.Painting;

namespace Darkraise.Layout;

/// <summary>A cell's place in its table's grid, and what its layout found.</summary>
internal sealed class TableCell(LayoutBox box, int row, int column, int rowSpan, int columnSpan)
{
    internal LayoutBox Box { get; } = box;

    internal int Row { get; } = row;

    internal int Column { get; set; } = column;

    internal int RowSpan { get; } = rowSpan;

    internal int ColumnSpan { get; set; } = columnSpan;

    // Whether the cell spans columns of which only one has a cell of its own.
    internal bool SpansEmptyColumns { get; set; }

    // Whether its content is laid out again once its height is known, since some of it is a percentage of that.
    internal bool IsFilled { get; set; }

    // The baseline from the cell's border-box top; null when the cell is not baseline-aligned.
    internal float? Baseline { get; set; }
}

/// <summary>A row of a table's grid and the row group that holds it.</summary>
internal sealed class TableRow(LayoutBox box, LayoutBox section)
{
    internal LayoutBox Box { get; } = box;

    internal LayoutBox Section { get; } = section;
}

/// <summary>A column's width constraints (CSS Tables 3 §3.9) and its width.</summary>
internal sealed class TableColumn
{
    internal bool HasCell;

    internal float Min;

    internal float Max;

    internal float? Percent;

    // In a fixed table, the border and padding a content-box cell adds to its percentage.
    internal float PercentEdges;

    // A cell of the column has a fixed width.
    internal bool Constrained;

    internal float Width;
}

/// <summary>A box of a column or a column group, which has no part in the tree, and the columns from First to Last it covers.</summary>
internal sealed class TableColumnBox(LayoutBox box)
{
    internal LayoutBox Box { get; } = box;

    internal int First;

    // Behind the last one.
    internal int Last;
}

/// <summary>
/// A border a collapsed table paints along the column or row line with index Line, between the lines From and To of the other
/// axis. It runs past those two by Start and End, or stops as far before them when they are negative.
/// </summary>
internal readonly record struct CollapsedLine(
    bool IsHorizontal,
    int Line,
    int From,
    int To,
    float Start,
    float End,
    BorderSide Side
);

/// <summary>A table's grid: its captions, its row groups in visual order, its rows and cells.</summary>
internal sealed class TableGrid
{
    internal List<LayoutBox> Captions { get; } = [];

    internal List<LayoutBox> Sections { get; } = [];

    // The first header group and the first footer group. Every other group is a body.
    internal LayoutBox? Head { get; init; }

    internal LayoutBox? Foot { get; init; }

    internal List<TableRow> Rows { get; } = [];

    internal List<TableCell> Cells { get; } = [];

    // The widths the document's columns and column groups give to the grid's first columns.
    internal List<TableLayout.Contribution> ColumnWidths { get; } = [];

    // The document's columns and column groups, a group before its columns. Each box's X and Y are from the table's.
    internal List<TableColumnBox> ColumnBoxes { get; } = [];

    internal int ColumnCount { get; set; }

    internal bool Collapse { get; init; }

    // table-layout: fixed. The columns' widths come from the columns and the first row alone.
    internal bool IsFixed { get; set; }

    internal float SpacingX { get; init; }

    internal float SpacingY { get; init; }

    // Shares of a width or a height are rounded in device pixels, as Chrome's are.
    internal double DevicePixelRatio { get; init; } = 1;

    // In the collapsing model, the borders the table paints, and where the lines between its columns and rows are from its
    // border box's top left.
    internal List<CollapsedLine> Lines { get; } = [];

    internal float[] ColumnLines { get; set; } = [];

    // The first row's top, then each row's bottom.
    internal float[] RowLines { get; set; } = [];

    // Each row's top: below the line before it where a group without rows lies between them.
    internal float[] RowTops { get; set; } = [];

    internal TableColumn[] Columns { get; set; } = [];

    internal int ColumnsPass { get; set; } = -1;
}

/// <summary>
/// Table layout as Chrome's TablesNG does it (CSS 2.1 §17, CSS Tables 3): the grid from rows, cells and their spans,
/// collapsed borders, column widths from the cells' contributions distributed by the guesses of CSS Tables 3 §3.10,
/// row heights with baseline alignment, cells aligned in their rows, and captions above or below the grid.
/// </summary>
internal static class TableLayout
{
    // The grid of a table whose children the box tree builder fixed: captions and row groups. spanArea sums the slots
    // the document's spanning cells cover.
    internal static TableGrid Build(
        LayoutBox table,
        Action<LayoutIssueKind, string> report,
        ref long spanArea,
        LayoutBudget? budget = null,
        List<LayoutBox>? columns = null
    )
    {
        budget ??= new LayoutBudget(meter: null);
        ComputedStyle style = table.Style;
        bool collapse = style.Keyword(BoxStyles.BorderCollapse) == "collapse";
        (float sx, float sy) = collapse ? (0, 0) : Spacing(style);
        LayoutBox? head = null;
        LayoutBox? foot = null;
        var bodies = new List<LayoutBox>();
        foreach (LayoutBox child in table.Children)
        {
            if (child.Part == TablePart.RowGroup)
            {
                string display = child.IsAnonymous ? "" : child.Style.Keyword(BoxStyles.Display);
                if (display == "table-header-group" && head is null)
                    head = child;
                else if (display == "table-footer-group" && foot is null)
                    foot = child;
                else
                    bodies.Add(child);
            }
        }
        var grid = new TableGrid
        {
            Collapse = collapse,
            SpacingX = sx,
            SpacingY = sy,
            DevicePixelRatio = style.Lengths.DevicePixelRatio,
            Head = head,
            Foot = foot,
        };
        grid.Captions.AddRange(table.Children.FindAll(child => child.Part == TablePart.Caption));
        if (head is not null)
            grid.Sections.Add(head);
        grid.Sections.AddRange(bodies);
        if (foot is not null)
            grid.Sections.Add(foot);

        foreach (LayoutBox column in columns ?? [])
            AddColumn(grid, column, null, budget);
        grid.ColumnCount = grid.ColumnWidths.Count;

        // Slots (HTML's table model): a cell takes the first column of its row no earlier cell's row span holds. A
        // column holds until the section row its last span ends before, so a row costs its own cells alone.
        var held = new List<int>();
        foreach (LayoutBox section in grid.Sections)
        {
            held.Clear();
            List<LayoutBox> rows = section.Children.FindAll(child => child.Part == TablePart.Row);
            for (int i = 0; i < rows.Count; i++)
            {
                LayoutBox row = rows[i];
                int r = grid.Rows.Count;
                grid.Rows.Add(new TableRow(row, section));
                int column = 0;
                HashSet<LayoutBox>? dropped = null;
                foreach (LayoutBox cell in row.Children)
                {
                    if (cell.Part != TablePart.Cell)
                        continue;
                    while (column < held.Count && held[column] > i)
                        column++;
                    if (column >= LayoutLimits.MaxTableColumns)
                    {
                        (dropped ??= new(ReferenceEqualityComparer.Instance)).Add(cell);
                        report(LayoutIssueKind.TableColumns, cell.Element?.LocalName ?? "(anonymous)");
                        continue;
                    }
                    int columnSpan = Math.Min(
                        Span(cell, "colspan", LayoutLimits.MaxColumnSpan),
                        LayoutLimits.MaxTableColumns - column
                    );
                    int rowSpan = Span(cell, "rowspan", LayoutLimits.MaxRowSpan);
                    rowSpan = rowSpan == 0 ? rows.Count - i : Math.Min(rowSpan, rows.Count - i);
                    // Spans can overlap (a column span over an earlier row span), and a few bytes can span a thousand
                    // columns: their summed slots are capped, since each slot a cell covers is visited.
                    if (rowSpan * columnSpan > 1 && (spanArea += (long)rowSpan * columnSpan) > LayoutLimits.MaxTableSpanArea)
                    {
                        report(LayoutIssueKind.TableSpans, cell.Element?.LocalName ?? "(anonymous)");
                        (rowSpan, columnSpan) = (1, 1);
                    }
                    budget.Step(1 + columnSpan);
                    while (held.Count < column + columnSpan)
                        held.Add(0);
                    for (int k = column; k < column + columnSpan; k++)
                        held[k] = Math.Max(held[k], i + rowSpan);
                    grid.Cells.Add(new TableCell(cell, r, column, rowSpan, columnSpan));
                    column += columnSpan;
                }
                if (dropped is not null)
                    row.Children.RemoveAll(dropped.Contains);
                grid.ColumnCount = Math.Max(grid.ColumnCount, held.Count);
            }
        }
        // A few bytes can span a thousand columns, which a fixed table keeps apart.
        grid.IsFixed =
            !table.IsAnonymous && IsFixed(style) && budget.TakeContent((long)grid.ColumnCount * LayoutLimits.BytesPerColumn);
        if (!grid.IsFixed)
            MergeColumns(grid);
        if (collapse)
            new CollapsedBorders(table, grid, budget).Resolve();
        return grid;
    }

    // Chrome lays a table out by table-layout: fixed when it has a width of its own.
    private static bool IsFixed(ComputedStyle style) =>
        style.Keyword(BoxStyles.TableLayout) == "fixed"
        && (style.Get(BoxStyles.Width) is CssNumeric || style.Keyword(BoxStyles.Width) is "min-content" or "fit-content");

    // A column's box gives its widths to each column it spans, a column group's to the columns it spans when it holds none,
    // and its width to those it holds that have none.
    private static void AddColumn(TableGrid grid, LayoutBox box, Contribution? group, LayoutBudget budget)
    {
        Contribution widths = ColumnWidths(box, group);
        var covered = new TableColumnBox(box) { First = grid.ColumnWidths.Count, Last = grid.ColumnWidths.Count };
        grid.ColumnBoxes.Add(covered);
        if (box.Children.Count > 0)
        {
            foreach (LayoutBox column in box.Children)
                AddColumn(grid, column, widths, budget);
            covered.Last = grid.ColumnWidths.Count;
            return;
        }
        int span = Math.Min(
            Math.Max(1, Span(box, "span", LayoutLimits.MaxColumnSpan)),
            LayoutLimits.MaxTableColumns - grid.ColumnWidths.Count
        );
        budget.Step(1 + span);
        // A few bytes can span a thousand columns, each kept where it has a width.
        if (!budget.TakeContent((long)span * LayoutLimits.BytesPerColumn))
            return;
        for (int i = 0; i < span; i++)
            grid.ColumnWidths.Add(widths);
        covered.Last = grid.ColumnWidths.Count;
    }

    private static Contribution ColumnWidths(LayoutBox box, Contribution? group)
    {
        ComputedStyle style = box.Style;
        float? Fixed(CssProperty property) =>
            style.Get(property) is CssNumeric { HasPercent: false } numeric
                ? Math.Max(0, style.Snap(numeric.Resolve(style.Lengths, 0)))
                : null;
        float min = Fixed(BoxStyles.MinWidth) ?? 0;
        float? width = Fixed(BoxStyles.Width);
        if (width is null && group is { Constrained: true } given)
            width = given.Max;
        return new Contribution(min, Math.Max(min, width ?? 0), Percent(style), width is not null);
    }

    // A column no cell starts in and no width is given to joins the one before it, with no width and no spacing of its own
    // (CSS Tables 3's track merging, as Chrome does it), which leaves at most a column for each cell and each given width.
    private static void MergeColumns(TableGrid grid)
    {
        int[] merged = new int[grid.ColumnCount];
        foreach (TableCell cell in grid.Cells)
            merged[cell.Column] = 1;
        for (int c = 0; c < grid.ColumnWidths.Count; c++)
            if (grid.ColumnWidths[c] is { Constrained: true, Max: > 0 } or { Percent: > 0 })
                merged[c] = 1;
        int count = 0;
        for (int c = 0; c < merged.Length; c++)
            merged[c] = (count += merged[c]) - 1;
        if (count == merged.Length)
            return;
        int kept = 0;
        for (int c = 0; c < grid.ColumnWidths.Count; c++)
            if (merged[c] == kept)
                grid.ColumnWidths[kept++] = grid.ColumnWidths[c];
        grid.ColumnWidths.RemoveRange(kept, grid.ColumnWidths.Count - kept);
        foreach (TableColumnBox covered in grid.ColumnBoxes)
            (covered.First, covered.Last) = (Before(covered.First), Before(covered.Last));
        foreach (TableCell cell in grid.Cells)
        {
            int last = merged[cell.Column + cell.ColumnSpan - 1];
            cell.Column = merged[cell.Column];
            cell.SpansEmptyColumns = cell.ColumnSpan > 1 && last == cell.Column;
            cell.ColumnSpan = last - cell.Column + 1;
        }
        grid.ColumnCount = count;

        int Before(int column) => column == 0 ? 0 : merged[column - 1] + 1;
    }

    private static (float X, float Y) Spacing(ComputedStyle style) =>
        style.Get(BoxStyles.BorderSpacing) is CssValueList { Items: [CssNumeric x, CssNumeric y] }
            ? (style.Snap(x.Resolve(style.Lengths, 0)), style.Snap(y.Resolve(style.Lengths, 0)))
            : (0, 0);

    // A td's or th's colspan or rowspan (HTML §4.9.11), or a col's or colgroup's span: a non-negative integer, 1 when missing
    // or invalid; colspan 0 is 1, rowspan 0 spans the rest of the row group.
    private static int Span(LayoutBox box, string name, int max)
    {
        if (
            box.Element is not { LocalName: "td" or "th" or "col" or "colgroup" } element
            || element.GetAttributeValue(name) is not { } text
        )
            return 1;
        ReadOnlySpan<char> digits = text.AsSpan().TrimStart(" \t\n\f\r");
        int end = digits.IndexOfAnyExceptInRange('0', '9');
        digits = end < 0 ? digits : digits[..end];
        if (digits.IsEmpty)
            return 1;
        long value = 0;
        foreach (char c in digits)
            value = Math.Min(value * 10 + (c - '0'), max);
        return value == 0 && name == "colspan" ? 1 : (int)value;
    }

    // The border and padding a cell or a table lays out with: halves of the collapsed edges, and no table padding,
    // in the collapsing model.
    internal static BoxEdges BorderOf(LayoutBox box) =>
        box.CollapsedBorder
        ?? (box.IsAnonymous || box.Part is TablePart.Row or TablePart.RowGroup ? default : box.Style.BorderWidths());

    internal static BoxEdges PaddingOf(LayoutBox box, float? basis) =>
        box.IsAnonymous
        || box.Part is TablePart.Row or TablePart.RowGroup
        || (box.Part == TablePart.Table && box.CollapsedBorder is not null)
            ? default
            : box.Style.PaddingEdges(basis);

    // Intrinsic widths.

    internal readonly record struct Contribution(float Min, float Max, float? Percent, bool Constrained);

    // A table's min-content and max-content content-box widths: its columns' and its spacing (and its captions'). As in
    // Chrome the width it gives a table cell or a flex or grid container around it takes no account of percentage columns.
    internal static (float Min, float Max) Intrinsic(LayoutBox table, LayoutContext context, bool? countsPercents = null)
    {
        TableGrid grid = table.Table!;
        // As in Chrome, a fixed table whose width is a percentage, among others, takes all the room its container can give.
        const float Unbounded = 1_000_000;
        TableColumn[] columns = Columns(table, context);
        float spacing = columns.Length > 0 ? (columns.Length + 1) * grid.SpacingX : 0;
        float min = spacing;
        float max = spacing;
        foreach (TableColumn column in columns)
        {
            min += column.Min;
            max += column.Max;
        }
        // A table of no fixed width is as wide as its percentage columns need to be their percentages.
        if (countsPercents ?? (!table.IsInItem && (table.IsAnonymous || table.Style.LengthOrNull(BoxStyles.Width, null) is null)))
        {
            float percents = 0;
            float widest = 0;
            float others = 0;
            foreach (TableColumn column in columns)
            {
                if (column.Percent is { } percent)
                {
                    if (percent > 0)
                        widest = Math.Max(widest, column.Max * 100 / percent);
                    percents += percent;
                }
                else
                    others += column.Max;
            }
            if (percents > 0 && percents < 100)
                widest = Math.Max(widest, others * 100 / (100 - percents));
            // Beside columns that ask for all of it, no width gives another column its content.
            else if (percents >= 100 && others > 0)
                widest = Unbounded;
            if (percents > 0)
                max = Math.Max(max, Math.Min(widest + spacing, float.MaxValue / 4));
        }
        float edges = BorderOf(table).Horizontal + PaddingOf(table, null).Horizontal;
        foreach (LayoutBox caption in grid.Captions)
            min = Math.Max(min, BlockLayout.Intrinsic(caption, context).Min - edges);
        if (grid.IsFixed && table.Style.Get(BoxStyles.Width) is CssNumeric { HasPercent: true })
            max = Math.Max(max, Unbounded);
        else if (grid.IsFixed && table.Style.Keyword(BoxStyles.Width) == "fit-content")
            max = Math.Max(max, FirstRowWidth(grid, columns, context) + spacing);
        return (min, Math.Max(min, max));
    }

    // The table's used content width (CSS Tables 3 §3.9.3): a given width, or the available width within its min-content
    // and max-content widths; never under its min-content width.
    internal static float ContentWidth(
        LayoutBox table,
        float? specified,
        float available,
        float cbWidth,
        float bp,
        LayoutContext context
    )
    {
        ComputedStyle style = table.Style;
        bool isPlain = !table.IsAnonymous && style.Keyword(BoxStyles.Width) == "max-content";
        (float min, float max) = Intrinsic(table, context, countsPercents: !isPlain);
        bool borderBox = style.IsBorderBox();
        float width = specified is { } given ? Math.Max(given, min) : Math.Min(Math.Max(min, available), max);
        // Positioning has kept its width within them.
        if (table.IsAnonymous || table.IsOutOfFlow)
            return width;
        float? Limit(CssProperty property) =>
            style.Keyword(property) switch
            {
                // Chrome's fixed tables have no content sizes to be held to.
                "min-content" or "max-content" or "fit-content" when table.Table!.IsFixed => null,
                "min-content" => min,
                "max-content" => max,
                "fit-content" => Math.Min(Math.Max(min, available), max),
                _ => style.LengthOrNull(property, cbWidth) is { } length ? (borderBox ? length - bp : length) : null,
            };
        width = Math.Min(width, Limit(BoxStyles.MaxWidth) ?? width);
        return Math.Max(Math.Max(width, Limit(BoxStyles.MinWidth) ?? 0), min);
    }

    // What the columns of a fixed table would be as wide as their content: that of the first row, which alone counts.
    private static float FirstRowWidth(TableGrid grid, TableColumn[] columns, LayoutContext context)
    {
        float width = columns.Sum(column => column.Max);
        foreach (TableCell cell in grid.Cells)
        {
            if (cell.Row > 0)
                break;
            if (!columns[cell.Column].Constrained)
                width += Contribute(cell.Box, context).Max;
        }
        return width;
    }

    // The columns' constraints, from the cells that span one column, then those that span more, fewest first.
    private static TableColumn[] Columns(LayoutBox table, LayoutContext context)
    {
        TableGrid grid = table.Table!;
        context.Step(grid.ColumnCount / 8);
        if (grid.ColumnsPass >= context.Since)
            return grid.Columns;
        var columns = new TableColumn[grid.ColumnCount];
        for (int i = 0; i < columns.Length; i++)
            columns[i] = new TableColumn();
        for (int i = 0; i < grid.ColumnWidths.Count; i++)
            Encompass(columns[i], grid.ColumnWidths[i]);
        if (grid.IsFixed)
        {
            FixColumns(grid, columns, context);
            grid.Columns = columns;
            grid.ColumnsPass = context.Pass;
            return columns;
        }
        List<(TableCell Cell, Contribution Contribution)>? spanning = null;
        foreach (TableCell cell in grid.Cells)
        {
            Contribution contribution = Contribute(cell.Box, context);
            // A width of a cell that spans columns fixes none of them.
            if (cell.ColumnSpan == 1)
                Encompass(
                    columns[cell.Column],
                    cell.SpansEmptyColumns ? contribution with { Constrained = false } : contribution
                );
            else
                (spanning ??= []).Add((cell, contribution));
        }
        if (spanning is not null)
        {
            // OrderBy is stable: cells of one span keep their grid order.
            foreach ((TableCell cell, Contribution contribution) in spanning.OrderBy(s => s.Cell.ColumnSpan))
            {
                context.Step(8 * cell.ColumnSpan);
                DistributeSpanning(grid, columns, cell, contribution);
            }
        }
        float percents = 0;
        foreach (TableColumn column in columns)
        {
            if (column.Percent is { } percent)
                percents += (column.Percent = Math.Min(percent, 100 - percents)).Value;
        }
        grid.Columns = columns;
        grid.ColumnsPass = context.Pass;
        return columns;
    }

    // The columns of a fixed table (CSS 2.1 §17.5.2.1): a column no col gives a width takes it from its cell of the first
    // row, and one spanning more gives each an equal part. No cell's content is measured, and a width is also the least.
    private static void FixColumns(TableGrid grid, TableColumn[] columns, LayoutContext context)
    {
        foreach (TableColumn column in columns)
            column.Min = column.Constrained ? column.Max : 0;
        foreach (TableCell cell in grid.Cells)
        {
            if (cell.Row > 0)
                break;
            if (cell.Box.IsAnonymous)
                continue;
            context.Step(1 + cell.ColumnSpan / 8);
            ComputedStyle style = cell.Box.Style;
            float edges = BorderOf(cell.Box).Horizontal + PaddingOf(cell.Box, null).Horizontal;
            float? percent = Percent(style) / cell.ColumnSpan;
            float? width = style.Get(BoxStyles.Width) is CssNumeric { HasPercent: false } numeric
                ? Math.Max(0, style.Snap(numeric.Resolve(style.Lengths, 0)))
                : null;
            if (width is { } own)
            {
                own = style.IsBorderBox() ? Math.Max(own, edges) : own + edges;
                float between = (cell.ColumnSpan - 1) * grid.SpacingX;
                width = BoxStyles.Snap(Math.Max(0, own - between) / cell.ColumnSpan, grid.DevicePixelRatio);
            }
            for (int i = cell.Column; i < cell.Column + cell.ColumnSpan; i++)
            {
                TableColumn column = columns[i];
                if (column.Constrained || column.Percent is not null)
                    continue;
                if (width is { } each)
                    (column.Min, column.Max, column.Constrained) = (each, each, true);
                else if (percent is not null)
                    (column.Percent, column.PercentEdges) = (percent, cell.ColumnSpan == 1 && !style.IsBorderBox() ? edges : 0);
            }
        }
    }

    // A cell's min-content and max-content border-box widths (CSS Tables 3 §3.9.2), its percentage, and whether its
    // width is fixed.
    private static Contribution Contribute(LayoutBox cell, LayoutContext context)
    {
        (float min, float max) = BlockLayout.ContentIntrinsic(cell, context);
        float bp = BorderOf(cell).Horizontal + PaddingOf(cell, null).Horizontal;
        min += bp;
        max += bp;
        if (cell.IsAnonymous)
            return new Contribution(min, max, null, false);
        ComputedStyle style = cell.Style;
        bool borderBox = style.IsBorderBox();
        float? Fixed(CssProperty property) =>
            style.Get(property) is CssNumeric { HasPercent: false } numeric
                ? Math.Max(0, style.Snap(numeric.Resolve(style.Lengths, 0))) is var v && borderBox
                    ? Math.Max(v, bp)
                    : v + bp
                : null;
        float? percent = Percent(style);
        float? width = Fixed(BoxStyles.Width);
        min = Math.Max(min, Fixed(BoxStyles.MinWidth) ?? 0);
        max = width is { } w ? Math.Max(min, w) : Math.Max(min, max);
        if (Fixed(BoxStyles.MaxWidth) is { } maxWidth)
            max = Math.Max(min, Math.Min(max, maxWidth));
        return new Contribution(min, max, percent, width is not null);
    }

    private static float? Percent(ComputedStyle style) =>
        style.Get(BoxStyles.Width) is CssNumericLiteral { Unit: CssUnit.Percent, Value: var percent }
            ? (float)Math.Clamp(percent, 0, 100)
            : null;

    // A column takes the widest of its cells' contributions; a constrained column's max-content width comes from its
    // constrained cells alone.
    private static void Encompass(TableColumn column, Contribution cell)
    {
        if (!column.HasCell)
        {
            column.HasCell = true;
            (column.Min, column.Max, column.Constrained) = (cell.Min, cell.Max, cell.Constrained);
        }
        else
        {
            column.Min = Math.Max(column.Min, cell.Min);
            if (column.Constrained)
            {
                if (cell.Constrained)
                    column.Max = Math.Max(column.Max, cell.Max);
            }
            else if (cell.Constrained)
                column.Max = cell.Max;
            else
                column.Max = Math.Max(column.Max, cell.Max);
            column.Constrained |= cell.Constrained;
        }
        column.Max = Math.Max(column.Min, column.Max);
        if (cell.Percent is { } percent)
            column.Percent = Math.Max(column.Percent ?? 0, percent);
    }

    // A cell spanning columns gives its percentage's surplus to their columns without one, in proportion to their
    // max-content widths, then its widths through the same distribution as the table's width.
    private static void DistributeSpanning(TableGrid grid, TableColumn[] columns, TableCell cell, Contribution contribution)
    {
        int start = cell.Column;
        int end = start + cell.ColumnSpan;
        float between = (cell.ColumnSpan - 1) * grid.SpacingX;
        if (contribution.Percent is { } cellPercent)
        {
            float percents = 0;
            int others = 0;
            float othersMax = 0;
            for (int i = start; i < end; i++)
            {
                if (columns[i].Percent is { } p)
                    percents += p;
                else
                {
                    others++;
                    othersMax += columns[i].Max;
                }
            }
            float surplus = cellPercent - percents;
            if (surplus > 0 && others > 0)
                for (int i = start; i < end; i++)
                    if (columns[i].Percent is null)
                        columns[i].Percent = othersMax > 0 ? surplus * columns[i].Max / othersMax : surplus / others;
        }
        Distribute(columns, start, end, Math.Max(0, contribution.Min - between), grid.DevicePixelRatio);
        for (int i = start; i < end; i++)
            columns[i].Min = Math.Max(columns[i].Min, columns[i].Width);
        Distribute(columns, start, end, Math.Max(0, contribution.Max - between), grid.DevicePixelRatio);
        for (int i = start; i < end; i++)
            columns[i].Max = Math.Max(Math.Max(columns[i].Min, columns[i].Max), columns[i].Width);
    }

    private enum Guess
    {
        Min,
        Percentage,
        Specified,
        Max,
        AboveMax,
    }

    // A percentage column's width at a target: its percentage of it, at least its min-content width.
    private static float PercentWidth(TableColumn column, float target, double ratio) =>
        Math.Max(column.Min, BoxStyles.Snap(target * column.Percent!.Value / 100, ratio) + column.PercentEdges);

    // Distributes a width to columns (CSS Tables 3 §3.10, as TablesNG does it): the first guess that reaches the target
    // says which columns grow from the previous guess, each in proportion to its own growth; past the max-content guess
    // the auto columns grow in proportion to their max-content widths, else the fixed ones, else the percentage ones.
    // Each column's share is truncated to layout units, and what rounding leaves goes to the last growing column.
    private static void Distribute(TableColumn[] columns, int start, int end, float target, double ratio)
    {
        int percentCount = 0;
        int fixedCount = 0;
        int autoCount = 0;
        float totalPercent = 0;
        float autoMax = 0;
        float fixedMax = 0;
        Span<float> guesses = stackalloc float[4];
        Span<float> increases = stackalloc float[4];
        for (int i = start; i < end; i++)
        {
            TableColumn column = columns[i];
            if (column.Percent is { } percent)
            {
                percentCount++;
                totalPercent += percent;
                float size = PercentWidth(column, target, ratio);
                guesses[0] += column.Min;
                guesses[1] += size;
                guesses[2] += size;
                guesses[3] += size;
                increases[1] += size - column.Min;
            }
            else if (column.Constrained)
            {
                fixedCount++;
                fixedMax += column.Max;
                guesses[0] += column.Min;
                guesses[1] += column.Min;
                guesses[2] += column.Max;
                guesses[3] += column.Max;
                increases[2] += column.Max - column.Min;
            }
            else
            {
                autoCount++;
                autoMax += column.Max;
                guesses[0] += column.Min;
                guesses[1] += column.Min;
                guesses[2] += column.Min;
                guesses[3] += column.Max;
                increases[3] += column.Max - column.Min;
            }
        }
        target = Math.Max(target, guesses[0]);
        var guess = Guess.AboveMax;
        for (int g = 0; g < 4; g++)
        {
            if (guesses[g] >= target)
            {
                guess = (Guess)g;
                break;
            }
        }
        int last = -1;
        float remaining;
        switch (guess)
        {
            case Guess.Min:
                for (int i = start; i < end; i++)
                    columns[i].Width = columns[i].Min;
                return;
            case Guess.Percentage:
            {
                float distributable = target - guesses[0];
                remaining = distributable;
                for (int i = start; i < end; i++)
                {
                    TableColumn column = columns[i];
                    column.Width = column.Min;
                    if (column.Percent is null)
                        continue;
                    float growth = PercentWidth(column, target, ratio) - column.Min;
                    float delta =
                        increases[1] > 0
                            ? Share(distributable, growth, increases[1], ratio)
                            : Share(distributable, 1, percentCount, ratio);
                    column.Width += delta;
                    remaining -= delta;
                    last = i;
                }
                break;
            }
            case Guess.Specified:
            {
                float distributable = target - guesses[1];
                remaining = distributable;
                for (int i = start; i < end; i++)
                {
                    TableColumn column = columns[i];
                    if (column.Percent is not null)
                        column.Width = PercentWidth(column, target, ratio);
                    else if (column.Constrained)
                    {
                        float delta =
                            increases[2] > 0
                                ? Share(distributable, column.Max - column.Min, increases[2], ratio)
                                : Share(distributable, 1, fixedCount, ratio);
                        column.Width = column.Min + delta;
                        remaining -= delta;
                        last = i;
                    }
                    else
                        column.Width = column.Min;
                }
                break;
            }
            case Guess.Max:
            {
                float distributable = target - guesses[2];
                // An exact match is an auto-width table at its max-content width: max-content widths, no rounding.
                bool exact = target == guesses[3];
                remaining = exact ? 0 : distributable;
                for (int i = start; i < end; i++)
                {
                    TableColumn column = columns[i];
                    if (column.Percent is not null)
                        column.Width = PercentWidth(column, target, ratio);
                    else if (column.Constrained)
                        column.Width = column.Max;
                    else if (exact)
                        column.Width = column.Max;
                    else
                    {
                        float delta =
                            increases[3] > 0
                                ? Share(distributable, column.Max - column.Min, increases[3], ratio)
                                : Share(distributable, 1, autoCount, ratio);
                        column.Width = column.Min + delta;
                        remaining -= delta;
                        last = i;
                    }
                }
                break;
            }
            default:
            {
                float distributable = target - guesses[3];
                remaining = distributable;
                // 0: auto columns grow, 1: fixed ones, 2: percentage ones.
                int growing =
                    autoCount > 0 ? 0
                    : fixedCount > 0 ? 1
                    : 2;
                for (int i = start; i < end; i++)
                {
                    TableColumn column = columns[i];
                    int kind =
                        column.Percent is not null ? 2
                        : column.Constrained ? 1
                        : 0;
                    column.Width = kind == 2 ? PercentWidth(column, target, ratio) : column.Max;
                    if (kind != growing)
                        continue;
                    float delta = kind switch
                    {
                        0 => autoMax > 0
                            ? Share(distributable, column.Max, autoMax, ratio)
                            : Share(distributable, 1, autoCount, ratio),
                        1 => fixedMax > 0
                            ? Share(distributable, column.Max, fixedMax, ratio)
                            : Share(distributable, 1, fixedCount, ratio),
                        _ => totalPercent > 0
                            ? Share(distributable, column.Percent!.Value, totalPercent, ratio)
                            : Share(distributable, 1, percentCount, ratio),
                    };
                    column.Width += delta;
                    remaining -= delta;
                    last = i;
                }
                break;
            }
        }
        if (last >= 0 && remaining != 0)
            columns[last].Width += remaining;
    }

    private static float Share(float distributable, float part, float whole, double ratio) =>
        BoxStyles.Snap((double)distributable * part / whole, ratio);

    // Layout.

    // Lays out a table whose border box is laid out at its used width: its captions and its grid, which takes the least
    // height, or what captions leave of a given one. Returns the content height (the captions' and the grid's).
    internal static float Layout(
        LayoutBox table,
        float contentWidth,
        float? given,
        bool asksForHeight,
        float least,
        LayoutContext context
    )
    {
        TableGrid grid = table.Table!;
        float captionsAbove = PlaceCaptions(table, grid, bottom: false, context);
        float captionsBelow = PlaceCaptions(table, grid, bottom: true, context);
        float gridTop = captionsAbove + table.ContentTop;
        float room = given - captionsAbove - captionsBelow ?? least;
        float gridHeight = LayoutGrid(table, grid, contentWidth, room, asksForHeight, gridTop, context);
        float below = gridTop + gridHeight + table.Border.Bottom + table.Padding.Bottom;
        foreach (LayoutBox caption in grid.Captions)
            if (IsBelow(caption))
                caption.Y += below;
        table.GridArea = new LayoutRect(
            0,
            captionsAbove,
            table.Width,
            table.Border.Vertical + table.Padding.Vertical + gridHeight
        );
        return captionsAbove + gridHeight + captionsBelow;
    }

    private static bool IsBelow(LayoutBox caption) => caption.Style.Keyword(BoxStyles.CaptionSide) == "bottom";

    // Captions on one side, stacked from 0 with their margins (a caption is a formatting context root); returns
    // their height.
    private static float PlaceCaptions(LayoutBox table, TableGrid grid, bool bottom, LayoutContext context)
    {
        float y = 0;
        foreach (LayoutBox caption in grid.Captions)
        {
            if (IsBelow(caption) != bottom)
                continue;
            BlockLayout.Layout(caption, table.Width, null, context, formattingRoot: true);
            caption.X = caption.Margin.Left;
            caption.Y = y + caption.Margin.Top;
            y += caption.Margin.Top + caption.Height + caption.Margin.Bottom;
        }
        return y;
    }

    // The grid at gridTop (from the table's border-box top): column widths, cells, rows, which fill the room given, and row
    // groups. Returns its height inside the table's border and padding.
    private static float LayoutGrid(
        LayoutBox table,
        TableGrid grid,
        float contentWidth,
        float room,
        bool asksForHeight,
        float gridTop,
        LayoutContext context
    )
    {
        TableColumn[] columns = Columns(table, context);
        float sx = grid.SpacingX;
        float sy = grid.SpacingY;
        int count = columns.Length;
        float assignable = Math.Max(0, contentWidth - (count > 0 ? (count + 1) * sx : 0));
        Distribute(columns, 0, count, assignable, grid.DevicePixelRatio);
        // Each column's distance from the start of the table: its place, but in a table from right to left.
        var left = new float[count + 1];
        left[0] = table.ContentLeft + sx;
        for (int c = 0; c < count; c++)
            left[c + 1] = left[c] + columns[c].Width + sx;

        foreach (TableCell cell in grid.Cells)
            LayoutCell(cell, left[cell.Column + cell.ColumnSpan] - sx - left[cell.Column], asksForHeight, context);

        float[] heights = RowHeights(grid, out float?[] baselines, out float[] own, context);
        float[] groups = GrowGroups(grid, heights, own, room, context);
        float before = count > 0 ? sx : 0;
        float sectionX = table.ContentLeft + before;
        float sectionWidth = Math.Max(0, contentWidth - 2 * sx);
        bool isRightToLeft = table.Flow.IsRightToLeft;
        if (isRightToLeft)
            sectionX = table.ContentLeft + (contentWidth - before - sectionWidth);
        var top = new float[grid.Rows.Count];
        var bottom = new float[grid.Rows.Count];
        float y = gridTop;
        for (int s = 0, r = 0; s < groups.Length; s++)
        {
            LayoutBox section = grid.Sections[s];
            // Spacing lies before each row, and none before a group without rows.
            section.DropSlices(context);
            section.X = sectionX;
            section.Y = y + (HasRow() ? sy : 0);
            section.Width = sectionWidth;
            if (!HasRow())
                y += groups[s];
            for (; HasRow(); r++)
            {
                y += sy;
                LayoutBox row = grid.Rows[r].Box;
                row.DropSlices(context);
                row.X = 0;
                row.Y = y - section.Y;
                row.Width = sectionWidth;
                row.Height = heights[r];
                top[r] = y;
                y += heights[r];
                bottom[r] = y;
            }
            section.Height = y - section.Y;

            bool HasRow() => r < heights.Length && ReferenceEquals(grid.Rows[r].Section, section);
        }

        // Without a cell aligned to it, the first row's baseline is the lowest bottom of its cells' content boxes (CSS 2.1 §17.5.3).
        float? lowest = null;
        foreach (TableCell cell in grid.Cells)
        {
            LayoutBox box = cell.Box;
            if (cell.Row == 0)
                lowest = Math.Max(lowest ?? 0, heights[0] - box.Border.Bottom - box.Padding.Bottom);
            int lastRow = cell.Row + cell.RowSpan - 1;
            float height = top[lastRow] + heights[lastRow] - top[cell.Row];
            box.X = isRightToLeft ? Mirrored(left[cell.Column]) - box.Width - sectionX : left[cell.Column] - sectionX;
            box.Y = 0;
            if (box.Crossing is { } crossing)
            {
                crossing.FillRow(box, height, Align(box), context);
                box.Height = height;
                continue;
            }
            if (cell.IsFilled)
                Fill(cell, height, context);
            float content = box.ContentExtent + box.Border.Vertical + box.Padding.Vertical;
            float offset =
                cell.Baseline is { } baseline && baselines[cell.Row] is { } rowBaseline
                    ? (
                        box.Children.TrueForAll(child => child.IsOutOfFlow || BoxTreeBuilder.IsCollapsibleWhiteSpace(child))
                            ? 0
                            : rowBaseline - baseline
                    )
                    : Align(box) switch
                    {
                        "middle" => BoxStyles.Snap((height - content) / 2, grid.DevicePixelRatio),
                        "bottom" => height - content,
                        _ => 0,
                    };
            if (offset > 0)
                ShiftContent(box, offset);
            box.Height = height;
            if (!box.IsAnonymous && box.Style.LengthOrNull(BoxStyles.Height, null) is not null)
                box.DefiniteHeight = box.ContentHeight;
        }
        foreach (TableColumnBox covered in grid.ColumnBoxes)
        {
            LayoutBox box = covered.Box;
            box.X = count == 0 ? 0 : left[covered.First] - (covered.First == covered.Last ? sx : 0);
            box.Width = Math.Max(0, left[covered.Last] - sx - left[covered.First]);
            if (isRightToLeft && count > 0)
                box.X = Mirrored(box.X) - box.Width;
            (box.Y, box.Height) =
                heights.Length == 0 ? (0, 0)
                : covered.First == covered.Last ? (top[0], 0)
                : (top[0], bottom[^1] - top[0]);
        }
        if (grid.Collapse && heights.Length > 0)
            (grid.ColumnLines, grid.RowLines, grid.RowTops) = (
                isRightToLeft ? Array.ConvertAll(left, Mirrored) : left,
                [top[0], .. bottom],
                top
            );
        table.ContainerBaseline = heights.Length > 0 && (baselines[0] ?? lowest) is { } first ? top[0] + first : null;
        float used = y - gridTop + (heights.Length > 0 || groups.Length > 0 && count > 0 ? sy : 0);
        // What the groups shared counts the spacing of one without rows, which then takes none.
        return heights.Length > 0 ? Math.Max(used, room) : used;

        float Mirrored(float x) => table.ContentLeft + (contentWidth - (x - table.ContentLeft));
    }

    private static string Align(LayoutBox cell)
    {
        if (cell.IsAnonymous)
            return "baseline";
        string keyword = cell.Style.BlockAlignment() ?? cell.Style.Keyword(BoxStyles.VerticalAlign);
        return keyword is "top" or "middle" or "bottom" ? keyword : "baseline";
    }

    // Cells inside each other that are laid out twice: with every one of them the work doubles.
    private const int MaxFilledCells = 8;

    // A cell at its width, laid out as a formatting context root; its baseline is its first line's, or its content
    // box's bottom without one (CSS 2.1 §17.5.3).
    private static void LayoutCell(TableCell cell, float width, bool asksForHeight, LayoutContext context)
    {
        LayoutBox box = cell.Box;
        float bp = BorderOf(box).Horizontal + PaddingOf(box, width).Horizontal;
        bool asks = AsksForHeight(box, asksForHeight);
        cell.IsFilled =
            asks && box.Crossing is null && context.FilledCells < MaxFilledCells && BlockLayout.HoldsPercentHeight(box);
        context.FilledCells += cell.IsFilled ? 1 : 0;
        BlockLayout.Layout(box, width, null, context, formattingRoot: true, contentWidth: Math.Max(0, width - bp));
        // A column of a fixed table can be narrower than the edges of its cells.
        box.Width = Math.Min(box.Width, width);
        context.FilledCells -= cell.IsFilled ? 1 : 0;
        if (asks)
            LeaveOutScrollers(box, context);
        cell.Baseline = BaselineOf(box, context);
    }

    // As in Chrome a cell without content has none, and one with nothing but out-of-flow boxes has one but does not move to it.
    private static float? BaselineOf(LayoutBox box, LayoutContext context) =>
        box.Crossing is not null || Align(box) != "baseline" ? null
        : BlockLayout.FirstBaseline(box, context) is { } baseline ? baseline
        : box.Children.Count > 0 ? box.ContentTop + box.ContentExtent
        : null;

    // Whether a percentage of the cell's height means something: Chrome asks for a height of the cell or of its table, and not
    // of its row.
    private static bool AsksForHeight(LayoutBox cell, bool asksForHeight) =>
        asksForHeight || !cell.IsAnonymous && cell.Style.Get(BoxStyles.Height) is CssNumeric;

    // What scrolls in a percentage of the cell's height does not make the cell higher.
    private static void LeaveOutScrollers(LayoutBox cell, LayoutContext context)
    {
        if (cell.ChildrenInline || cell.Crossing is not null)
            return;
        float left = 0;
        foreach (LayoutBox child in cell.Children)
            if (
                child is { IsScrollContainer: true, IsAnonymous: false, IsOutOfFlow: false, IsFloat: false }
                && child.Style.Get(BoxStyles.Height) is CssNumeric { HasPercent: true }
                && child.Style.Keyword(BoxStyles.OverflowY) is "auto" or "scroll"
            )
                left += child.Height;
        if (left == 0)
            return;
        cell.ContentExtent = Math.Max(0, cell.ContentExtent - left);
        float edges = cell.Border.Vertical + cell.Padding.Vertical;
        float own = cell.IsAnonymous ? 0 : cell.Style.LengthOrNull(BoxStyles.Height, null) ?? 0;
        bool isWhole = cell.IsAnonymous || context.IsQuirky || cell.Style.IsBorderBox();
        cell.Height = Math.Max(cell.ContentExtent + edges, isWhole ? own : own + edges);
    }

    // Lays a cell's content out again at the height the rows have given it.
    private static void Fill(TableCell cell, float height, LayoutContext context)
    {
        LayoutBox box = cell.Box;
        (float x, float y, float width) = (box.X, box.Y, box.Width);
        if (context.OverBudget)
        {
            context.BudgetSpent = true;
            return;
        }
        context.FilledCells++;
        BlockLayout.Layout(
            box,
            width,
            null,
            context,
            formattingRoot: true,
            contentWidth: box.ContentWidth,
            contentHeight: Math.Max(0, height - box.Border.Vertical - box.Padding.Vertical)
        );
        context.FilledCells--;
        (box.X, box.Y) = (x, y);
        if (cell.Baseline is not null)
            cell.Baseline = BaselineOf(box, context);
    }

    // Row heights: a row's specified height, its cells' heights, and its baseline-aligned cells' ascent and descent
    // around the row's baseline; a cell spanning rows that are too short for it grows them in proportion to their
    // heights, or the last one when they have none. own: the heights without spanning cells.
    private static float[] RowHeights(TableGrid grid, out float?[] baselines, out float[] own, LayoutContext context)
    {
        int count = grid.Rows.Count;
        var heights = new float[count];
        baselines = new float?[count];
        for (int r = 0; r < count; r++)
        {
            LayoutBox row = grid.Rows[r].Box;
            if (!row.IsAnonymous && row.Style.Get(BoxStyles.Height) is CssNumeric { HasPercent: false } height)
                heights[r] = Math.Max(0, row.Style.Snap(height.Resolve(row.Style.Lengths, 0)));
        }
        foreach (TableCell cell in grid.Cells)
            if (cell.Baseline is { } baseline)
                baselines[cell.Row] = Math.Max(baselines[cell.Row] ?? 0, baseline);
        foreach (TableCell cell in grid.Cells)
        {
            if (cell.RowSpan != 1)
                continue;
            LayoutBox box = cell.Box;
            float needed = box.Height;
            // Moved down to the baseline, a cell needs room for its content, not for the height it asks for.
            if (cell.Baseline is { } baseline)
            {
                float filled = box.ContentTop + box.ContentExtent + box.Padding.Bottom + box.Border.Bottom;
                needed = Math.Max(needed, baselines[cell.Row]!.Value - baseline + filled);
            }
            heights[cell.Row] = Math.Max(heights[cell.Row], needed);
        }
        own = [.. heights];
        bool[]? isFixed = null;
        foreach (TableCell cell in grid.Cells)
        {
            if (cell.RowSpan == 1)
                continue;
            isFixed ??= AskedHeights(grid).IsFixed;
            context.Step(cell.RowSpan);
            int end = cell.Row + cell.RowSpan;
            float have = (cell.RowSpan - 1) * grid.SpacingY;
            for (int r = cell.Row; r < end; r++)
                have += heights[r];
            float excess = cell.Box.Height - have;
            if (excess <= 0)
                continue;
            float total = have - (cell.RowSpan - 1) * grid.SpacingY;
            float free = 0;
            for (int r = cell.Row; r < end; r++)
                if (!isFixed[r])
                    free += heights[r];
            // Rows with a height of their own keep it while there are others to grow.
            bool keepsFixed = free > 0;
            if (keepsFixed)
                total = free;
            // The last row with a height takes the rest, so that rounding gives an empty row none.
            int last = end - 1;
            while (total > 0 && (heights[last] == 0 || keepsFixed && isFixed[last]))
                last--;
            float given = 0;
            for (int r = cell.Row; r < last && total > 0; r++)
            {
                if (keepsFixed && isFixed[r])
                    continue;
                float share = Share(excess, heights[r], total, grid.DevicePixelRatio);
                heights[r] += share;
                given += share;
            }
            heights[last] += excess - given;
        }
        return heights;
    }

    // Row groups share the room their table has over their rows, as in Chrome: the bodies take all of it, those without rows
    // too, or all groups in a table without a body. They grow in proportion to their rows' heights without spanning cells, and
    // their rows with them. Returns the height of each group.
    private static float[] GrowGroups(TableGrid grid, float[] heights, float[] own, float room, LayoutContext context)
    {
        List<LayoutBox> sections = grid.Sections;
        context.Step(heights.Length + sections.Count);
        var sizes = new float[sections.Count];
        // Each group's first row, then the end.
        var starts = new int[sections.Count + 1];
        for (int s = 0; s < sizes.Length; s++)
        {
            int row = starts[s];
            for (; row < own.Length && ReferenceEquals(grid.Rows[row].Section, sections[s]); row++)
                sizes[s] += own[row] + (row > starts[s] ? grid.SpacingY : 0);
            starts[s + 1] = row;
        }
        float extra = room - sizes.Sum() - (sizes.Length + 1) * grid.SpacingY;
        if (extra <= 0)
            return sizes;

        bool hasBody = sections.Exists(IsBody);
        List<int> growing = [.. Enumerable.Range(0, sizes.Length).Where(s => !hasBody || IsBody(sections[s]))];
        float whole = growing.Sum(s => sizes[s]);
        if (whole > 0)
            growing.RemoveAll(s => sizes[s] == 0);
        (float?[] percents, bool[] isFixed) = AskedHeights(grid);
        float left = extra;
        foreach (int s in growing)
        {
            float share =
                s == growing[^1] ? left
                : whole > 0 ? Share(extra, sizes[s], whole, grid.DevicePixelRatio)
                : Share(extra, 1, growing.Count, grid.DevicePixelRatio);
            left -= share;
            sizes[s] += share;
            for (int r = starts[s]; r < starts[s + 1]; r++)
                share -= heights[r] - own[r];
            GrowRows(grid, heights, percents, isFixed, starts[s], starts[s + 1], share, sizes[s]);
        }
        return sizes;

        bool IsBody(LayoutBox section) => !ReferenceEquals(section, grid.Head) && !ReferenceEquals(section, grid.Foot);
    }

    // What the rows and their cells of one row ask for: a percentage of the row group's height, or a height, percentages
    // included, that lets other rows grow first.
    private static (float?[] Percents, bool[] IsFixed) AskedHeights(TableGrid grid)
    {
        var percents = new float?[grid.Rows.Count];
        var isFixed = new bool[grid.Rows.Count];
        for (int r = 0; r < grid.Rows.Count; r++)
            Note(r, grid.Rows[r].Box);
        foreach (TableCell cell in grid.Cells)
            if (cell.RowSpan == 1)
                Note(cell.Row, cell.Box);
        return (percents, isFixed);

        void Note(int row, LayoutBox box)
        {
            if (box.IsAnonymous || box.Style.Get(BoxStyles.Height) is not CssNumeric height)
                return;
            isFixed[row] = true;
            if (height is CssNumericLiteral { Unit: CssUnit.Percent, Value: var percent })
                percents[row] = Math.Max(percents[row] ?? 0, (float)percent);
        }
    }

    // The rows of a group first grow to their percentages of its new height. The rest goes to those without a height of their
    // own in proportion to what they have, else in equal parts to those that have nothing, else to all.
    private static void GrowRows(
        TableGrid grid,
        float[] heights,
        float?[] percents,
        bool[] isFixed,
        int start,
        int end,
        float extra,
        float whole
    )
    {
        var wanted = new float[end - start];
        float percentsLeft = 100;
        for (int r = start; r < end; r++)
        {
            if (percents[r] is not { } percent)
                continue;
            percent = Math.Min(percent, percentsLeft);
            percentsLeft -= percent;
            wanted[r - start] = Math.Max(0, Share(whole, percent, 100, grid.DevicePixelRatio) - heights[r]);
        }
        extra -= Give(Math.Min(extra, wanted.Sum()));
        for (int pass = 0; extra > 0 && pass < 4; pass++)
        {
            for (int r = start; r < end; r++)
                wanted[r - start] = pass switch
                {
                    0 => isFixed[r] ? 0 : heights[r],
                    1 => !isFixed[r] && heights[r] == 0 ? 1 : 0,
                    2 => heights[r] == 0 ? 1 : 0,
                    _ => heights[r],
                };
            extra -= Give(extra);
        }

        // Shares an amount out by the rows' wants, the last one taking what rounding leaves; returns what was given.
        float Give(float amount)
        {
            float total = wanted.Sum();
            if (total <= 0 || amount <= 0)
                return 0;
            float rest = amount;
            int last = Array.FindLastIndex(wanted, want => want > 0);
            for (int i = 0; i <= last; i++)
            {
                float share = i == last ? rest : Share(amount, wanted[i], total, grid.DevicePixelRatio);
                heights[start + i] += share;
                rest -= share;
            }
            return amount;
        }
    }

    // Moves a laid-out box's content down: its lines and inline-level boxes, or its block-level children.
    internal static void ShiftContent(LayoutBox box, float dy, int from = 0)
    {
        if (!box.ChildrenInline)
        {
            for (int c = from; c < box.Children.Count; c++)
            {
                LayoutBox child = box.Children[c];
                if (child.IsOutOfFlow)
                    child.StaticY += dy;
                else
                    child.Y += dy;
            }
            return;
        }
        foreach (LineBox line in box.Lines ?? [])
        {
            line.Top += dy;
            line.Baseline += dy;
            for (int i = 0; i < line.Fragments.Count; i++)
                line.Fragments[i] = line.Fragments[i] with { Rect = line.Fragments[i].Rect.Offset(0, dy) };
        }
        ShiftInline(box.Children, dy);
    }

    private static void ShiftInline(List<LayoutBox> boxes, float dy)
    {
        foreach (LayoutBox child in boxes)
        {
            if (child.IsOutOfFlow)
                child.StaticY += dy;
            else if (child.Kind is BoxKind.Atomic or BoxKind.Block)
                child.Y += dy;
            else
            {
                if (child.Fragments is { } fragments)
                    for (int i = 0; i < fragments.Count; i++)
                        fragments[i] = fragments[i].Offset(0, dy);
                if (child.Kind == BoxKind.Inline)
                    ShiftInline(child.Children, dy);
            }
        }
    }

    // The collapsing border model (CSS 2.1 §17.6.2): each edge between grid lines takes the border that wins among the
    // cells, rows, row groups and the table meeting there; a cell's and the table's border widths are half of the
    // widest edge on each side, and the table paints each edge once, at its whole width.
    private sealed class CollapsedBorders(LayoutBox table, TableGrid grid, LayoutBudget budget)
    {
        // Far larger grids keep their cells' own edges against their rows and the table.
        private const long MaxSlots = 1 << 22;

        private readonly int _rows = grid.Rows.Count;
        private readonly int _columns = grid.ColumnCount;
        private readonly Dictionary<ComputedStyle, Edge[]> _borders = new(ReferenceEqualityComparer.Instance);

        // The sides of boxes that lie before a column and after it.
        private readonly (int Before, int After) _sides = table.Flow.IsRightToLeft ? (1, 3) : (3, 1);

        // Each row's row group, counted from the top, and what rows, row groups and the table give to each line between rows.
        private readonly int[] _groups = new int[grid.Rows.Count];
        private readonly Edge[] _lines = new Edge[grid.Rows.Count + 1];

        // One more than the index of the cell at each slot, 0 for none.
        private int[]? _slots;

        // Order: the place of the border's box among the cells, then the rows, the row groups and the table.
        private readonly record struct Edge(BorderSide Side, int Order, bool IsHidden)
        {
            internal float Width => Side.Width;

            // The winner of two borders meeting at an edge.
            internal static Edge Better(Edge a, Edge b) =>
                a.IsHidden ? a
                : b.IsHidden || Compare(a, b) < 0 ? b
                : a;

            // Above 0 when a is the stronger: the wider one, then the one of the stronger style, then of the earlier box.
            internal static int Compare(Edge a, Edge b)
            {
                int order = a.Width.CompareTo(b.Width);
                if (order == 0)
                    order = Strength(a.Side.Style).CompareTo(Strength(b.Side.Style));
                return order == 0 && a.Width > 0 ? b.Order.CompareTo(a.Order) : order;
            }

            private static int Strength(BorderLineStyle style) =>
                style switch
                {
                    BorderLineStyle.Double => 6,
                    BorderLineStyle.Solid => 5,
                    BorderLineStyle.Dashed => 4,
                    BorderLineStyle.Dotted => 3,
                    BorderLineStyle.Ridge => 2,
                    BorderLineStyle.Groove => 1,
                    _ => 0,
                };
        }

        internal void Resolve()
        {
            table.CollapsedBorder = default(BoxEdges);
            // As in Chrome, a table without cells has no border.
            if (_rows == 0 || _columns == 0)
                return;
            if ((long)_rows * _columns <= MaxSlots)
            {
                budget.Step(_rows * _columns / 8);
                _slots = new int[_rows * _columns];
                // Where cells overlap, the first one has the slot.
                for (int i = grid.Cells.Count - 1; i >= 0; i--)
                {
                    TableCell cell = grid.Cells[i];
                    for (int r = cell.Row; r < cell.Row + cell.RowSpan; r++)
                        _slots.AsSpan(r * _columns + cell.Column, cell.ColumnSpan).Fill(i + 1);
                }
            }
            for (int r = 1; r < _rows; r++)
                _groups[r] = _groups[r - 1] + (ReferenceEquals(grid.Rows[r].Section, grid.Rows[r - 1].Section) ? 0 : 1);
            budget.Step(4 * (_rows + _columns));
            for (int r = 0; r <= _rows; r++)
                _lines[r] = Line(r);

            for (int i = 0; i < grid.Cells.Count; i++)
            {
                TableCell cell = grid.Cells[i];
                budget.Step(8 * (cell.ColumnSpan + cell.RowSpan) + cell.ColumnSpan * cell.RowSpan / 8);
                (int row, int column, int endRow, int endColumn) = (
                    cell.Row,
                    cell.Column,
                    cell.Row + cell.RowSpan,
                    cell.Column + cell.ColumnSpan
                );
                (Edge top, Edge after, Edge bottom, Edge before) = Around(row, column, endRow, endColumn, i);
                cell.Box.CollapsedBorder = Halves(top, after, bottom, before);
                if (_slots is not null)
                    continue;
                Add(new CollapsedLine(true, row, column, endColumn, 0, 0, top.Side));
                Add(new CollapsedLine(false, endColumn, row, endRow, 0, 0, after.Side));
                Add(new CollapsedLine(true, endRow, column, endColumn, 0, 0, bottom.Side));
                Add(new CollapsedLine(false, column, row, endRow, 0, 0, before.Side));
            }
            (Edge tableTop, Edge tableAfter, Edge tableBottom, Edge tableBefore) = Around(0, 0, _rows, _columns, -1);
            table.CollapsedBorder = Halves(tableTop, tableAfter, tableBottom, tableBefore);
            if (_slots is not null)
                AddLines();
        }

        private BoxEdges Halves(Edge top, Edge after, Edge bottom, Edge before)
        {
            (Edge right, Edge left) = _sides.Before == 3 ? (after, before) : (before, after);
            return new(top.Width / 2, right.Width / 2, bottom.Width / 2, left.Width / 2);
        }

        // The widest edge on each side of the slots from (row, column) to before (endRow, endColumn).
        private (Edge Top, Edge After, Edge Bottom, Edge Before) Around(
            int row,
            int column,
            int endRow,
            int endColumn,
            int asking
        )
        {
            Edge top = default,
                after = default,
                bottom = default,
                before = default;
            for (int c = column; c < endColumn; c++)
            {
                top = Widest(top, Horizontal(row, c, asking));
                bottom = Widest(bottom, Horizontal(endRow, c, asking));
            }
            for (int r = row; r < endRow; r++)
            {
                before = Widest(before, Vertical(r, column, asking));
                after = Widest(after, Vertical(r, endColumn, asking));
            }
            return (top, after, bottom, before);
        }

        private static Edge Widest(Edge a, Edge b) => b.Width > a.Width ? b : a;

        // Each edge once, in the order Chrome paints them: where edges meet, the strongest covers the joint and the others stop
        // at it, and edges as strong as each other all cover it.
        private void AddLines()
        {
            // One more on each side, without a border.
            var across = new Edge[_columns + 2];
            var above = new Edge[_columns + 1];
            var below = new Edge[_columns + 1];
            // The indexes of the lines that may go on past the joint.
            var down = new int[_columns + 1];
            Array.Fill(down, -1);
            (bool[] rowsApart, bool[] columnsApart) = Apart();
            for (int r = 0; r <= _rows; r++)
            {
                budget.Step(2 * _columns);
                for (int c = 0; c < _columns; c++)
                    across[c + 1] = Horizontal(r, c, -1);
                for (int c = 0; c <= _columns; c++)
                    below[c] = r < _rows ? Vertical(r, c, -1) : default;
                // A row group paints the line that ends it before the next group its other lines.
                bool isBetween = r > 0 && r < _rows && _groups[r] != _groups[r - 1];
                int line = -1;
                for (int c = 0; c <= _columns; c++)
                {
                    if (!isBetween)
                        AddVertical(c);
                    AddHorizontal(c);
                }
                for (int c = 0; isBetween && c <= _columns; c++)
                    AddVertical(c);
                (above, below) = (below, above);

                void AddVertical(int c)
                {
                    int block = Edge.Compare(above[c], below[c]);
                    Edge horizontal = Edge.Compare(across[c], across[c + 1]) > 0 ? across[c] : across[c + 1];
                    int stronger = Edge.Compare(horizontal, block > 0 ? above[c] : below[c]);
                    down[c] = Join(
                        down[c],
                        new CollapsedLine(false, c, r, r + 1, 0, 0, below[c].Side),
                        stronger <= 0 && block >= 0,
                        stronger <= 0 && block <= 0,
                        horizontal.Side,
                        isShared: stronger == 0,
                        rowsApart[r]
                    );
                }

                void AddHorizontal(int c)
                {
                    int inline = Edge.Compare(across[c], across[c + 1]);
                    Edge vertical = Edge.Compare(above[c], below[c]) > 0 ? above[c] : below[c];
                    int stronger = Edge.Compare(inline > 0 ? across[c] : across[c + 1], vertical);
                    line = Join(
                        line,
                        new CollapsedLine(true, r, c, c + 1, 0, 0, across[c + 1].Side),
                        stronger >= 0 && inline >= 0,
                        stronger >= 0 && inline <= 0,
                        vertical.Side,
                        isShared: stronger == 0,
                        columnsApart[c]
                    );
                }
            }
        }

        // The lines between rows and between columns past which no crossing line goes on: beside a row or a column without a cell
        // of its own, whose piece may have no length and is not painted then, and where a group without rows, which has no
        // lines, lies between two rows.
        private (bool[] Rows, bool[] Columns) Apart()
        {
            var rows = new bool[_rows + 1];
            var columns = new bool[_columns + 1];
            var filledRows = new bool[_rows];
            var filledColumns = new bool[_columns];
            foreach (TableCell cell in grid.Cells)
            {
                filledRows[cell.Row] |= cell.RowSpan == 1;
                filledColumns[cell.Column] |= cell.ColumnSpan == 1;
            }
            for (int r = 0; r < _rows; r++)
                if (!filledRows[r])
                    rows[r] = rows[r + 1] = true;
            for (int c = 0; c < _columns; c++)
                if (!filledColumns[c])
                    columns[c] = columns[c + 1] = true;
            int row = 0;
            foreach (LayoutBox section in grid.Sections)
            {
                int first = row;
                while (row < _rows && ReferenceEquals(grid.Rows[row].Section, section))
                    row++;
                if (row == first)
                    rows[row] = true;
            }
            return (rows, columns);
        }

        // At a joint with a crossing border, which may cover it as well, a line ends and the next one begins; or the line goes
        // on, where that shows no difference. Returns the index of the line that starts or goes on, -1 for none.
        private int Join(
            int index,
            CollapsedLine next,
            bool covers,
            bool nextCovers,
            BorderSide crossing,
            bool isShared,
            bool isApart
        )
        {
            float half = crossing.Width / 2;
            if (index >= 0)
            {
                CollapsedLine line = grid.Lines[index];
                BorderSide side = line.Side;
                bool isPlain = side.Style is BorderLineStyle.Solid or BorderLineStyle.Double;
                bool goesOn =
                    !isApart
                    && side == next.Side
                    && side.Style is not (BorderLineStyle.Dashed or BorderLineStyle.Dotted)
                    && (
                        half == 0
                        || (
                            (covers || nextCovers)
                            && (!isShared || (isPlain && crossing == side))
                            && (!covers || !nextCovers || side.Color.A >= 1)
                        )
                    );
                if (goesOn)
                {
                    grid.Lines[index] = line with { To = next.To };
                    return index;
                }
                grid.Lines[index] = line with { End = covers ? half : -half };
            }
            return Add(next with { Start = nextCovers ? half : -half });
        }

        private int Add(CollapsedLine line)
        {
            if (!line.Side.IsVisible || !budget.TakeContent(LayoutLimits.BytesPerTableLine))
                return -1;
            grid.Lines.Add(line);
            return grid.Lines.Count - 1;
        }

        // The cell at a slot, or -1; without the slot map, only the cell asking.
        private int At(int row, int column, int asking)
        {
            if (row < 0 || row >= _rows || column < 0 || column >= _columns)
                return -1;
            if (_slots is not null)
                return _slots[row * _columns + column] - 1;
            if (asking < 0)
                return -1;
            TableCell cell = grid.Cells[asking];
            return
                row >= cell.Row
                && row < cell.Row + cell.RowSpan
                && column >= cell.Column
                && column < cell.Column + cell.ColumnSpan
                ? asking
                : -1;
        }

        // The edge above row r (the grid's bottom for r = rows) at a column.
        private Edge Horizontal(int r, int column, int asking)
        {
            int above = At(r - 1, column, asking);
            int below = At(r, column, asking);
            if (above >= 0 && above == below)
                return default;
            Edge edge = _lines[r];
            if (above >= 0)
                edge = Edge.Better(edge, OfCell(above, 2));
            return below >= 0 ? Edge.Better(edge, OfCell(below, 0)) : edge;
        }

        // The edge before a column (after the grid for column = columns) in row r.
        private Edge Vertical(int r, int column, int asking)
        {
            int before = At(r, column - 1, asking);
            int after = At(r, column, asking);
            if (before >= 0 && before == after)
                return default;
            Edge edge =
                column == 0 ? Outer(r, _sides.Before)
                : column == _columns ? Outer(r, _sides.After)
                : default;
            if (before >= 0)
                edge = Edge.Better(edge, OfCell(before, _sides.After));
            return after >= 0 ? Edge.Better(edge, OfCell(after, _sides.Before)) : edge;
        }

        // What the rows, row groups and the table meeting at the line above row r give to it.
        private Edge Line(int r)
        {
            bool isOuter = r == 0 || r == _rows;
            Edge edge = isOuter ? OfTable(r == 0 ? 0 : 2) : default;
            bool endsGroup = isOuter || _groups[r - 1] != _groups[r];
            if (r > 0)
                edge = Edge.Better(edge, endsGroup ? Edge.Better(OfRow(r - 1, 2), OfGroup(r - 1, 2)) : OfRow(r - 1, 2));
            if (r < _rows)
                edge = Edge.Better(edge, endsGroup ? Edge.Better(OfRow(r, 0), OfGroup(r, 0)) : OfRow(r, 0));
            return edge;
        }

        // What a row, its group and the table give to the grid's left or right.
        private Edge Outer(int r, int side) => Edge.Better(Edge.Better(OfRow(r, side), OfGroup(r, side)), OfTable(side));

        private Edge OfCell(int index, int side) => Of(grid.Cells[index].Box, side, index);

        private Edge OfRow(int r, int side) => Of(grid.Rows[r].Box, side, grid.Cells.Count + r);

        private Edge OfGroup(int r, int side) => Of(grid.Rows[r].Section, side, grid.Cells.Count + _rows + _groups[r]);

        private Edge OfTable(int side) => Of(table, side, int.MaxValue);

        private Edge Of(LayoutBox box, int side, int order)
        {
            if (box.IsAnonymous)
                return default;
            if (!_borders.TryGetValue(box.Style, out Edge[]? borders))
                _borders[box.Style] = borders = Borders(box.Style);
            return borders[side] with { Order = order };
        }

        private static Edge[] Borders(ComputedStyle style)
        {
            BoxEdges widths = style.BorderWidths();
            Edge Border(int side, float width)
            {
                BorderSide line = style.Side(side, width);
                // CSS 2.1 §17.6.2: in this model inset is drawn as ridge, and outset as groove.
                BorderLineStyle shown = line.Style switch
                {
                    BorderLineStyle.Inset => BorderLineStyle.Ridge,
                    BorderLineStyle.Outset => BorderLineStyle.Groove,
                    _ => line.Style,
                };
                return new Edge(line with { Style = shown }, 0, style.BorderStyle(side) == "hidden");
            }
            return [Border(0, widths.Top), Border(1, widths.Right), Border(2, widths.Bottom), Border(3, widths.Left)];
        }
    }
}
