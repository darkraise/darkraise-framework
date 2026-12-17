using System.Globalization;
using System.Text;
using Darkraise.Git.Diff;
using Darkraise.Git.Log;
using Darkraise.Git.Staging;
using Darkraise.Win32UI.Theming;

namespace Darkraise.Win32UI.Controls;

public enum DiffViewMode
{
    Unified,
    SideBySide,
}

public enum DiffHunkAction
{
    Stage,
    Unstage,
    Discard,
}

public sealed class DiffHunkActionEventArgs(int hunkIndex, DiffHunkAction action) : EventArgs
{
    public int HunkIndex { get; } = hunkIndex;

    public DiffHunkAction Action { get; } = action;
}

internal enum DiffRowKind
{
    HunkHeader,
    Line,
    Pair,
}

internal enum DiffPlaceholder
{
    None,
    Empty,
    Binary,
    Truncated,
    NoContent,
    Preparing,
    Failed,
}

// A highlighted run inside a cell's text: the part of a changed line that differs from its counterpart.
internal readonly record struct DiffSpan(int Start, int Length)
{
    public static readonly DiffSpan None = new(0, 0);

    public bool IsEmpty => Length == 0;
}

// A place in a long line: the character a rune starts at and the display cell it starts in.
internal readonly record struct DiffCellStop(int Character, int Cell);

// The part of a long line to draw, and where it starts relative to the text column's left edge.
internal readonly record struct DiffTextWindow(int Start, int End, double X);

// Line is the cell's index in its hunk's Lines: the index a DiffLineRef names. Cells is the text's display cells. A text
// over LongLineCells has CellStops, the first rune at or after every CellStopInterval-th display cell, so a view finds a
// scrolled position without walking the line.
internal sealed record DiffCell(
    DiffLineKind Kind,
    int? OldNumber,
    int? NewNumber,
    string Text,
    DiffSpan Highlight,
    int Line = -1,
    int Cells = 0,
    DiffCellStop[]? CellStops = null
);

// Unified rows are HunkHeader or Line (the cell in Left). Side-by-side rows are HunkHeader or Pair: the old side in
// Left, the new side in Right, either null where the other side has more lines; a context cell sits on both sides.
internal sealed record DiffRow(DiffRowKind Kind, int HunkIndex, string Header, DiffCell? Left, DiffCell? Right);

// MaxTextLength is the longest line in characters; WidestText is the line that takes the most display cells, the
// one a view measures to find how far the text can scroll, and WidestCells is how many it takes.
internal sealed record DiffLayoutResult(
    IReadOnlyList<DiffRow> Rows,
    int NumberDigits,
    int MaxTextLength,
    string WidestText = "",
    int WidestCells = 0
);

// Tracks the longest and the widest line while a layout is built.
internal sealed class DiffTextExtent
{
    public int WidestCells { get; private set; }

    public int MaxLength { get; private set; }

    public string WidestText { get; private set; } = "";

    public void Add(string text, int cells)
    {
        MaxLength = Math.Max(MaxLength, text.Length);
        if (cells <= WidestCells)
            return;
        WidestCells = cells;
        WidestText = text;
    }
}

// Unified: [old number][new number][marker][text]. Side by side: each half is [number][marker][text].
internal readonly record struct DiffColumns(float Gutter, float Marker, float Half);

// Pure layout for DiffView: everything here is testable without a window or a drawing context.
[ThemeExempt(
    "diff row geometry: number padding, marker column, text inset and hunk-button padding are drawing "
        + "geometry the layout tests pin, not page spacing"
)]
internal static class DiffLayout
{
    // A changed line with its index in the hunk and the text a row shows.
    private readonly record struct ChangedLine(DiffLine Line, int Index, string Text);

    // Per thread, since views build on pool threads: a test reads the difference around one Build on its own thread.
    [ThreadStatic]
    internal static int ExpandTabsCallsForTest;

    public const int TabWidth = 4;
    public const float NumberPadding = 6f;
    public const float MarkerWidth = 16f;
    public const float TextPadding = 4f;
    public const float ActionPadding = 8f;
    public const float ActionGap = 4f;

    // A line of more cells is drawn in a window around the visible part, with this many cells to spare on its left.
    public const int LongLineCells = 1000;
    public const int CellStopInterval = 256;
    public const int WindowMarginCells = 64;

