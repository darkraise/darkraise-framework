using Darkraise.Git.Diff;
using Darkraise.Git.Staging;
using Darkraise.Win32UI.Controls;
using static Darkraise.Win32UI.Tests.DiffLayoutTests;

namespace Darkraise.Win32UI.Tests;

public sealed class DiffSelectionTests
{
    // Sample(): header, "using System;", -count 1, +count 2, "x", -old line, +new line (hunk line indexes 0 to 5).
    private static IReadOnlyList<DiffRow> Unified() => DiffLayout.Build(Sample(), DiffViewMode.Unified).Rows;

    private static DiffLineRef L(int line, int hunk = 0) => new(hunk, line);

    private static IEnumerable<DiffLineRef> Sorted(IEnumerable<DiffLineRef> lines) =>
        lines.OrderBy(line => line.Hunk).ThenBy(line => line.Line);

    [Fact]
    public void Cells_remember_their_index_in_the_hunk()
    {
        var rows = Unified();

        Assert.Equal([0, 1, 2, 3, 4, 5], rows.Skip(1).Select(row => row.Left!.Line));
        var marker = DiffLayout.Build(
            Diff(new DiffHunk(1, 1, 1, 1, "@@ -1 +1 @@", [Deleted(1, "a"), NoNewline(), Added(1, "b")])),
            DiffViewMode.Unified
        );
        Assert.Equal([0, 1, 2], marker.Rows.Skip(1).Select(row => row.Left!.Line));
    }

    [Fact]
    public void Only_added_and_deleted_lines_have_references()
    {
        var unified = Unified();
        var sideBySide = DiffLayout.Build(Sample(), DiffViewMode.SideBySide).Rows;

        Assert.Empty(DiffLayout.LineRefs(unified[0]));
        Assert.Empty(DiffLayout.LineRefs(unified[1]));
        Assert.Equal([L(1)], DiffLayout.LineRefs(unified[2]));
        Assert.Equal([L(2)], DiffLayout.LineRefs(unified[3]));
        Assert.Equal([L(1), L(2)], DiffLayout.LineRefs(sideBySide[2]));
        Assert.Empty(DiffLayout.LineRefs(sideBySide[3]));
    }

    [Fact]
    public void A_click_selects_a_row_and_shift_extends_from_the_anchor()
    {
        var rows = Unified();
        var selection = new DiffSelection();

        Assert.True(selection.Click(rows, 2));
        Assert.Equal([L(1)], selection.Lines);
        Assert.True(selection.Extend(rows, 6));
        Assert.Equal([L(1), L(2), L(4), L(5)], Sorted(selection.Lines));
        Assert.True(selection.Extend(rows, 3));
        Assert.Equal([L(1), L(2)], Sorted(selection.Lines));
        Assert.False(selection.Extend(rows, 4));
        Assert.Equal(2, selection.Anchor);
    }

    [Fact]
    public void A_click_on_context_clears_but_anchors_a_range_upwards_or_downwards()
    {
        var rows = Unified();
        var selection = new DiffSelection();
        selection.Click(rows, 2);

        Assert.True(selection.Click(rows, 4));
        Assert.Empty(selection.Lines);
        selection.Extend(rows, 99);
        Assert.Equal([L(4), L(5)], Sorted(selection.Lines));
        selection.Extend(rows, 0);
        Assert.Equal([L(1), L(2)], Sorted(selection.Lines));
    }

    [Fact]
    public void Extending_without_an_anchor_is_a_click_and_clear_resets_both()
    {
        var rows = Unified();
        var selection = new DiffSelection();

        selection.Extend(rows, 5);
        Assert.Equal(5, selection.Anchor);
        Assert.Equal([L(4)], selection.Lines);
        Assert.True(selection.Clear());
        Assert.False(selection.Clear());
        Assert.Equal(-1, selection.Anchor);
        Assert.False(selection.Click(rows, -1));
    }

    [Fact]
    public void Lines_survive_a_layout_change()
    {
        var selection = new DiffSelection();
        selection.Click(Unified(), 3);
        selection.ResetAnchor();
        var sideBySide = DiffLayout.Build(Sample(), DiffViewMode.SideBySide).Rows;

        Assert.Contains(L(2), DiffLayout.LineRefs(sideBySide[2]));
        Assert.True(selection.Contains(L(2)));
        Assert.Equal(-1, selection.Anchor);
    }

