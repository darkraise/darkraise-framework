using Darkraise.Git.Diff;
using Darkraise.Git.Log;
using Darkraise.Win32UI.Controls;

namespace Darkraise.Win32UI.Tests;

public sealed class DiffLayoutTests
{
    internal static DiffLine Context(int oldLine, int newLine, string text) => new(DiffLineKind.Context, oldLine, newLine, text);

    internal static DiffLine Deleted(int oldLine, string text) => new(DiffLineKind.Deleted, oldLine, null, text);

    internal static DiffLine Added(int newLine, string text) => new(DiffLineKind.Added, null, newLine, text);

    internal static DiffLine NoNewline() => new(DiffLineKind.NoNewlineMarker, null, null, "No newline at end of file");

    internal static FileDiff Diff(params DiffHunk[] hunks) =>
        new("src/a.cs", "src/a.cs", ChangeKind.Modified, false, null, null, null, hunks, false);

    // One context line, a changed number, one context line, a changed word with a tab in the new text.
    internal static FileDiff Sample() =>
        Diff(
            new DiffHunk(
                1,
                4,
                1,
                4,
                "@@ -1,4 +1,4 @@ class A",
                [
                    Context(1, 1, "using System;"),
                    Deleted(2, "int count = 1;"),
                    Added(2, "int count = 2;"),
                    Context(3, 3, "x"),
                    Deleted(4, "old line"),
                    Added(4, "new\tline"),
                ]
            )
        );

    [Fact]
    public void Unified_rows_keep_git_order_under_each_hunk_header()
    {
        var layout = DiffLayout.Build(Sample(), DiffViewMode.Unified);

        Assert.Equal(
            new[]
            {
                DiffRowKind.HunkHeader,
                DiffRowKind.Line,
                DiffRowKind.Line,
                DiffRowKind.Line,
                DiffRowKind.Line,
                DiffRowKind.Line,
                DiffRowKind.Line,
            },
            layout.Rows.Select(row => row.Kind)
        );
        Assert.Equal("@@ -1,4 +1,4 @@ class A", layout.Rows[0].Header);
        Assert.Equal(
            new[] { "using System;", "int count = 1;", "int count = 2;", "x", "old line", "new line" },
            layout.Rows.Skip(1).Select(row => row.Left!.Text)
        );
        Assert.All(layout.Rows, row => Assert.Null(row.Right));
        Assert.Equal((1, 1), (layout.Rows[1].Left!.OldNumber, layout.Rows[1].Left!.NewNumber));
        Assert.Equal((2, (int?)null), (layout.Rows[2].Left!.OldNumber, layout.Rows[2].Left!.NewNumber));
        Assert.Equal(((int?)null, 2), (layout.Rows[3].Left!.OldNumber, layout.Rows[3].Left!.NewNumber));
        Assert.Equal(3, layout.NumberDigits);
        Assert.Equal(23, layout.MaxTextLength);
    }

    [Fact]
    public void Changed_lines_highlight_only_the_part_that_differs()
    {
        var rows = DiffLayout.Build(Sample(), DiffViewMode.Unified).Rows;

        Assert.Equal(new DiffSpan(12, 1), rows[2].Left!.Highlight);
        Assert.Equal(new DiffSpan(12, 1), rows[3].Left!.Highlight);
        Assert.Equal(new DiffSpan(0, 3), rows[5].Left!.Highlight);
        Assert.Equal(new DiffSpan(0, 3), rows[6].Left!.Highlight);
        Assert.Equal(DiffSpan.None, rows[1].Left!.Highlight);
    }

    [Fact]
    public void Side_by_side_pairs_each_deleted_line_with_its_replacement()
    {
        var rows = DiffLayout.Build(Sample(), DiffViewMode.SideBySide).Rows;

        Assert.Equal(5, rows.Count);
        Assert.Equal(DiffRowKind.HunkHeader, rows[0].Kind);
        Assert.All(rows.Skip(1), row => Assert.Equal(DiffRowKind.Pair, row.Kind));
        Assert.Same(rows[1].Left, rows[1].Right);
        Assert.Equal(("int count = 1;", "int count = 2;"), (rows[2].Left!.Text, rows[2].Right!.Text));
        Assert.Equal(("old line", "new line"), (rows[4].Left!.Text, rows[4].Right!.Text));
    }

