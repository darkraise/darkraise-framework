using G = Darkraise.Css.Values.CssPropertyGrammars;

namespace Darkraise.Css.Values;

/// <summary>
/// CSS Grid's track lists, areas and line placement. A track list is a space list of <see cref="CssLineNames"/>,
/// track sizes and <c>repeat()</c> functions (a count or <c>auto-fill</c>/<c>auto-fit</c>, then a space list).
/// </summary>
internal static class CssGridGrammars
{
    // <track-breadth>: a non-negative length or percentage, a flex, or an intrinsic keyword.
    private static CssValue? Breadth(CssValueReader reader, bool flex)
    {
        if (CssGrammar.Keyword(reader, "auto", "min-content", "max-content") is { } keyword)
            return keyword;
        if (flex && CssGrammar.Numeric(reader, k => k == CssNumericKind.Flex, nonNegative: true) is { } fr)
            return fr;
        return CssGrammar.LengthPercentage(reader, nonNegative: true);
    }

    // <track-size>: a breadth, minmax(<inflexible>, <breadth>) or fit-content(<lp>).
    internal static CssValue? TrackSize(CssValueReader reader)
    {
        if (Breadth(reader, flex: true) is { } breadth)
            return breadth;
        if (G.FitContentFunction(reader) is { } fit)
            return fit;
        if (reader.Peek is not CssFunction function || !function.Name.Equals("minmax", StringComparison.OrdinalIgnoreCase))
            return null;
        var arguments = new CssValueReader(function.Arguments);
        if (Breadth(arguments, flex: false) is not { } min || !arguments.TryComma())
            return null;
        if (Breadth(arguments, flex: true) is not { } max || !arguments.AtEnd)
            return null;
        reader.Next();
        return new CssFunctionValue("minmax", [min, max]);
    }

    // A size whose minimum or maximum is a length or percentage, as an auto repetition needs.
    private static bool IsFixed(CssValue size) =>
        size switch
        {
            CssNumeric numeric => numeric.Kind != CssNumericKind.Flex,
            CssFunctionValue { Name: "minmax" } minmax => IsFixed(minmax.Arguments[0]) || IsFixed(minmax.Arguments[1]),
            _ => false,
        };

    internal static CssLineNames? LineNames(CssValueReader reader)
    {
        if (reader.Peek is not CssSimpleBlock { Opening: CssTokenKind.OpenBracket } block)
            return null;
        var contents = new CssValueReader(block.Contents);
        var names = new List<string>();
        while (CssGrammar.CustomIdent(contents, "span", "auto") is { } name)
            names.Add(name);
        if (!contents.AtEnd)
            return null;
        reader.Next();
        return new CssLineNames(names);
    }

    // none | [<line-names>? [<track-size> | repeat()]]+ <line-names>?, with at most one auto repetition, whose sizes
    // and the list's other sizes are then fixed.
    internal static CssValue? TrackList(CssValueReader reader)
    {
        if (reader.TryKeyword("none"))
            return CssKeyword.None;
        return reader.TryKeyword("subgrid") ? SubgridItems(reader) : TrackListItems(reader, allowRepeat: true);
    }

    // subgrid [<line-names> | repeat(<integer [1,∞]> | auto-fill, <line-names>+)]*, with at most one auto repetition
    private static CssValueList? SubgridItems(CssValueReader reader)
    {
        var items = new List<CssValue> { CssKeyword.Of("subgrid") };
        bool autoRepeat = false;
        while (true)
        {
            if (LineNames(reader) is { } names)
            {
                items.Add(names);
                continue;
            }
            if (reader.Peek is not CssFunction function || !function.Name.Equals("repeat", StringComparison.OrdinalIgnoreCase))
                return new CssValueList(items, CssSeparator.Space);
            var arguments = new CssValueReader(function.Arguments);
            CssValue? count = CssGrammar.Keyword(arguments, "auto-fill");
            if (count is not null && autoRepeat)
                return null;
            autoRepeat |= count is not null;
            if (count is null && CssGrammar.Integer(arguments, minimum: 1) is { } n)
                count = CssNumeric.Number(Math.Min(n, 10_000));
            if (count is null || !arguments.TryComma())
                return null;
            var repeated = new List<CssValue>();
            while (LineNames(arguments) is { } inner)
                repeated.Add(inner);
            if (repeated.Count == 0 || !arguments.AtEnd)
                return null;
            reader.Next();
            items.Add(new CssFunctionValue("repeat", [count, new CssValueList(repeated, CssSeparator.Space)]));
        }
    }

