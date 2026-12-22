using Darkraise.Css;
using Darkraise.Css.Values;

namespace Darkraise.Layout;

/// <summary>A cell's place in its table's grid, and what its layout found.</summary>
internal sealed class TableCell(LayoutBox box, int row, int column, int rowSpan, int columnSpan)
{
    internal LayoutBox Box { get; } = box;

    internal int Row { get; } = row;

    internal int Column { get; set; } = column;

    internal int RowSpan { get; } = rowSpan;

    internal int ColumnSpan { get; set; } = columnSpan;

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

    // A cell of the column has a fixed width.
    internal bool Constrained;

    internal float Width;
}

/// <summary>A table's grid: its captions, its row groups in visual order, its rows and cells.</summary>
internal sealed class TableGrid
{
    internal List<LayoutBox> Captions { get; } = [];

    internal List<LayoutBox> Sections { get; } = [];

    internal List<TableRow> Rows { get; } = [];

    internal List<TableCell> Cells { get; } = [];

    // The widths the document's columns and column groups give to the grid's first columns.
    internal List<TableLayout.Contribution> ColumnWidths { get; } = [];

    internal int ColumnCount { get; set; }

    internal bool Collapse { get; init; }

    internal float SpacingX { get; init; }

    internal float SpacingY { get; init; }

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
        var grid = new TableGrid
        {
            Collapse = collapse,
            SpacingX = sx,
            SpacingY = sy,
        };
        LayoutBox? head = null;
        LayoutBox? foot = null;
        var bodies = new List<LayoutBox>();
        foreach (LayoutBox child in table.Children)
        {
            if (child.Part == TablePart.Caption)
                grid.Captions.Add(child);
            else if (child.Part == TablePart.RowGroup)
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
        MergeColumns(grid);
        if (collapse)
            new CollapsedBorders(table, grid, budget).Resolve();
        return grid;
    }

    // A column's box gives its widths to each column it spans, a column group's to the columns it spans when it holds none,
    // and its width to those it holds that have none.
    private static void AddColumn(TableGrid grid, LayoutBox box, Contribution? group, LayoutBudget budget)
    {
        Contribution widths = ColumnWidths(box, group);
        if (box.Children.Count > 0)
        {
            foreach (LayoutBox column in box.Children)
                AddColumn(grid, column, widths, budget);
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
    }

    private static Contribution ColumnWidths(LayoutBox box, Contribution? group)
    {
        ComputedStyle style = box.Style;
        float? Fixed(CssProperty property) =>
            style.Get(property) is CssNumeric { HasPercent: false } numeric
                ? Math.Max(0, BoxStyles.Snap(numeric.Resolve(style.Lengths, 0)))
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
        foreach (TableCell cell in grid.Cells)
        {
            int last = merged[cell.Column + cell.ColumnSpan - 1];
            cell.Column = merged[cell.Column];
            cell.ColumnSpan = last - cell.Column + 1;
        }
        grid.ColumnCount = count;
    }

    private static (float X, float Y) Spacing(ComputedStyle style) =>
        style.Get(BoxStyles.BorderSpacing) is CssValueList { Items: [CssNumeric x, CssNumeric y] }
            ? (BoxStyles.Snap(x.Resolve(style.Lengths, 0)), BoxStyles.Snap(y.Resolve(style.Lengths, 0)))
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
        box.IsAnonymous || box.Part is TablePart.Row or TablePart.RowGroup
            ? default
            : box.CollapsedBorder ?? box.Style.BorderWidths();

    internal static BoxEdges PaddingOf(LayoutBox box, float? basis) =>
        box.IsAnonymous
        || box.Part is TablePart.Row or TablePart.RowGroup
        || (box.Part == TablePart.Table && box.CollapsedBorder is not null)
            ? default
            : box.Style.PaddingEdges(basis);

    // Intrinsic widths.

    internal readonly record struct Contribution(float Min, float Max, float? Percent, bool Constrained);

    // A table's min-content and max-content content-box widths: its columns' and its spacing (and its captions').
    internal static (float Min, float Max) Intrinsic(LayoutBox table, LayoutContext context)
    {
        TableGrid grid = table.Table!;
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
        if (table.Style.LengthOrNull(BoxStyles.Width, null) is null)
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
            if (percents > 0)
                max = Math.Max(max, Math.Min(widest + spacing, float.MaxValue / 4));
        }
        float edges = BorderOf(table).Horizontal + PaddingOf(table, null).Horizontal;
        foreach (LayoutBox caption in grid.Captions)
            min = Math.Max(min, BlockLayout.Intrinsic(caption, context).Min - edges);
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
        (float min, float max) = Intrinsic(table, context);
        ComputedStyle style = table.Style;
        bool borderBox = style.IsBorderBox();
        float width = specified is { } given ? Math.Max(given, min) : Math.Min(Math.Max(min, available), max);
        if (style.LengthOrNull(BoxStyles.MaxWidth, cbWidth) is { } maxWidth)
            width = Math.Min(width, borderBox ? maxWidth - bp : maxWidth);
        if (style.LengthOrNull(BoxStyles.MinWidth, cbWidth) is { } minWidth)
            width = Math.Max(width, borderBox ? minWidth - bp : minWidth);
        return Math.Max(width, min);
    }