    [Fact]
    public void An_uneven_change_block_leaves_the_short_side_empty()
    {
        var diff = Diff(new DiffHunk(5, 2, 5, 1, "@@ -5,2 +5 @@", [Deleted(5, "a"), Deleted(6, "b"), Added(5, "c")]));

        var sideBySide = DiffLayout.Build(diff, DiffViewMode.SideBySide).Rows;
        var unified = DiffLayout.Build(diff, DiffViewMode.Unified).Rows;

        Assert.Equal(("a", "c"), (sideBySide[1].Left!.Text, sideBySide[1].Right!.Text));
        Assert.Equal("b", sideBySide[2].Left!.Text);
        Assert.Null(sideBySide[2].Right);
        Assert.Equal(new[] { "a", "b", "c" }, unified.Skip(1).Select(row => row.Left!.Text));
        Assert.Equal(DiffSpan.None, unified[2].Left!.Highlight);
    }

    [Fact]
    public void No_newline_markers_stay_with_their_side()
    {
        var diff = Diff(new DiffHunk(1, 1, 1, 1, "@@ -1 +1 @@", [Deleted(1, "end"), NoNewline(), Added(1, "end2"), NoNewline()]));

        var unified = DiffLayout.Build(diff, DiffViewMode.Unified).Rows;
        var sideBySide = DiffLayout.Build(diff, DiffViewMode.SideBySide).Rows;

        Assert.Equal(
            new[] { "end", "\\ No newline at end of file", "end2", "\\ No newline at end of file" },
            unified.Skip(1).Select(row => row.Left!.Text)
        );
        Assert.Equal(DiffLineKind.NoNewlineMarker, unified[2].Left!.Kind);
        Assert.Equal(new DiffSpan(3, 0), unified[1].Left!.Highlight);
        Assert.Equal(new DiffSpan(3, 1), unified[3].Left!.Highlight);
        Assert.Equal(3, sideBySide.Count);
        Assert.Equal(("end", "end2"), (sideBySide[1].Left!.Text, sideBySide[1].Right!.Text));
        Assert.Equal(DiffLineKind.NoNewlineMarker, sideBySide[2].Left!.Kind);
        Assert.Equal(DiffLineKind.NoNewlineMarker, sideBySide[2].Right!.Kind);
    }

    [Fact]
    public void Line_number_width_follows_the_largest_line_number()
    {
        var diff = Diff(new DiffHunk(998, 3, 998, 4, "@@ -998,3 +998,4 @@", [Context(998, 998, "a"), Added(999, "b")]));

        Assert.Equal(4, DiffLayout.Build(diff, DiffViewMode.Unified).NumberDigits);
    }

    [Fact]
    public void Placeholders_cover_missing_binary_truncated_and_empty_diffs()
    {
        var sample = Sample();

        Assert.Equal(DiffPlaceholder.Empty, DiffLayout.PlaceholderFor(null));
        Assert.Equal(DiffPlaceholder.Binary, DiffLayout.PlaceholderFor(sample with { IsBinary = true, Hunks = [] }));
        Assert.Equal(DiffPlaceholder.Truncated, DiffLayout.PlaceholderFor(sample with { IsTruncated = true }));
        Assert.Equal(DiffPlaceholder.NoContent, DiffLayout.PlaceholderFor(sample with { Hunks = [] }));
        Assert.Equal(DiffPlaceholder.None, DiffLayout.PlaceholderFor(sample));
    }