    private static CssValueList? TrackListItems(CssValueReader reader, bool allowRepeat)
    {
        var items = new List<CssValue>();
        int sizes = 0;
        bool autoRepeat = false;
        bool allFixed = true;
        while (!reader.AtEnd)
        {
            if (LineNames(reader) is { } names)
            {
                if (items.Count > 0 && items[^1] is CssLineNames)
                    return null;
                items.Add(names);
            }
            else if (allowRepeat && Repeat(reader) is { } repeat)
            {
                if (repeat.Arguments[0] is CssKeyword)
                {
                    if (autoRepeat)
                        return null;
                    autoRepeat = true;
                }
                else
                {
                    allFixed &= ((CssValueList)repeat.Arguments[1]).Items.All(i => i is CssLineNames || IsFixed(i));
                }
                items.Add(repeat);
                sizes++;
            }
            else if (TrackSize(reader) is { } size)
            {
                allFixed &= IsFixed(size);
                items.Add(size);
                sizes++;
            }
            else
            {
                break;
            }
        }
        if (sizes == 0 || (autoRepeat && !allFixed))
            return null;
        return new CssValueList(items, CssSeparator.Space);
    }

    // repeat(<integer [1,∞]> | auto-fill | auto-fit, [<line-names>? <track-size>]+ <line-names>?)
    private static CssFunctionValue? Repeat(CssValueReader reader)
    {
        if (reader.Peek is not CssFunction function || !function.Name.Equals("repeat", StringComparison.OrdinalIgnoreCase))
            return null;
        var arguments = new CssValueReader(function.Arguments);
        CssValue? count = CssGrammar.Keyword(arguments, "auto-fill", "auto-fit");
        if (count is null && CssGrammar.Integer(arguments, minimum: 1) is { } n)
            count = CssNumeric.Number(Math.Min(n, 10_000));
        if (count is null || !arguments.TryComma())
            return null;
        if (TrackListItems(arguments, allowRepeat: false) is not { } tracks || !arguments.AtEnd)
            return null;
        if (count is CssKeyword && !tracks.Items.All(i => i is CssLineNames || IsFixed(i)))
            return null;
        reader.Next();
        return new CssFunctionValue("repeat", [count, tracks]);
    }

    // grid-auto-rows and grid-auto-columns: one or more track sizes.
    internal static CssValue? AutoTracks(CssValueReader reader)
    {
        var sizes = new List<CssValue>();
        while (TrackSize(reader) is { } size)
            sizes.Add(size);
        return sizes.Count switch
        {
            0 => null,
            1 => sizes[0],
            _ => new CssValueList(sizes, CssSeparator.Space),
        };
    }

    internal static CssValue? AutoFlow(CssValueReader reader)
    {
        CssKeyword? direction = CssGrammar.Keyword(reader, "row", "column");
        bool dense = reader.TryKeyword("dense");
        direction ??= CssGrammar.Keyword(reader, "row", "column");
        if (direction is null && !dense)
            return null;
        return dense ? CssKeyword.Of($"{direction?.Name ?? "row"} dense") : direction;
    }

    // none | <string>+: each string a row of cell names, every name's cells one rectangle.
    internal static CssValue? Areas(CssValueReader reader)
    {
        if (reader.TryKeyword("none"))
            return CssKeyword.None;
        var rows = new List<IReadOnlyList<string?>>();
        while (CssGrammar.String(reader) is { } row)
        {
            if (AreaRow(row.Text) is not { } cells || (rows.Count > 0 && cells.Count != rows[0].Count))
                return null;
            rows.Add(cells);
        }
        if (rows.Count == 0 || rows[0].Count == 0 || !Rectangular(rows))
            return null;
        return new CssGridAreas(rows);
    }

