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
}

// A highlighted run inside a cell's text: the part of a changed line that differs from its counterpart.
internal readonly record struct DiffSpan(int Start, int Length)
{
    public static readonly DiffSpan None = new(0, 0);

    public bool IsEmpty => Length == 0;
}

// Line is the cell's index in its hunk's Lines: the index a DiffLineRef names.
internal sealed record DiffCell(
    DiffLineKind Kind,
    int? OldNumber,
    int? NewNumber,
    string Text,
    DiffSpan Highlight,
    int Line = -1
);

// Unified rows are HunkHeader or Line (the cell in Left). Side-by-side rows are HunkHeader or Pair: the old side in
// Left, the new side in Right, either null where the other side has more lines; a context cell sits on both sides.
internal sealed record DiffRow(DiffRowKind Kind, int HunkIndex, string Header, DiffCell? Left, DiffCell? Right);

internal sealed record DiffLayoutResult(IReadOnlyList<DiffRow> Rows, int NumberDigits, int MaxTextLength);

// Unified: [old number][new number][marker][text]. Side by side: each half is [number][marker][text].
internal readonly record struct DiffColumns(float Gutter, float Marker, float Half);

// Pure layout for DiffView: everything here is testable without a window or a drawing context.
[ThemeExempt(
    "diff row geometry: number padding, marker column, text inset and hunk-button padding are drawing "
        + "geometry the layout tests pin, not page spacing"
)]
internal static class DiffLayout
{
    public const int TabWidth = 4;
    public const float NumberPadding = 6f;
    public const float MarkerWidth = 16f;
    public const float TextPadding = 4f;
    public const float ActionPadding = 8f;
    public const float ActionGap = 4f;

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
        var maxText = 0;
        for (var hunkIndex = 0; hunkIndex < diff.Hunks.Count; hunkIndex++)
        {
            var hunk = diff.Hunks[hunkIndex];
            maxNumber = Math.Max(maxNumber, Math.Max(hunk.OldStart + hunk.OldCount, hunk.NewStart + hunk.NewCount));
            maxText = Math.Max(maxText, hunk.Header.Length);
            rows.Add(new DiffRow(DiffRowKind.HunkHeader, hunkIndex, hunk.Header, null, null));

            var deleted = new List<(DiffLine Line, int Index)>();
            var added = new List<(DiffLine Line, int Index)>();
            var previous = DiffLineKind.Context;
            for (var lineIndex = 0; lineIndex < hunk.Lines.Count; lineIndex++)
            {
                var line = hunk.Lines[lineIndex];
                switch (line.Kind)
                {
                    case DiffLineKind.Deleted:
                        if (added.Count > 0)
                            Flush(rows, hunkIndex, mode, deleted, added, ref maxText);
                        deleted.Add((line, lineIndex));
                        break;
                    case DiffLineKind.Added:
                        added.Add((line, lineIndex));
                        break;
                    case DiffLineKind.NoNewlineMarker when previous == DiffLineKind.Deleted:
                        deleted.Add((line, lineIndex));
                        break;
                    case DiffLineKind.NoNewlineMarker when previous == DiffLineKind.Added:
                        added.Add((line, lineIndex));
                        break;
                    default:
                        Flush(rows, hunkIndex, mode, deleted, added, ref maxText);
                        var cell = Cell(line, lineIndex, DiffSpan.None);
                        maxText = Math.Max(maxText, cell.Text.Length);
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
            Flush(rows, hunkIndex, mode, deleted, added, ref maxText);
        }

        var digits = Math.Max(3, maxNumber.ToString(CultureInfo.InvariantCulture).Length);
        return new DiffLayoutResult(rows, digits, maxText);
    }

    // A change block is a run of deleted lines and the added lines that replace them. Pairing the n-th deleted line
    // with the n-th added line gives side-by-side rows and the intra-line highlight.
    private static void Flush(
        List<DiffRow> rows,
        int hunkIndex,
        DiffViewMode mode,
        List<(DiffLine Line, int Index)> deleted,
        List<(DiffLine Line, int Index)> added,
        ref int maxText
    )
    {
        if (deleted.Count == 0 && added.Count == 0)
            return;

        var oldTexts = deleted
            .Where(entry => entry.Line.Kind == DiffLineKind.Deleted)
            .Select(entry => ExpandTabs(entry.Line.Text))
            .ToList();
        var newTexts = added
            .Where(entry => entry.Line.Kind == DiffLineKind.Added)
            .Select(entry => ExpandTabs(entry.Line.Text))
            .ToList();
        var oldSpans = new DiffSpan[oldTexts.Count];
        var newSpans = new DiffSpan[newTexts.Count];
        for (var i = 0; i < Math.Min(oldTexts.Count, newTexts.Count); i++)
            (oldSpans[i], newSpans[i]) = Highlight(oldTexts[i], newTexts[i]);

        var oldCells = Cells(deleted, oldSpans);
        var newCells = Cells(added, newSpans);
        foreach (var cell in oldCells.Concat(newCells))
            maxText = Math.Max(maxText, cell.Text.Length);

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

    private static List<DiffCell> Cells(List<(DiffLine Line, int Index)> lines, DiffSpan[] spans)
    {
        var cells = new List<DiffCell>(lines.Count);
        var real = 0;
        foreach (var (line, index) in lines)
        {
            var span = line.Kind == DiffLineKind.NoNewlineMarker ? DiffSpan.None : spans[real++];
            cells.Add(Cell(line, index, span));
        }
        return cells;
    }

    // A marker reads as git prints it, whether or not the parser kept the leading backslash.
    private static DiffCell Cell(DiffLine line, int index, DiffSpan highlight) =>
        line.Kind == DiffLineKind.NoNewlineMarker
            ? new DiffCell(
                line.Kind,
                null,
                null,
                line.Text.StartsWith('\\') ? line.Text : "\\ " + line.Text,
                DiffSpan.None,
                index
            )
            : new DiffCell(line.Kind, line.OldLine, line.NewLine, ExpandTabs(line.Text), highlight, index);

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
        if (prefix + suffix == 0)
            return (DiffSpan.None, DiffSpan.None);
        return (new DiffSpan(prefix, oldText.Length - prefix - suffix), new DiffSpan(prefix, newText.Length - prefix - suffix));
    }

    // Git keeps the carriage return of a CRLF line in DiffLine.Text; it is dropped here so it is neither drawn nor
    // counted by the intra-line highlight.
    public static string ExpandTabs(string text)
    {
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

    // Hunk action buttons sit at the right end of a hunk header row, laid out right to left in list order.
    // With lines selected in the hunk, the buttons name them ("Stage 2 selected lines") instead of the hunk.
    // A button that would cross `left` is not placed, so the first actions of a narrow row drop out.
    public static IReadOnlyList<(DiffHunkAction Action, float X, float Width)> ActionButtons(
        IReadOnlyList<DiffHunkAction> actions,
        float right,
        Func<string, float> measureText,
        int selectedLines = 0,
        float left = 0f
    )
    {
        var buttons = new List<(DiffHunkAction, float, float)>(actions.Count);
        var x = right - ActionGap;
        for (var i = actions.Count - 1; i >= 0; i--)
        {
            var width = measureText(ActionText(actions[i], selectedLines)) + ActionPadding * 2f;
            x -= width;
            if (x < left)
                break;
            buttons.Add((actions[i], x, width));
            x -= ActionGap;
        }
        buttons.Reverse();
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