    [Fact]
    public void Lines_are_counted_per_hunk()
    {
        var diff = Diff(
            new DiffHunk(1, 1, 1, 1, "@@ -1 +1 @@", [Deleted(1, "a"), Added(1, "b")]),
            new DiffHunk(9, 1, 9, 1, "@@ -9 +9 @@", [Deleted(9, "c"), Added(9, "d")])
        );
        var rows = DiffLayout.Build(diff, DiffViewMode.Unified).Rows;
        var selection = new DiffSelection();

        selection.Click(rows, 1);
        selection.Extend(rows, 4);

        Assert.Equal([L(0), L(1), L(0, 1)], Sorted(selection.Lines));
        Assert.Equal(2, selection.CountInHunk(0));
        Assert.Equal(1, selection.CountInHunk(1));
    }

    [Theory]
    [InlineData(DiffHunkAction.Stage, 0, "Stage hunk")]
    [InlineData(DiffHunkAction.Unstage, 0, "Unstage hunk")]
    [InlineData(DiffHunkAction.Discard, 0, "Discard hunk")]
    [InlineData(DiffHunkAction.Stage, 1, "Stage 1 selected line")]
    [InlineData(DiffHunkAction.Stage, 2, "Stage 2 selected lines")]
    [InlineData(DiffHunkAction.Discard, 3, "Discard 3 selected lines")]
    public void Hunk_buttons_name_the_selected_lines(DiffHunkAction action, int selected, string expected)
    {
        Assert.Equal(expected, DiffLayout.ActionText(action, selected));
    }

    [Fact]
    public void Buttons_widen_for_the_selected_lines_label()
    {
        var buttons = DiffLayout.ActionButtons([DiffHunkAction.Stage], 500f, text => text.Length * 6f, selectedLines: 2);

        Assert.Equal((DiffHunkAction.Stage, 348f, 148f), Assert.Single(buttons));
    }

    [Fact]
    public void A_narrow_row_keeps_the_first_buttons_that_fit()
    {
        var actions = new[] { DiffHunkAction.Stage, DiffHunkAction.Discard };

        var narrow = DiffLayout.ActionButtons(actions, 100f, text => text.Length * 6f);
        var inset = DiffLayout.ActionButtons(actions, 500f, text => text.Length * 6f, left: 400f);

        Assert.Equal((DiffHunkAction.Stage, 20f, 76f), Assert.Single(narrow));
        Assert.Equal((DiffHunkAction.Stage, 420f, 76f), Assert.Single(inset));
    }

    [Theory]
    [InlineData(800f, 3, 3)]
    [InlineData(300f, 3, 0)]
    [InlineData(100f, 3, 0)]
    [InlineData(300f, 0, 0)]
    public void The_selected_lines_label_is_used_only_when_every_button_fits_with_it(float right, int selected, int expected)
    {
        var actions = new[] { DiffHunkAction.Stage, DiffHunkAction.Discard };

        Assert.Equal(expected, DiffLayout.LabelLines(actions, right, 0f, text => text.Length * 6f, selected));
    }

    [Fact]
    public void A_row_too_narrow_for_any_button_keeps_none()
    {
        var buttons = DiffLayout.ActionButtons([DiffHunkAction.Stage, DiffHunkAction.Discard], 20f, text => text.Length * 6f);

        Assert.Empty(buttons);
    }

    [Fact]
    public void A_button_that_exactly_fits_is_kept_and_one_pixel_less_drops_it()
    {
        // "Stage hunk" is 60 px of text plus 8 px padding a side: 76 px, after a 4 px gap from the right edge.
        var exact = DiffLayout.ActionButtons([DiffHunkAction.Stage], 500f, text => text.Length * 6f, left: 420f);
        var short1 = DiffLayout.ActionButtons([DiffHunkAction.Stage], 500f, text => text.Length * 6f, left: 421f);

        Assert.Equal((DiffHunkAction.Stage, 420f, 76f), Assert.Single(exact));
        Assert.Empty(short1);
    }
}