    private static List<string?>? AreaRow(string text)
    {
        var cells = new List<string?>();
        int i = 0;
        while (i < text.Length)
        {
            char c = text[i];
            if (c is ' ' or '\t' or '\n' or '\r' or '\f')
            {
                i++;
            }
            else if (c == '.')
            {
                while (i < text.Length && text[i] == '.')
                    i++;
                cells.Add(null);
            }
            else if (IsNameCodePoint(c))
            {
                int start = i;
                while (i < text.Length && IsNameCodePoint(text[i]))
                    i++;
                cells.Add(text[start..i]);
            }
            else
            {
                return null;
            }
        }
        return cells;
    }

    private static bool IsNameCodePoint(char c) => char.IsAsciiLetterOrDigit(c) || c is '-' or '_' || c >= 0x80;

    private static bool Rectangular(List<IReadOnlyList<string?>> rows)
    {
        var bounds = new Dictionary<string, (int Top, int Left, int Bottom, int Right, int Cells)>(StringComparer.Ordinal);
        for (int r = 0; r < rows.Count; r++)
        {
            for (int c = 0; c < rows[r].Count; c++)
            {
                if (rows[r][c] is not { } name)
                    continue;
                bounds[name] = bounds.TryGetValue(name, out var b)
                    ? (Math.Min(b.Top, r), Math.Min(b.Left, c), Math.Max(b.Bottom, r), Math.Max(b.Right, c), b.Cells + 1)
                    : (r, c, r, c, 1);
            }
        }
        return bounds.Values.All(b => (b.Bottom - b.Top + 1) * (b.Right - b.Left + 1) == b.Cells);
    }

    // auto | <custom-ident> | [<integer> && <custom-ident>?] | [span && [<integer [1,∞]> || <custom-ident>]]
    internal static CssValue? Line(CssValueReader reader)
    {
        if (reader.TryKeyword("auto"))
            return CssKeyword.Auto;
        bool span = false;
        int? number = null;
        string? name = null;
        for (int i = 0; i < 3; i++)
        {
            if (!span && reader.TryKeyword("span"))
                span = true;
            else if (number is null && CssGrammar.Integer(reader) is { } n)
                number = n;
            else if (name is null && CssGrammar.CustomIdent(reader, "span", "auto") is { } ident)
                name = ident;
            else
                break;
        }
        if (number == 0 || (span && number < 0) || (number is null && name is null))
            return null;
        if (!span && number is null)
            return new CssCustomIdent(name!);
        var items = new List<CssValue>(3);
        if (span)
            items.Add(CssKeyword.Of("span"));
        items.Add(CssNumeric.Number(number ?? 1));
        if (name is not null)
            items.Add(new CssCustomIdent(name));
        return new CssValueList(items, CssSeparator.Space);
    }

    // grid-row, grid-column: start [/ end]; a missing end copies a start that is a name alone, else auto.
    internal static readonly Func<CssValueReader, CssValue?[]?> LinePair = reader =>
    {
        if (Line(reader) is not { } start)
            return null;
        CssValue? end = null;
        if (reader.TryDelim('/'))
        {
            end = Line(reader);
            if (end is null)
                return null;
        }
        return [start, end ?? Copy(start)];
    };

    private static CssValue Copy(CssValue line) => line is CssCustomIdent ? line : CssKeyword.Auto;

    // grid-area: row-start / column-start / row-end / column-end.
    internal static readonly Func<CssValueReader, CssValue?[]?> Area = reader =>
    {
        var lines = new List<CssValue>(4);
        do
        {
            if (lines.Count == 4 || Line(reader) is not { } line)
                return null;
            lines.Add(line);
        } while (reader.TryDelim('/'));
        CssValue rowStart = lines[0];
        CssValue columnStart = lines.Count > 1 ? lines[1] : Copy(rowStart);
        CssValue rowEnd = lines.Count > 2 ? lines[2] : Copy(rowStart);
        CssValue columnEnd = lines.Count > 3 ? lines[3] : Copy(columnStart);
        return [rowStart, columnStart, rowEnd, columnEnd];
    };