    [Fact]
    public void Content_free_changes_say_what_changed()
    {
        var sample = Sample() with { Hunks = [] };

        Assert.Equal(
            "File mode changed from 100644 to 100755.",
            DiffLayout.NoContentText(sample with { OldMode = "100644", NewMode = "100755" })
        );
        Assert.Equal(
            "Renamed from src/old.cs without content changes.",
            DiffLayout.NoContentText(sample with { Kind = ChangeKind.Renamed, OldPath = "src/old.cs" })
        );
        Assert.Equal("No content changes.", DiffLayout.NoContentText(sample));
    }

    [Theory]
    [InlineData("\tx", "    x")]
    [InlineData("ab\tc", "ab  c")]
    [InlineData("abcd\te", "abcd    e")]
    [InlineData("plain", "plain")]
    [InlineData("crlf\t\r", "crlf    ")]
    [InlineData("a\rb", "a\rb")]
    public void Tabs_expand_to_the_next_four_column_stop_and_the_carriage_return_goes(string text, string expected)
    {
        Assert.Equal(expected, DiffLayout.ExpandTabs(text));
    }

    [Fact]
    public void Highlights_skip_pairs_with_nothing_in_common()
    {
        Assert.Equal((DiffSpan.None, DiffSpan.None), DiffLayout.Highlight("abc", "xyz"));
        Assert.Equal((new DiffSpan(1, 0), new DiffSpan(1, 1)), DiffLayout.Highlight("ac", "abc"));
    }

    [Fact]
    public void Highlights_never_split_a_surrogate_pair()
    {
        // U+1F600 and U+1F601 share their high surrogate; U+1F600 and U+1E600 share their low surrogate.
        Assert.Equal((new DiffSpan(1, 2), new DiffSpan(1, 2)), DiffLayout.Highlight("a\U0001F600b", "a\U0001F601b"));
        Assert.Equal((new DiffSpan(1, 2), new DiffSpan(1, 2)), DiffLayout.Highlight("a\U0001F600", "a\U0001E600"));
    }

    [Fact]
    public void Geometry_helpers_place_columns_rows_and_buttons()
    {
        Assert.Equal(new DiffColumns(33f, 16f, 400f), DiffLayout.Columns(3, 7f, 801f));
        Assert.Equal((0, 4), DiffLayout.VisibleRows(0, 100, 20, 50));
        Assert.Equal((1, 6), DiffLayout.VisibleRows(30, 100, 20, 50));
        Assert.Equal((0, 2), DiffLayout.VisibleRows(0, 100, 20, 3));
        Assert.Equal((0, -1), DiffLayout.VisibleRows(0, 100, 20, 0));
        Assert.Equal(1, DiffLayout.RowAt(25, 0, 20, 10));
        Assert.Equal(2, DiffLayout.RowAt(5, 40, 20, 10));
        Assert.Equal(-1, DiffLayout.RowAt(500, 0, 20, 10));
        Assert.Equal(880, DiffLayout.ClampOffset(5000, 1000, 120));
        Assert.Equal(
            new[] { (DiffHunkAction.Stage, 328f, 76f), (DiffHunkAction.Discard, 408f, 88f) },
            DiffLayout.ActionButtons([DiffHunkAction.Stage, DiffHunkAction.Discard], 500f, text => text.Length * 6f)
        );
    }

    [Fact]
    public void The_widest_line_counts_full_width_characters_as_two_cells()
    {
        var diff = Diff(new DiffHunk(1, 2, 1, 2, "@@", [Context(1, 1, "abcdefg"), Context(2, 2, "界界界界")]));

        var layout = DiffLayout.Build(diff, DiffViewMode.Unified);

        Assert.Equal("界界界界", layout.WidestText);
        Assert.Equal(7, layout.MaxTextLength);
    }

    [Theory]
    [InlineData("", 0)]
    [InlineData("ab", 2)]
    [InlineData("界a", 3)]
    [InlineData("𠀀", 2)]
    public void Display_cells_double_the_full_width_characters(string text, int expected)
    {
        Assert.Equal(expected, DiffLayout.DisplayCells(text));
    }
}