    public static DiffPlaceholder PlaceholderFor(FileDiff? diff) =>
        diff switch
        {
            null => DiffPlaceholder.Empty,
            { IsTruncated: true } => DiffPlaceholder.Truncated,
            { IsBinary: true } => DiffPlaceholder.Binary,
            { Hunks.Count: 0 } => DiffPlaceholder.NoContent,
            _ => DiffPlaceholder.None,
        };

    public static string NoContentText(FileDiff diff) =>
        diff switch
        {
            { OldMode: { } oldMode, NewMode: { } newMode } when oldMode != newMode =>
                $"File mode changed from {oldMode} to {newMode}.",
            { Kind: ChangeKind.Renamed or ChangeKind.Copied, OldPath: { } oldPath } =>
                $"{(diff.Kind == ChangeKind.Renamed ? "Renamed" : "Copied")} from {oldPath} without content changes.",
            _ => "No content changes.",
        };

    public static DiffLayoutResult Build(FileDiff diff, DiffViewMode mode)
    {
        ArgumentNullException.ThrowIfNull(diff);

        var rows = new List<DiffRow>();
        var maxNumber = 0;
        var extent = new DiffTextExtent();
        for (var hunkIndex = 0; hunkIndex < diff.Hunks.Count; hunkIndex++)
        {
            var hunk = diff.Hunks[hunkIndex];
            maxNumber = Math.Max(maxNumber, Math.Max(hunk.OldStart + hunk.OldCount, hunk.NewStart + hunk.NewCount));
            extent.Add(hunk.Header, DisplayCells(hunk.Header));
            rows.Add(new DiffRow(DiffRowKind.HunkHeader, hunkIndex, hunk.Header, null, null));

            var deleted = new List<ChangedLine>();
            var added = new List<ChangedLine>();
            var previous = DiffLineKind.Context;
            for (var lineIndex = 0; lineIndex < hunk.Lines.Count; lineIndex++)
            {
                var line = hunk.Lines[lineIndex];
                switch (line.Kind)
                {
                    case DiffLineKind.Deleted:
                        if (added.Count > 0)
                            Flush(rows, hunkIndex, mode, deleted, added, extent);
                        deleted.Add(new ChangedLine(line, lineIndex, RowText(line)));
                        break;
                    case DiffLineKind.Added:
                        added.Add(new ChangedLine(line, lineIndex, RowText(line)));
                        break;
                    case DiffLineKind.NoNewlineMarker when previous == DiffLineKind.Deleted:
                        deleted.Add(new ChangedLine(line, lineIndex, RowText(line)));
                        break;
                    case DiffLineKind.NoNewlineMarker when previous == DiffLineKind.Added:
                        added.Add(new ChangedLine(line, lineIndex, RowText(line)));
                        break;
                    default:
                        Flush(rows, hunkIndex, mode, deleted, added, extent);
                        var cell = Cell(line, lineIndex, RowText(line), DiffSpan.None);
                        extent.Add(cell.Text, cell.Cells);
                        rows.Add(
                            mode == DiffViewMode.Unified
                                ? new DiffRow(DiffRowKind.Line, hunkIndex, "", cell, null)
                                : new DiffRow(DiffRowKind.Pair, hunkIndex, "", cell, cell)
                        );
                        break;
                }
                if (line.Kind != DiffLineKind.NoNewlineMarker)
                    previous = line.Kind;
            }
            Flush(rows, hunkIndex, mode, deleted, added, extent);
        }

        var digits = Math.Max(3, maxNumber.ToString(CultureInfo.InvariantCulture).Length);
        return new DiffLayoutResult(rows, digits, extent.MaxLength, extent.WidestText, extent.WidestCells);
    }