    // grid-template: none | <rows> / <columns> | [<line-names>? <string> <track-size>? <line-names>?]+ [/ <columns>]?
    // Longhands: rows, columns, areas.
    internal static readonly Func<CssValueReader, CssValue?[]?> Template = reader =>
    {
        int start = reader.Position;
        if (reader.TryKeyword("none") && reader.AtEnd)
            return [CssKeyword.None, CssKeyword.None, CssKeyword.None];
        reader.Position = start;
        if (TrackList(reader) is { } rows && reader.TryDelim('/'))
        {
            if (TrackList(reader) is not { } columns)
                return null;
            return [rows, columns, CssKeyword.None];
        }
        reader.Position = start;
        return TemplateWithAreas(reader);
    };

    private static CssValue?[]? TemplateWithAreas(CssValueReader reader)
    {
        var rowItems = new List<CssValue>();
        var areaRows = new List<IReadOnlyList<string?>>();
        while (!reader.AtEnd && !reader.PeekDelim('/'))
        {
            CssLineNames? before = LineNames(reader);
            if (CssGrammar.String(reader) is not { } row || AreaRow(row.Text) is not { } cells)
                return null;
            if (areaRows.Count > 0 && cells.Count != areaRows[0].Count)
                return null;
            areaRows.Add(cells);
            // Names after one row and before the next join into one set.
            if (before is not null)
            {
                if (rowItems.Count > 0 && rowItems[^1] is CssLineNames previous)
                    rowItems[^1] = new CssLineNames([.. previous.Names, .. before.Names]);
                else
                    rowItems.Add(before);
            }
            rowItems.Add(TrackSize(reader) ?? CssKeyword.Auto);
            if (LineNames(reader) is { } after)
                rowItems.Add(after);
        }
        if (areaRows.Count == 0 || areaRows[0].Count == 0 || !Rectangular(areaRows))
            return null;
        CssValue columns = CssKeyword.None;
        if (reader.TryDelim('/'))
        {
            if (TrackListItems(reader, allowRepeat: false) is not { } explicitColumns)
                return null;
            columns = explicitColumns;
        }
        return [new CssValueList(rowItems, CssSeparator.Space), columns, new CssGridAreas(areaRows)];
    }

    // grid: <grid-template> | <rows> / [auto-flow && dense?] <auto-columns>? | [auto-flow && dense?] <auto-rows>? /
    // <columns>. Longhands: template rows, columns and areas, auto rows and columns, auto flow.
    internal static readonly Func<CssValueReader, CssValue?[]?> Grid = reader =>
    {
        int start = reader.Position;
        if (Template(reader) is { } template && reader.AtEnd)
            return [template[0], template[1], template[2], null, null, null];
        reader.Position = start;

        if (AutoFlowKeyword(reader) is { } rowFlow)
        {
            CssValue? autoRows = AutoTracks(reader);
            if (!reader.TryDelim('/') || TrackList(reader) is not { } columns)
                return null;
            return
            [
                CssKeyword.None,
                columns,
                CssKeyword.None,
                autoRows,
                null,
                rowFlow ? CssKeyword.Of("row dense") : CssKeyword.Of("row"),
            ];
        }
        if (TrackList(reader) is not { } rows || !reader.TryDelim('/'))
            return null;
        if (AutoFlowKeyword(reader) is not { } columnFlow)
            return null;
        CssValue? autoColumns = AutoTracks(reader);
        return
        [
            rows,
            CssKeyword.None,
            CssKeyword.None,
            null,
            autoColumns,
            columnFlow ? CssKeyword.Of("column dense") : CssKeyword.Of("column"),
        ];
    };

    // auto-flow && dense?: whether dense was given, or null without auto-flow.
    private static bool? AutoFlowKeyword(CssValueReader reader)
    {
        int start = reader.Position;
        bool dense = reader.TryKeyword("dense");
        if (!reader.TryKeyword("auto-flow"))
        {
            reader.Position = start;
            return null;
        }
        return dense || reader.TryKeyword("dense");
    }
}