    // The columns' constraints, from the cells that span one column, then those that span more, fewest first.
    private static TableColumn[] Columns(LayoutBox table, LayoutContext context)
    {
        TableGrid grid = table.Table!;
        context.Step(grid.ColumnCount / 8);
        if (grid.ColumnsPass == context.Pass)
            return grid.Columns;
        var columns = new TableColumn[grid.ColumnCount];
        for (int i = 0; i < columns.Length; i++)
            columns[i] = new TableColumn();
        for (int i = 0; i < grid.ColumnWidths.Count; i++)
            Encompass(columns[i], grid.ColumnWidths[i]);
        List<(TableCell Cell, Contribution Contribution)>? spanning = null;
        foreach (TableCell cell in grid.Cells)
        {
            Contribution contribution = Contribute(cell.Box, context);
            if (cell.ColumnSpan == 1)
                Encompass(columns[cell.Column], contribution);
            else
                (spanning ??= []).Add((cell, contribution));
        }
        if (spanning is not null)
        {
            // OrderBy is stable: cells of one span keep their grid order.
            foreach ((TableCell cell, Contribution contribution) in spanning.OrderBy(s => s.Cell.ColumnSpan))
            {
                context.Step(8 * cell.ColumnSpan);
                DistributeSpanning(columns, cell, contribution, grid.SpacingX);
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
                ? Math.Max(0, BoxStyles.Snap(numeric.Resolve(style.Lengths, 0))) is var v && borderBox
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
    private static void DistributeSpanning(TableColumn[] columns, TableCell cell, Contribution contribution, float spacingX)
    {
        int start = cell.Column;
        int end = start + cell.ColumnSpan;
        float between = (cell.ColumnSpan - 1) * spacingX;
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
        Distribute(columns, start, end, Math.Max(0, contribution.Min - between));
        for (int i = start; i < end; i++)
            columns[i].Min = Math.Max(columns[i].Min, columns[i].Width);
        Distribute(columns, start, end, Math.Max(0, contribution.Max - between));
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
    private static float PercentWidth(TableColumn column, float target) =>
        Math.Max(column.Min, BoxStyles.Snap(target * column.Percent!.Value / 100));

    // Distributes a width to columns (CSS Tables 3 §3.10, as TablesNG does it): the first guess that reaches the target
    // says which columns grow from the previous guess, each in proportion to its own growth; past the max-content guess
    // the auto columns grow in proportion to their max-content widths, else the fixed ones, else the percentage ones.
    // Each column's share is truncated to layout units, and what rounding leaves goes to the last growing column.
    private static void Distribute(TableColumn[] columns, int start, int end, float target)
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
                float size = PercentWidth(column, target);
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
                    float growth = PercentWidth(column, target) - column.Min;
                    float delta =
                        increases[1] > 0 ? Share(distributable, growth, increases[1]) : Share(distributable, 1, percentCount);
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
                        column.Width = PercentWidth(column, target);
                    else if (column.Constrained)
                    {
                        float delta =
                            increases[2] > 0
                                ? Share(distributable, column.Max - column.Min, increases[2])
                                : Share(distributable, 1, fixedCount);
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
                        column.Width = PercentWidth(column, target);
                    else if (column.Constrained)
                        column.Width = column.Max;
                    else if (exact)
                        column.Width = column.Max;
                    else
                    {
                        float delta =
                            increases[3] > 0
                                ? Share(distributable, column.Max - column.Min, increases[3])
                                : Share(distributable, 1, autoCount);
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
                    column.Width = kind == 2 ? PercentWidth(column, target) : column.Max;
                    if (kind != growing)
                        continue;
                    float delta = kind switch
                    {
                        0 => autoMax > 0 ? Share(distributable, column.Max, autoMax) : Share(distributable, 1, autoCount),
                        1 => fixedMax > 0 ? Share(distributable, column.Max, fixedMax) : Share(distributable, 1, fixedCount),
                        _ => totalPercent > 0
                            ? Share(distributable, column.Percent!.Value, totalPercent)
                            : Share(distributable, 1, percentCount),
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

    private static float Share(float distributable, float part, float whole) =>
        BoxStyles.Snap((double)distributable * part / whole);

    // Layout.

    // Lays out a table whose border box is laid out at its used width: its captions and its grid. Returns the content
    // height (the captions' and the grid's).
    internal static float Layout(LayoutBox table, float contentWidth, LayoutContext context)
    {
        TableGrid grid = table.Table!;
        float captionsAbove = PlaceCaptions(table, grid, bottom: false, 0, context);
        float gridTop = captionsAbove + table.ContentTop;
        float gridHeight = LayoutGrid(table, grid, contentWidth, gridTop, context);
        float below = gridTop + gridHeight + table.Border.Bottom + table.Padding.Bottom;
        float captionsBelow = PlaceCaptions(table, grid, bottom: true, below, context);
        table.GridArea = new LayoutRect(
            0,
            captionsAbove,
            table.Width,
            table.Border.Vertical + table.Padding.Vertical + gridHeight
        );
        foreach (LayoutBox child in table.Children)
        {
            if (child.IsOutOfFlow)
            {
                child.StaticX = table.ContentLeft;
                child.StaticY = gridTop;
            }
        }
        return captionsAbove + gridHeight + captionsBelow;
    }

    // Captions on one side, stacked from y with their margins (a caption is a formatting context root); returns
    // their height.
    private static float PlaceCaptions(LayoutBox table, TableGrid grid, bool bottom, float y, LayoutContext context)
    {
        float start = y;
        foreach (LayoutBox caption in grid.Captions)
        {
            if ((caption.Style.Keyword(BoxStyles.CaptionSide) == "bottom") != bottom)
                continue;
            BlockLayout.Layout(caption, table.Width, null, context, formattingRoot: true);
            caption.X = caption.Margin.Left;
            caption.Y = y + caption.Margin.Top;
            y += caption.Margin.Top + caption.Height + caption.Margin.Bottom;
        }
        return y - start;
    }

    // The grid at gridTop (from the table's border-box top): column widths, cells, rows and row groups. Returns its
    // height inside the table's border and padding.
    private static float LayoutGrid(LayoutBox table, TableGrid grid, float contentWidth, float gridTop, LayoutContext context)
    {
        TableColumn[] columns = Columns(table, context);
        float sx = grid.SpacingX;
        float sy = grid.SpacingY;
        int count = columns.Length;
        float assignable = Math.Max(0, contentWidth - (count > 0 ? (count + 1) * sx : 0));
        Distribute(columns, 0, count, assignable);
        var left = new float[count + 1];
        left[0] = table.ContentLeft + sx;
        for (int c = 0; c < count; c++)
            left[c + 1] = left[c] + columns[c].Width + sx;

        foreach (TableCell cell in grid.Cells)
            LayoutCell(cell, left[cell.Column + cell.ColumnSpan] - sx - left[cell.Column], context);

        float[] heights = RowHeights(grid, out float?[] baselines, context);
        float sectionX = table.ContentLeft + sx;
        float sectionWidth = Math.Max(0, contentWidth - 2 * sx);
        var top = new float[grid.Rows.Count];
        float y = gridTop + (grid.Rows.Count > 0 ? sy : 0);
        int r = 0;
        foreach (LayoutBox section in grid.Sections)
        {
            section.X = sectionX;
            section.Y = y;
            section.Width = sectionWidth;
            float end = y;
            for (; r < grid.Rows.Count && ReferenceEquals(grid.Rows[r].Section, section); r++)
            {
                LayoutBox row = grid.Rows[r].Box;
                row.X = 0;
                row.Y = y - section.Y;
                row.Width = sectionWidth;
                row.Height = heights[r];
                top[r] = y;
                end = y + heights[r];
                y = end + sy;
            }
            section.Height = end - section.Y;
            SetStatic(section);
        }
        foreach (TableRow row in grid.Rows)
            SetStatic(row.Box);

        foreach (TableCell cell in grid.Cells)
        {
            LayoutBox box = cell.Box;
            int lastRow = cell.Row + cell.RowSpan - 1;
            float height = top[lastRow] + heights[lastRow] - top[cell.Row];
            box.X = left[cell.Column] - sectionX;
            box.Y = 0;
            float content = box.ContentExtent + box.Border.Vertical + box.Padding.Vertical;
            float offset =
                cell.Baseline is { } baseline && baselines[cell.Row] is { } rowBaseline
                    ? rowBaseline - baseline
                    : Align(box) switch
                    {
                        "middle" => BoxStyles.Snap((height - content) / 2),
                        "bottom" => height - content,
                        _ => 0,
                    };
            if (offset > 0)
                ShiftContent(box, offset);
            box.Height = height;
            if (!box.IsAnonymous && box.Style.LengthOrNull(BoxStyles.Height, null) is not null)
                box.DefiniteHeight = box.ContentHeight;
        }
        table.ContainerBaseline = grid.Rows.Count > 0 && baselines[0] is { } first ? top[0] + first : null;
        return grid.Rows.Count > 0 ? y - gridTop : 0;
    }

    // Out-of-flow children of a row group or row start where it does.
    private static void SetStatic(LayoutBox box)
    {
        foreach (LayoutBox child in box.Children)
        {
            if (child.IsOutOfFlow)
                (child.StaticX, child.StaticY) = (0, 0);
        }
    }

    private static string Align(LayoutBox cell)
    {
        if (cell.IsAnonymous)
            return "baseline";
        string keyword = cell.Style.Keyword(BoxStyles.VerticalAlign);
        return keyword is "top" or "middle" or "bottom" ? keyword : "baseline";
    }

    // A cell at its width, laid out as a formatting context root; its baseline is its first line's, or its content
    // box's bottom without one (CSS 2.1 §17.5.3).
    private static void LayoutCell(TableCell cell, float width, LayoutContext context)
    {
        LayoutBox box = cell.Box;
        float bp = BorderOf(box).Horizontal + PaddingOf(box, width).Horizontal;
        BlockLayout.Layout(box, width, null, context, formattingRoot: true, contentWidth: Math.Max(0, width - bp));
        cell.Baseline =
            Align(box) == "baseline" ? BlockLayout.FirstBaseline(box, context) ?? box.ContentTop + box.ContentExtent : null;
    }

    // Row heights: a row's specified height, its cells' heights, and its baseline-aligned cells' ascent and descent
    // around the row's baseline; a cell spanning rows that are too short for it grows them in proportion to their
    // heights, or the last one when they have none.
    private static float[] RowHeights(TableGrid grid, out float?[] baselines, LayoutContext context)
    {
        int count = grid.Rows.Count;
        var heights = new float[count];
        baselines = new float?[count];
        for (int r = 0; r < count; r++)
        {
            LayoutBox row = grid.Rows[r].Box;
            if (!row.IsAnonymous && row.Style.Get(BoxStyles.Height) is CssNumeric { HasPercent: false } height)
                heights[r] = Math.Max(0, BoxStyles.Snap(height.Resolve(row.Style.Lengths, 0)));
        }
        foreach (TableCell cell in grid.Cells)
            if (cell.Baseline is { } baseline)
                baselines[cell.Row] = Math.Max(baselines[cell.Row] ?? 0, baseline);
        foreach (TableCell cell in grid.Cells)
        {
            if (cell.RowSpan != 1)
                continue;
            float needed = cell.Baseline is { } baseline
                ? baselines[cell.Row]!.Value - baseline + cell.Box.Height
                : cell.Box.Height;
            heights[cell.Row] = Math.Max(heights[cell.Row], needed);
        }
        foreach (TableCell cell in grid.Cells)
        {
            if (cell.RowSpan == 1)
                continue;
            context.Step(cell.RowSpan);
            int end = cell.Row + cell.RowSpan;
            float have = (cell.RowSpan - 1) * grid.SpacingY;
            for (int r = cell.Row; r < end; r++)
                have += heights[r];
            float excess = cell.Box.Height - have;
            if (excess <= 0)
                continue;
            float total = have - (cell.RowSpan - 1) * grid.SpacingY;
            float given = 0;
            for (int r = cell.Row; r < end - 1 && total > 0; r++)
            {
                float share = BoxStyles.Snap((double)excess * heights[r] / total);
                heights[r] += share;
                given += share;
            }
            heights[end - 1] += excess - given;
        }
        return heights;
    }

    // Moves a laid-out box's content down: its lines and inline-level boxes, or its block-level children.
    internal static void ShiftContent(LayoutBox box, float dy)
    {
        if (!box.ChildrenInline)
        {
            foreach (LayoutBox child in box.Children)
            {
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
    // widest edge on each side.
    private sealed class CollapsedBorders(LayoutBox table, TableGrid grid, LayoutBudget budget)
    {
        // Far larger grids keep their cells' own edges against their rows and the table.
        private const long MaxSlots = 1 << 22;

        private readonly int _rows = grid.Rows.Count;
        private readonly int _columns = grid.ColumnCount;
        private TableCell?[]? _slots;

        private readonly record struct Edge(float Width, int Rank, int Origin, ComputedStyle? Style, int Side)
        {
            internal const int Hidden = 9;

            internal static Edge Of(LayoutBox box, int side, int origin)
            {
                if (box.IsAnonymous)
                    return default;
                ComputedStyle style = box.Style;
                int rank = style.BorderStyle(side) switch
                {
                    "hidden" => Hidden,
                    "double" => 8,
                    "solid" => 7,
                    "dashed" => 6,
                    "dotted" => 5,
                    "ridge" => 4,
                    "outset" => 3,
                    "groove" => 2,
                    "inset" => 1,
                    _ => 0,
                };
                float width = side switch
                {
                    0 => style.BorderWidths().Top,
                    1 => style.BorderWidths().Right,
                    2 => style.BorderWidths().Bottom,
                    _ => style.BorderWidths().Left,
                };
                return rank is 0 or Hidden ? default(Edge) with { Rank = rank } : new Edge(width, rank, origin, style, side);
            }

            // The winner of two borders meeting at an edge; on a full tie the first, the one further up or left.
            internal static Edge Better(Edge a, Edge b)
            {
                if (a.Rank == Hidden)
                    return a;
                if (b.Rank == Hidden)
                    return b;
                if (b.Rank == 0)
                    return a;
                if (a.Rank == 0)
                    return b;
                if (a.Width != b.Width)
                    return b.Width > a.Width ? b : a;
                if (a.Rank != b.Rank)
                    return b.Rank > a.Rank ? b : a;
                return b.Origin > a.Origin ? b : a;
            }
        }

        private const int TableOrigin = 0;
        private const int SectionOrigin = 1;
        private const int RowOrigin = 2;
        private const int CellOrigin = 3;

        internal void Resolve()
        {
            if ((long)_rows * _columns <= MaxSlots)
            {
                budget.Step(_rows * _columns / 8);
                _slots = new TableCell?[_rows * _columns];
                foreach (TableCell cell in grid.Cells)
                    for (int r = cell.Row; r < cell.Row + cell.RowSpan; r++)
                    for (int c = cell.Column; c < cell.Column + cell.ColumnSpan; c++)
                        _slots[r * _columns + c] ??= cell;
            }
            foreach (TableCell cell in grid.Cells)
            {
                budget.Step(8 * (cell.ColumnSpan + cell.RowSpan) + cell.ColumnSpan * cell.RowSpan / 8);
                Edge top = default,
                    bottom = default,
                    left = default,
                    right = default;
                for (int c = cell.Column; c < cell.Column + cell.ColumnSpan; c++)
                {
                    top = Widest(top, Horizontal(cell.Row, c, cell));
                    bottom = Widest(bottom, Horizontal(cell.Row + cell.RowSpan, c, cell));
                }
                for (int r = cell.Row; r < cell.Row + cell.RowSpan; r++)
                {
                    left = Widest(left, Vertical(r, cell.Column, cell));
                    right = Widest(right, Vertical(r, cell.Column + cell.ColumnSpan, cell));
                }
                cell.Box.CollapsedBorder = new BoxEdges(top.Width / 2, right.Width / 2, bottom.Width / 2, left.Width / 2);
                cell.Box.CollapsedEdges = [Painted(top), Painted(right), Painted(bottom), Painted(left)];
            }
            Edge tableTop = default,
                tableBottom = default,
                tableLeft = default,
                tableRight = default;
            budget.Step(4 * (_rows + _columns));
            if (_rows > 0 && _columns > 0)
            {
                for (int c = 0; c < _columns; c++)
                {
                    tableTop = Widest(tableTop, Horizontal(0, c, null));
                    tableBottom = Widest(tableBottom, Horizontal(_rows, c, null));
                }
                for (int r = 0; r < _rows; r++)
                {
                    tableLeft = Widest(tableLeft, Vertical(r, 0, null));
                    tableRight = Widest(tableRight, Vertical(r, _columns, null));
                }
            }
            else
            {
                (tableTop, tableRight, tableBottom, tableLeft) = (
                    Edge.Of(table, 0, TableOrigin),
                    Edge.Of(table, 1, TableOrigin),
                    Edge.Of(table, 2, TableOrigin),
                    Edge.Of(table, 3, TableOrigin)
                );
            }
            table.CollapsedBorder = new BoxEdges(
                tableTop.Width / 2,
                tableRight.Width / 2,
                tableBottom.Width / 2,
                tableLeft.Width / 2
            );
            table.CollapsedEdges = [Painted(tableTop), Painted(tableRight), Painted(tableBottom), Painted(tableLeft)];
        }

        private static Edge Widest(Edge a, Edge b) => b.Width > a.Width ? b : a;

        private (ComputedStyle Style, int Side) Painted(Edge edge) =>
            edge.Style is { } style ? (style, edge.Side) : (table.Style, 0);

        // The cell at a slot; without the slot map, only the cell asking.
        private TableCell? At(int row, int column, TableCell? asking)
        {
            if (row < 0 || row >= _rows || column < 0 || column >= _columns)
                return null;
            if (_slots is not null)
                return _slots[row * _columns + column];
            return
                asking is not null
                && row >= asking.Row
                && row < asking.Row + asking.RowSpan
                && column >= asking.Column
                && column < asking.Column + asking.ColumnSpan
                ? asking
                : null;
        }

        private LayoutBox Section(int row) => grid.Rows[row].Section;

        // The edge above row r (the grid's bottom for r = rows) at a column.
        private Edge Horizontal(int r, int column, TableCell? asking)
        {
            TableCell? above = At(r - 1, column, asking);
            TableCell? below = At(r, column, asking);
            if (above is not null && ReferenceEquals(above, below))
                return default;
            Edge edge = default;
            bool sectionEdge = r == 0 || r == _rows || !ReferenceEquals(Section(r - 1), Section(r));
            if (r == 0)
                edge = Edge.Of(table, 0, TableOrigin);
            else
            {
                if (above is not null)
                    edge = Edge.Better(edge, Edge.Of(above.Box, 2, CellOrigin));
                edge = Edge.Better(edge, Edge.Of(grid.Rows[r - 1].Box, 2, RowOrigin));
                if (sectionEdge)
                    edge = Edge.Better(edge, Edge.Of(Section(r - 1), 2, SectionOrigin));
            }
            if (r == _rows)
                return Edge.Better(edge, Edge.Of(table, 2, TableOrigin));
            if (sectionEdge)
                edge = Edge.Better(edge, Edge.Of(Section(r), 0, SectionOrigin));
            edge = Edge.Better(edge, Edge.Of(grid.Rows[r].Box, 0, RowOrigin));
            return below is not null ? Edge.Better(edge, Edge.Of(below.Box, 0, CellOrigin)) : edge;
        }

        // The edge left of a column (the grid's right for column = columns) in row r.
        private Edge Vertical(int r, int column, TableCell? asking)
        {
            TableCell? left = At(r, column - 1, asking);
            TableCell? right = At(r, column, asking);
            if (left is not null && ReferenceEquals(left, right))
                return default;
            Edge edge = default;
            if (column == 0)
            {
                edge = Edge.Of(table, 3, TableOrigin);
                edge = Edge.Better(edge, Edge.Of(Section(r), 3, SectionOrigin));
                edge = Edge.Better(edge, Edge.Of(grid.Rows[r].Box, 3, RowOrigin));
            }
            else if (left is not null)
                edge = Edge.Better(edge, Edge.Of(left.Box, 1, CellOrigin));
            if (column == _columns)
            {
                edge = Edge.Better(edge, Edge.Of(grid.Rows[r].Box, 1, RowOrigin));
                edge = Edge.Better(edge, Edge.Of(Section(r), 1, SectionOrigin));
                return Edge.Better(edge, Edge.Of(table, 1, TableOrigin));
            }
            return right is not null ? Edge.Better(edge, Edge.Of(right.Box, 3, CellOrigin)) : edge;
        }
    }
}
