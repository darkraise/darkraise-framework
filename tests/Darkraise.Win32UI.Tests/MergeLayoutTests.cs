using Darkraise.Win32UI.Controls;
using static Darkraise.Win32UI.Tests.MergeResolutionTests;

namespace Darkraise.Win32UI.Tests;

public sealed class MergeLayoutTests
{
    private static string Describe(MergeRow row) =>
        row.Kind switch
        {
            MergeRowKind.Common => $"common {row.Text}",
            MergeRowKind.Header => $"header {row.Region}/{row.Conflict}",
            MergeRowKind.Sides => $"sides {row.Ours ?? "-"} {row.Base ?? "-"} {row.Theirs ?? "-"}",
            _ => $"result {row.Text ?? "(none)"}",
        };

    [Fact]
    public void Rows_show_common_text_and_each_conflict_with_its_sides_and_resolution()
    {
        var resolution = new MergeResolution(Sample());
        resolution.Choose(1, ConflictChoice.Theirs);

        var rows = MergeLayout.Build(resolution);

        Assert.Equal(
            [
                "common a",
                "header 1/0",
                "sides b1 b0 b2",
                "sides - - b3",
                "result b2",
                "result b3",
                "common c",
                "header 3/1",
                "sides - d0 d2",
                "common e",
            ],
            rows.Select(Describe)
        );
        Assert.Equal(7, MergeLayout.HeaderRow(rows, 1));
        Assert.Equal(-1, MergeLayout.HeaderRow(rows, 2));
    }

    [Fact]
    public void A_resolution_without_lines_still_shows_a_result_row()
    {
        var resolution = new MergeResolution(Sample());
        resolution.Choose(3, ConflictChoice.Ours);

        var rows = MergeLayout.Build(resolution);

        Assert.Equal("result (none)", Describe(rows[^2]));
        Assert.Empty(MergeLayout.Build(null));
    }

    [Fact]
    public void Base_is_offered_only_when_the_ancestor_had_lines()
    {
        var document = Sample();

        Assert.Equal(
            [
                ConflictChoice.Ours,
                ConflictChoice.Theirs,
                ConflictChoice.OursThenTheirs,
                ConflictChoice.TheirsThenOurs,
                ConflictChoice.Base,
            ],
            MergeLayout.ChoicesFor(document.Regions[1])
        );
        Assert.DoesNotContain(ConflictChoice.Base, MergeLayout.ChoicesFor(Conflict(["x"], [], ["y"])));
        Assert.Equal("Conflict 1 of 2 · unresolved", MergeLayout.HeaderText(0, 2, null));
        Assert.Equal("Conflict 2 of 2 · Theirs + ours", MergeLayout.HeaderText(1, 2, ConflictChoice.TheirsThenOurs));
    }

    [Fact]
    public void Buttons_are_right_aligned_in_list_order()
    {
        var buttons = MergeLayout.Buttons(MergeLayout.ChoicesFor(Sample().Regions[1]), 400f, text => text.Length * 6f);

        Assert.Equal(
            [
                (ConflictChoice.Ours, 60f, 40f),
                (ConflictChoice.Theirs, 104f, 52f),
                (ConflictChoice.OursThenTheirs, 160f, 94f),
                (ConflictChoice.TheirsThenOurs, 258f, 94f),
                (ConflictChoice.Base, 356f, 40f),
            ],
            buttons
        );
    }

    [Fact]
    public void Rows_columns_and_offsets_follow_the_viewport()
    {
        Assert.Equal((0, 4), MergeLayout.VisibleRows(0, 100, 20, 10));
        Assert.Equal((2, 7), MergeLayout.VisibleRows(50, 100, 20, 10));
        Assert.Equal((0, -1), MergeLayout.VisibleRows(0, 100, 20, 0));
        Assert.Equal(3, MergeLayout.RowAt(10, 50, 20, 10));
        Assert.Equal(-1, MergeLayout.RowAt(-1, 0, 20, 10));
        Assert.Equal(-1, MergeLayout.RowAt(500, 0, 20, 10));
        Assert.Equal(100, MergeLayout.ClampOffset(500, 200, 100));
        Assert.Equal(0, MergeLayout.ClampOffset(-5, 200, 100));
        Assert.Equal((200f, 100f), MergeLayout.Column(2, 300f));
    }
}