    // A change block is a run of deleted lines and the added lines that replace them. Pairing the n-th deleted line
    // with the n-th added line gives side-by-side rows and the intra-line highlight.
    private static void Flush(
        List<DiffRow> rows,
        int hunkIndex,
        DiffViewMode mode,
        List<ChangedLine> deleted,
        List<ChangedLine> added,
        DiffTextExtent extent
    )
    {
        if (deleted.Count == 0 && added.Count == 0)
            return;

        var oldTexts = deleted.Where(entry => entry.Line.Kind == DiffLineKind.Deleted).Select(entry => entry.Text).ToList();
        var newTexts = added.Where(entry => entry.Line.Kind == DiffLineKind.Added).Select(entry => entry.Text).ToList();
        var oldSpans = new DiffSpan[oldTexts.Count];
        var newSpans = new DiffSpan[newTexts.Count];
        for (var i = 0; i < Math.Min(oldTexts.Count, newTexts.Count); i++)
            (oldSpans[i], newSpans[i]) = Highlight(oldTexts[i], newTexts[i]);

        var oldCells = Cells(deleted, oldSpans);
        var newCells = Cells(added, newSpans);
        foreach (var cell in oldCells.Concat(newCells))
            extent.Add(cell.Text, cell.Cells);

        if (mode == DiffViewMode.Unified)
        {
            foreach (var cell in oldCells.Concat(newCells))
                rows.Add(new DiffRow(DiffRowKind.Line, hunkIndex, "", cell, null));
        }
        else
        {
            for (var i = 0; i < Math.Max(oldCells.Count, newCells.Count); i++)
            {
                rows.Add(
                    new DiffRow(
                        DiffRowKind.Pair,
                        hunkIndex,
                        "",
                        i < oldCells.Count ? oldCells[i] : null,
                        i < newCells.Count ? newCells[i] : null
                    )
                );
            }
        }

        deleted.Clear();
        added.Clear();
    }

    private static List<DiffCell> Cells(List<ChangedLine> lines, DiffSpan[] spans)
    {
        var cells = new List<DiffCell>(lines.Count);
        var real = 0;
        foreach (var (line, index, text) in lines)
        {
            var span = line.Kind == DiffLineKind.NoNewlineMarker ? DiffSpan.None : spans[real++];
            cells.Add(Cell(line, index, text, span));
        }
        return cells;
    }

    // A marker reads as git prints it, whether or not the parser kept the leading backslash.
    private static string RowText(DiffLine line) =>
        line.Kind != DiffLineKind.NoNewlineMarker ? ExpandTabs(line.Text)
        : line.Text.StartsWith('\\') ? line.Text
        : "\\ " + line.Text;

    private static DiffCell Cell(DiffLine line, int index, string text, DiffSpan highlight)
    {
        var cells = DisplayCells(text);
        var stops = cells > LongLineCells ? CellStops(text, cells) : null;
        return line.Kind == DiffLineKind.NoNewlineMarker
            ? new DiffCell(line.Kind, null, null, text, DiffSpan.None, index, cells, stops)
            : new DiffCell(line.Kind, line.OldLine, line.NewLine, text, highlight, index, cells, stops);
    }

    // A wide rune can straddle an interval's cell, so a stop carries the cell its rune really starts in.
    private static DiffCellStop[] CellStops(string text, int cells)
    {
        var stops = new List<DiffCellStop>(cells / CellStopInterval + 1);
        var character = 0;
        var cell = 0;
        foreach (var rune in text.EnumerateRunes())
        {
            if (cell >= stops.Count * CellStopInterval)
                stops.Add(new DiffCellStop(character, cell));
            character += rune.Utf16SequenceLength;
            cell += RuneCells(rune);
        }
        return [.. stops];
    }

    // The part of a long cell to draw when its text is scrolled by horizontal pixels in a column visible pixels wide. It
    // starts WindowMarginCells left of the first visible cell and is extended until its measured width covers the column,
    // because glyphs need not be as wide as their cells say. Neither end splits a surrogate pair or parts a combining mark
    // from its base. Text whose marks outnumber its characters may stop short of the column's right edge, so that no paint
    // shapes more than twice the column.
    public static DiffTextWindow TextWindow(
        DiffCell cell,
        int horizontal,
        float charWidth,
        float visible,
        Func<string, float> measureText
    )
    {
        var text = cell.Text;
        var target = Math.Max(0, (int)(horizontal / (double)charWidth) - WindowMarginCells);
        if (cell.CellStops is not { Length: > 0 } stops || target >= cell.Cells)
            return default;

        var stop = Math.Min(target / CellStopInterval, stops.Length - 1);
        if (stops[stop].Cell > target)
            stop--;
        var (start, startCell) = stops[stop];
        while (true)
        {
            Rune.DecodeFromUtf16(text.AsSpan(start), out var rune, out var length);
            var cells = RuneCells(rune);
            if (startCell + cells > target)
                break;
            start += length;
            startCell += cells;
        }
        var based = BeforeMarks(text, start);
        startCell -= DisplayCells(text.AsSpan(based, start - based));
        start = based;

        var x = startCell * (double)charWidth - horizontal;
        var needed = visible - x;
        var limit = Math.Min(text.Length, start + 2 * ((int)(visible / charWidth) + WindowMarginCells * 2));
        var end = start;
        var reached = start;
        var width = 0.0;
        while (width < needed)
        {
            var next = Advance(text, reached, (int)((needed - width) / charWidth) + 1, limit);
            if (next == reached)
                break;
            reached = next;
            end = BeforeMarks(text, reached);
            if (end <= start)
                end = reached;
            width = measureText(text[start..end]);
        }
        return new DiffTextWindow(start, end, x);
    }

