using Darkraise.Git.Conflicts;
using Darkraise.Win32UI.Theming;

namespace Darkraise.Win32UI.Controls;

internal enum MergeRowKind
{
    Common,
    Header,
    Sides,
    Result,
}

// One painted row of a MergeView. Region indexes Document.Regions and Conflict is the conflict's ordinal (-1 on
// common rows). Common and Result rows carry Text (a Result row with null Text stands for a resolution with no
// lines); Sides rows carry each side's line at this height, null below a shorter side.
internal sealed record MergeRow(
    MergeRowKind Kind,
    int Region,
    int Conflict,
    string? Text,
    string? Ours,
    string? Base,
    string? Theirs
);

// Pure layout for MergeView: everything here is testable without a window or a drawing context. A conflict is a
// header row (its choice buttons), one row per line of its tallest side (ours, base and theirs in three columns), and
// once resolved the lines it resolves to; common text runs full width between conflicts.
[ThemeExempt(
    "merge row geometry: text inset, choice-button padding, gap, height and corner radius, and the current-conflict "
        + "bar are drawing geometry the layout tests pin, not page spacing"
)]
internal static class MergeLayout
{
    public const float TextPadding = 6f;
    public const float ButtonPadding = 8f;
    public const float ButtonGap = 4f;
    public const float ButtonHeight = 16f;
    public const float ButtonRadius = 3f;
    public const float CurrentBarWidth = 3f;

    public static IReadOnlyList<MergeRow> Build(MergeResolution? resolution)
    {
        if (resolution is null)
            return [];
        var rows = new List<MergeRow>();
        var regions = resolution.Document.Regions;
        var conflict = 0;
        for (var index = 0; index < regions.Count; index++)
        {
            var region = regions[index];
            if (region.Kind == ConflictRegionKind.Common)
            {
                foreach (var line in region.Ours)
                    rows.Add(new MergeRow(MergeRowKind.Common, index, -1, line, null, null, null));
                continue;
            }

            rows.Add(new MergeRow(MergeRowKind.Header, index, conflict, null, null, null, null));
            var height = Math.Max(1, Math.Max(region.Ours.Count, Math.Max(region.Base.Count, region.Theirs.Count)));
            for (var line = 0; line < height; line++)
                rows.Add(
                    new MergeRow(
                        MergeRowKind.Sides,
                        index,
                        conflict,
                        null,
                        At(region.Ours, line),
                        At(region.Base, line),
                        At(region.Theirs, line)
                    )
                );
            if (resolution.ResolutionAt(index) is { } resolved)
            {
                if (resolved.Count == 0)
                    rows.Add(new MergeRow(MergeRowKind.Result, index, conflict, null, null, null, null));
                foreach (var line in resolved)
                    rows.Add(new MergeRow(MergeRowKind.Result, index, conflict, line, null, null, null));
            }
            conflict++;
        }
        return rows;
    }

    // The header row of a conflict, or -1.
    public static int HeaderRow(IReadOnlyList<MergeRow> rows, int conflict)
    {
        for (var i = 0; i < rows.Count; i++)
        {
            if (rows[i].Kind == MergeRowKind.Header && rows[i].Conflict == conflict)
                return i;
        }
        return -1;
    }

    // The choices a conflict's header offers, in order; Base only when the common ancestor had lines there.
    public static IReadOnlyList<ConflictChoice> ChoicesFor(ConflictRegion region)
    {
        ArgumentNullException.ThrowIfNull(region);
        return region.Base.Count > 0
            ?
            [
                ConflictChoice.Ours,
                ConflictChoice.Theirs,
                ConflictChoice.OursThenTheirs,
                ConflictChoice.TheirsThenOurs,
                ConflictChoice.Base,
            ]
            : [ConflictChoice.Ours, ConflictChoice.Theirs, ConflictChoice.OursThenTheirs, ConflictChoice.TheirsThenOurs];
    }

    public static string ChoiceText(ConflictChoice choice) =>
        choice switch
        {
            ConflictChoice.Ours => "Ours",
            ConflictChoice.Theirs => "Theirs",
            ConflictChoice.OursThenTheirs => "Ours + theirs",
            ConflictChoice.TheirsThenOurs => "Theirs + ours",
            ConflictChoice.Base => "Base",
            _ => "Custom",
        };

    public static string HeaderText(int conflict, int count, ConflictChoice? choice) =>
        $"Conflict {conflict + 1} of {count} · {(choice is { } chosen ? ChoiceText(chosen) : "unresolved")}";

    // The choice buttons sit at the right end of a header row, laid out in list order.
    public static IReadOnlyList<(ConflictChoice Choice, float X, float Width)> Buttons(
        IReadOnlyList<ConflictChoice> choices,
        float right,
        Func<string, float> measureText
    )
    {
        ArgumentNullException.ThrowIfNull(choices);
        ArgumentNullException.ThrowIfNull(measureText);
        var widths = choices.Select(choice => measureText(ChoiceText(choice)) + ButtonPadding * 2f).ToArray();
        var x = right - ButtonGap - widths.Sum() - ButtonGap * Math.Max(0, choices.Count - 1);
        var buttons = new List<(ConflictChoice, float, float)>(choices.Count);
        for (var i = 0; i < choices.Count; i++)
        {
            buttons.Add((choices[i], x, widths[i]));
            x += widths[i] + ButtonGap;
        }
        return buttons;
    }

    // Ours, base and theirs share the width in three equal columns.
    public static (float Left, float Width) Column(int column, float width) => (column * width / 3f, width / 3f);

    public static (int First, int Last) VisibleRows(int offset, int viewportHeight, int rowHeight, int count)
    {
        if (count == 0 || viewportHeight <= 0)
            return (0, -1);
        var first = Math.Min(offset / rowHeight, count - 1);
        var last = Math.Min((offset + viewportHeight - 1) / rowHeight, count - 1);
        return (first, last);
    }

    // y is measured from the top of the rows (below the column captions).
    public static int RowAt(int y, int offset, int rowHeight, int count)
    {
        if (y < 0)
            return -1;
        var index = (y + offset) / rowHeight;
        return index < count ? index : -1;
    }

    public static int ClampOffset(int offset, int content, int viewport) =>
        Math.Clamp(offset, 0, Math.Max(0, content - viewport));

    private static string? At(IReadOnlyList<string> lines, int index) => index < lines.Count ? lines[index] : null;
}