    private static int Advance(string text, int index, int cells, int limit)
    {
        while (cells > 0 && index < limit)
        {
            Rune.DecodeFromUtf16(text.AsSpan(index), out var rune, out var length);
            if (index + length > limit)
                break;
            index += length;
            cells -= RuneCells(rune);
        }
        return index;
    }

    // The start of the rune that the combining marks at index belong to, or index when none stand there. A run of marks
    // longer than CellStopInterval is text nobody reads: it is cut where it is.
    private static int BeforeMarks(string text, int index)
    {
        var start = index;
        for (var step = 0; step <= CellStopInterval; step++)
        {
            if (start == 0 || start == text.Length)
                return start;
            Rune.DecodeFromUtf16(text.AsSpan(start), out var rune, out _);
            if (!IsCombiningMark(rune))
                return start;
            Rune.DecodeLastFromUtf16(text.AsSpan(0, start), out _, out var length);
            start -= length;
        }
        return index;
    }

    private static bool IsCombiningMark(Rune rune) =>
        Rune.GetUnicodeCategory(rune)
            is UnicodeCategory.NonSpacingMark
                or UnicodeCategory.SpacingCombiningMark
                or UnicodeCategory.EnclosingMark;

    // The added and deleted lines a row shows, as the references a partial patch is built from. Context lines, hunk
    // headers and "no newline" markers select nothing.
    public static IEnumerable<DiffLineRef> LineRefs(DiffRow row)
    {
        ArgumentNullException.ThrowIfNull(row);
        if (row.Kind == DiffRowKind.HunkHeader)
            yield break;
        if (row.Left is { Kind: DiffLineKind.Added or DiffLineKind.Deleted } left)
            yield return new DiffLineRef(row.HunkIndex, left.Line);
        if (row.Kind == DiffRowKind.Pair && row.Right is { Kind: DiffLineKind.Added or DiffLineKind.Deleted } right)
            yield return new DiffLineRef(row.HunkIndex, right.Line);
    }

    // The part between the common prefix and the common suffix. A pair with nothing in common is not highlighted:
    // marking the whole line would say nothing the line background does not already say.
    public static (DiffSpan Old, DiffSpan New) Highlight(string oldText, string newText)
    {
        var prefix = 0;
        var shorter = Math.Min(oldText.Length, newText.Length);
        while (prefix < shorter && oldText[prefix] == newText[prefix])
            prefix++;
        var suffix = 0;
        while (suffix < shorter - prefix && oldText[oldText.Length - 1 - suffix] == newText[newText.Length - 1 - suffix])
            suffix++;
        // A code point is highlighted whole: the common prefix and suffix never end inside a surrogate pair.
        if (prefix > 0 && char.IsHighSurrogate(oldText[prefix - 1]))
            prefix--;
        if (suffix > 0 && char.IsLowSurrogate(oldText[oldText.Length - suffix]))
            suffix--;
        if (prefix + suffix == 0)
            return (DiffSpan.None, DiffSpan.None);
        return (new DiffSpan(prefix, oldText.Length - prefix - suffix), new DiffSpan(prefix, newText.Length - prefix - suffix));
    }

    // Git keeps the carriage return of a CRLF line in DiffLine.Text; it is dropped here so it is neither drawn nor
    // counted by the intra-line highlight.
    public static string ExpandTabs(string text)
    {
        ExpandTabsCallsForTest++;
        if (text.EndsWith('\r'))
            text = text[..^1];
        if (!text.Contains('\t', StringComparison.Ordinal))
            return text;
        var builder = new StringBuilder(text.Length + 8);
        foreach (var character in text)
        {
            if (character == '\t')
                builder.Append(' ', TabWidth - builder.Length % TabWidth);
            else
                builder.Append(character);
        }
        return builder.ToString();
    }

    // Full-width characters take two cells, from a rough East Asian Width table. They pick the line a view measures to
    // find how far the text scrolls, and place the text of lines too long to measure.
    public static int DisplayCells(ReadOnlySpan<char> text)
    {
        var cells = 0;
        foreach (var rune in text.EnumerateRunes())
            cells += RuneCells(rune);
        return cells;
    }

    private static int RuneCells(Rune rune) => IsFullWidth(rune.Value) ? 2 : 1;

    private static bool IsFullWidth(int codePoint) =>
        codePoint >= 0x1100
        && (
            codePoint <= 0x115F
            || codePoint is >= 0x2E80 and <= 0xA4CF
            || codePoint is >= 0xAC00 and <= 0xD7A3
            || codePoint is >= 0xF900 and <= 0xFAFF
            || codePoint is >= 0xFE30 and <= 0xFE6F
            || codePoint is >= 0xFF00 and <= 0xFF60
            || codePoint is >= 0xFFE0 and <= 0xFFE6
            || codePoint is >= 0x1F300 and <= 0x1F64F
            || codePoint is >= 0x1F900 and <= 0x1F9FF
            || codePoint is >= 0x20000 and <= 0x3FFFD
        );

    public static DiffColumns Columns(int numberDigits, float charWidth, float width) =>
        new(numberDigits * charWidth + NumberPadding * 2f, MarkerWidth, MathF.Floor(width / 2f));

    public static string Marker(DiffLineKind kind) =>
        kind switch
        {
            DiffLineKind.Added => "+",
            DiffLineKind.Deleted => "-",
            _ => "",
        };

    public static string Number(int? number) => number?.ToString(CultureInfo.InvariantCulture) ?? "";

    public static (int First, int Last) VisibleRows(int offset, int viewportHeight, int rowHeight, int count)
    {
        if (count == 0 || viewportHeight <= 0)
            return (0, -1);
        var first = Math.Min(offset / rowHeight, count - 1);
        var last = Math.Min((offset + viewportHeight - 1) / rowHeight, count - 1);
        return (first, last);
    }

    public static int RowAt(int y, int offset, int rowHeight, int count)
    {
        if (y < 0)
            return -1;
        var index = (y + offset) / rowHeight;
        return index < count ? index : -1;
    }

    public static int ClampOffset(int offset, int content, int viewport) =>
        Math.Clamp(offset, 0, Math.Max(0, content - viewport));

    // Hunk action buttons sit at the right end of a hunk header row, in list order.
    // With lines selected in the hunk, the buttons name them ("Stage 2 selected lines") instead of the hunk.
    // A row too narrow for every button keeps the longest leading run that fits between `left` and `right`, still
    // right-aligned, so the first actions stay reachable.
    public static IReadOnlyList<(DiffHunkAction Action, float X, float Width)> ActionButtons(
        IReadOnlyList<DiffHunkAction> actions,
        float right,
        Func<string, float> measureText,
        int selectedLines = 0,
        float left = 0f
    )
    {
        var widths = new float[actions.Count];
        for (var i = 0; i < actions.Count; i++)
            widths[i] = measureText(ActionText(actions[i], selectedLines)) + ActionPadding * 2f;

        var count = 0;
        var used = 0f;
        while (count < actions.Count)
        {
            var next = used + (count > 0 ? ActionGap : 0f) + widths[count];
            if (right - ActionGap - next < left)
                break;
            used = next;
            count++;
        }

        var buttons = new List<(DiffHunkAction, float, float)>(count);
        var x = right - ActionGap - used;
        for (var i = 0; i < count; i++)
        {
            buttons.Add((actions[i], x, widths[i]));
            x += widths[i] + ActionGap;
        }
        return buttons;
    }

    // The selected-line labels are the long ones: unless every button still fits with them, the short "hunk"
    // labels stand in (0 selected lines).
    public static int LabelLines(
        IReadOnlyList<DiffHunkAction> actions,
        float right,
        float left,
        Func<string, float> measureText,
        int selectedLines
    ) =>
        selectedLines > 0 && ActionButtons(actions, right, measureText, selectedLines, left).Count == actions.Count
            ? selectedLines
            : 0;

    public static string ActionText(DiffHunkAction action, int selectedLines = 0)
    {
        var verb = action switch
        {
            DiffHunkAction.Stage => "Stage",
            DiffHunkAction.Unstage => "Unstage",
            _ => "Discard",
        };
        return selectedLines switch
        {
            <= 0 => verb + " hunk",
            1 => verb + " 1 selected line",
            _ => $"{verb} {selectedLines} selected lines",
        };
    }
}
