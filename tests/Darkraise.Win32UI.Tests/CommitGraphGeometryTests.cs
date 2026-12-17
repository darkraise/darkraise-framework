using Darkraise.Git.Graph;
using Darkraise.Tests.Git;
using Darkraise.Win32UI.Controls;

namespace Darkraise.Win32UI.Tests;

public sealed class CommitGraphGeometryTests
{
    private static (string Sha, IReadOnlyList<string> Parents) C(string sha, params string[] parents) => (sha, parents);

    // m merges c into b; both lines meet again at a.
    private static IReadOnlyList<GraphRow> MergeRows() =>
        LaneLayoutBuilder.Compute([C("m", "b", "c"), C("c", "a"), C("b", "a"), C("a")]);

    [Fact]
    public void Lanes_are_centred_in_fixed_width_columns_after_the_padding()
    {
        Assert.Equal(10f, CommitGraphGeometry.LaneX(0, 14f));
        Assert.Equal(24f, CommitGraphGeometry.LaneX(1, 14f));
        Assert.Equal(34f, CommitGraphGeometry.GraphWidth(MergeRows()[0], 14f));
        Assert.Equal(48f, CommitGraphGeometry.GraphWidth(LaneLayoutBuilder.Compute([C("o", "p1", "p2", "p3")])[0], 14f));
        Assert.Equal(26f, CommitGraphGeometry.GraphWidth(LaneLayoutBuilder.Compute([C("x")])[0], 20f));
    }

    [Fact]
    public void A_merge_row_opens_its_second_parent_lane_from_the_dot()
    {
        var row = MergeRows()[0];

        var segments = CommitGraphGeometry.Segments(row, top: 0f, rowHeight: 22f, laneWidth: 14f);

        Assert.True(CommitGraphGeometry.IsMerge(row));
        Assert.Equal(new[] { new GraphSegment(10f, 11f, 10f, 22f, 0), new GraphSegment(10f, 11f, 24f, 22f, 1) }, segments);
    }

    [Fact]
    public void Incoming_pass_through_and_outgoing_edges_cover_the_top_full_and_bottom_of_the_row()
    {
        var row = MergeRows()[1];

        var segments = CommitGraphGeometry.Segments(row, top: 22f, rowHeight: 22f, laneWidth: 14f);

        Assert.False(CommitGraphGeometry.IsMerge(row));
        Assert.Equal(
            new[]
            {
                new GraphSegment(24f, 22f, 24f, 33f, 1),
                new GraphSegment(10f, 22f, 10f, 44f, 0),
                new GraphSegment(24f, 33f, 24f, 44f, 1),
            },
            segments
        );
    }

    [Fact]
    public void The_closing_row_bends_the_second_lane_into_the_dot()
    {
        var row = MergeRows()[3];

        var segments = CommitGraphGeometry.Segments(row, top: 66f, rowHeight: 22f, laneWidth: 14f);

        Assert.Equal(new[] { new GraphSegment(10f, 66f, 10f, 77f, 0), new GraphSegment(24f, 66f, 10f, 77f, 1) }, segments);
    }

    [Fact]
    public void Columns_are_right_aligned_with_the_subject_ending_before_the_author()
    {
        var columns = CommitGraphGeometry.Columns(800f, 130f, 74f, 120f);

        Assert.Equal(new ColumnLayout(456f, 466f, 596f, 670f, 790f), columns);
        Assert.Equal(new ColumnLayout(700f, 710f, 810f, 880f, 990f), CommitGraphGeometry.Columns(1000f, 100f, 70f, 110f));
    }

    [Fact]
    public void Badges_are_laid_out_until_one_no_longer_fits()
    {
        RefBadge[] badges =
        [
            new("main", RefBadgeKind.CurrentBranch, 0),
            new("origin/main", RefBadgeKind.RemoteBranch, 0),
            new("v1", RefBadgeKind.Tag, 0),
        ];

        var all = CommitGraphGeometry.LayoutBadges(badges, 40f, 1000f, badge => badge.Text.Length * 6f);
        var clipped = CommitGraphGeometry.LayoutBadges(badges, 40f, 200f, badge => badge.Text.Length * 6f);

        Assert.Equal(
            new[]
            {
                new BadgePlacement(badges[0], 40f, 50f),
                new BadgePlacement(badges[1], 94f, 92f),
                new BadgePlacement(badges[2], 190f, 38f),
            },
            all
        );
        Assert.Equal(2, clipped.Count);
        // A reserve keeps the subject's first characters: the chips stop 30 px earlier, before origin/main.
        Assert.Single(CommitGraphGeometry.LayoutBadges(badges, 40f, 200f, badge => badge.Text.Length * 6f, reserve: 30f));
        Assert.Equal(0f, new CommitGraph().MinSubjectEms);
        Assert.Equal(190f, CommitGraphGeometry.SubjectLeft(clipped, 40f));
        Assert.Equal(40f, CommitGraphGeometry.SubjectLeft([], 40f));
    }

    [Fact]
    public void Local_branches_and_head_badges_have_no_icon()
    {
        Assert.Equal(36f, CommitGraphGeometry.BadgeWidth(new RefBadge("feature", RefBadgeKind.LocalBranch, 0), 24f));
        Assert.Equal(36f, CommitGraphGeometry.BadgeWidth(new RefBadge("HEAD", RefBadgeKind.Head, 0), 24f));
        Assert.Equal(50f, CommitGraphGeometry.BadgeWidth(new RefBadge("stash", RefBadgeKind.Stash, 0), 24f));
    }

    [Theory]
    [InlineData("feat(datagrid): tick rows from code", 15)]
    [InlineData("fix: keep the retry short", 4)]
    [InlineData("feat!: drop the old runner", 6)]
    [InlineData("refactor(git)!: remove the wrapper", 15)]
    [InlineData("fix(a:b): scope with a colon", 9)]
    [InlineData("Merge branch 'feature'", 0)]
    [InlineData("WIP: not conventional", 0)]
    [InlineData("feat:missing space", 0)]
    [InlineData("feat(unclosed: subject", 0)]
    [InlineData("fix:", 0)]
    [InlineData("", 0)]
    public void Conventional_prefixes_are_found(string subject, int expected)
    {
        Assert.Equal(expected, CommitGraphGeometry.ConventionalPrefixLength(subject));
    }

    [Fact]
    public void Visible_rows_cover_the_viewport_inclusively()
    {
        Assert.Equal((0, 9), CommitGraphGeometry.VisibleRows(0, 220, 22f, 100));
        Assert.Equal((0, 10), CommitGraphGeometry.VisibleRows(11, 220, 22f, 100));
        Assert.Equal((0, 4), CommitGraphGeometry.VisibleRows(0, 220, 22f, 5));
        Assert.Equal((0, -1), CommitGraphGeometry.VisibleRows(0, 220, 22f, 0));
        Assert.Equal((0, -1), CommitGraphGeometry.VisibleRows(0, 0, 22f, 10));
        Assert.Equal((0, 4), CommitGraphGeometry.VisibleRows(0, 100, 24.9f, 10));
        Assert.Equal((0, 3), CommitGraphGeometry.VisibleRows(0, 99, 24.75f, 10));
    }

    [Fact]
    public void Row_hit_testing_includes_the_scroll_offset()
    {
        Assert.Equal(0, CommitGraphGeometry.RowAt(0, 0, 22f, 10));
        Assert.Equal(0, CommitGraphGeometry.RowAt(21, 0, 22f, 10));
        Assert.Equal(1, CommitGraphGeometry.RowAt(22, 0, 22f, 10));
        Assert.Equal(2, CommitGraphGeometry.RowAt(5, 44, 22f, 10));
        Assert.Equal(-1, CommitGraphGeometry.RowAt(300, 0, 22f, 10));
        Assert.Equal(-1, CommitGraphGeometry.RowAt(-1, 0, 22f, 10));
    }

    [Fact]
    public void Scroll_offsets_are_clamped_and_revealing_moves_the_least()
    {
        Assert.Equal(2200, CommitGraphGeometry.ContentHeight(100, 22f));
        Assert.Equal(1980, CommitGraphGeometry.ClampOffset(5000, 2200, 220));
        Assert.Equal(0, CommitGraphGeometry.ClampOffset(-5, 2200, 220));
        Assert.Equal(0, CommitGraphGeometry.ClampOffset(40, 100, 220));
        Assert.Equal(0, CommitGraphGeometry.RevealOffset(0, 100, 220, 22f));
        Assert.Equal(242, CommitGraphGeometry.RevealOffset(20, 0, 220, 22f));
        Assert.Equal(30, CommitGraphGeometry.RevealOffset(5, 30, 220, 22f));
        Assert.Equal(9, CommitGraphGeometry.PageRows(220, 22f));
        Assert.Equal(1, CommitGraphGeometry.PageRows(30, 22f));
    }

    [Theory]
    [InlineData(CommitGraphGeometry.VkDown, -1, 0)]
    [InlineData(CommitGraphGeometry.VkDown, 3, 4)]
    [InlineData(CommitGraphGeometry.VkDown, 99, 99)]
    [InlineData(CommitGraphGeometry.VkUp, 0, 0)]
    [InlineData(CommitGraphGeometry.VkUp, -1, 0)]
    [InlineData(CommitGraphGeometry.VkUp, 5, 4)]
    [InlineData(CommitGraphGeometry.VkNext, 5, 14)]
    [InlineData(CommitGraphGeometry.VkNext, 95, 99)]
    [InlineData(CommitGraphGeometry.VkPrior, 5, 0)]
    [InlineData(CommitGraphGeometry.VkHome, 50, 0)]
    [InlineData(CommitGraphGeometry.VkEnd, 50, 99)]
    [InlineData(0x41, 50, int.MinValue)]
    public void Navigation_keys_move_the_selection_within_the_rows(int key, int selected, int expected)
    {
        Assert.Equal(expected, CommitGraphGeometry.NavigationTarget(key, selected, count: 100, pageRows: 9));
    }

    [Fact]
    public void Navigation_does_nothing_without_rows()
    {
        Assert.Equal(int.MinValue, CommitGraphGeometry.NavigationTarget(CommitGraphGeometry.VkDown, -1, 0, 9));
    }

    [Fact]
    public void Palette_indices_wrap_in_both_directions()
    {
        Assert.Equal(0, CommitGraphGeometry.PaletteIndex(8));
        Assert.Equal(5, CommitGraphGeometry.PaletteIndex(13));
        Assert.Equal(7, CommitGraphGeometry.PaletteIndex(-1));
    }

    [Fact]
    public void Author_avatars_are_stable_across_runs()
    {
        Assert.Equal(3, CommitGraphGeometry.AuthorColor("Darkraise") % CommitGraphGeometry.LanePaletteSize);
        Assert.Equal(7, CommitGraphGeometry.AuthorColor("leo") % CommitGraphGeometry.LanePaletteSize);
        var colors = Enumerable.Range(0, 64).Select(i => CommitGraphGeometry.AuthorColor($"author {i}")).ToArray();
        Assert.All(colors, color => Assert.True(color >= 0));
        Assert.Contains(colors, color => color >= CommitGraphGeometry.LanePaletteSize);
        Assert.Equal(CommitGraphGeometry.AuthorColor("Ada"), CommitGraphGeometry.AuthorColor("Ada"));
        Assert.Equal("D", CommitGraphGeometry.Initial("darkraise"));
        Assert.Equal("Đ", CommitGraphGeometry.Initial("  đạt"));
        Assert.Equal("?", CommitGraphGeometry.Initial(" "));
    }

    [Fact]
    public void Dates_are_shown_in_the_given_time_zone()
    {
        var when = new DateTimeOffset(2026, 10, 4, 20, 53, 36, TimeSpan.FromHours(7));

        var plusTwo = TimeZoneInfo.CreateCustomTimeZone("plus-two", TimeSpan.FromHours(2), "plus-two", "plus-two");

        Assert.Equal("04 Oct 2026 13:53", CommitGraphGeometry.FormatDate(when, TimeZoneInfo.Utc));
        Assert.Equal("04 Oct 2026 15:53", CommitGraphGeometry.FormatDate(when, plusTwo));
        Assert.Equal(
            "02 Jan 2025 03:04",
            CommitGraphGeometry.FormatDate(new DateTimeOffset(2025, 1, 2, 3, 4, 59, TimeSpan.Zero), TimeZoneInfo.Utc)
        );
    }

    [Theory]
    [InlineData(1)]
    [InlineData(4)]
    [InlineData(0)]
    public void Derived_segments_equal_the_explicit_ones_row_for_row(int seed)
    {
        var commits = seed == 0 ? LaneFixtures.ThreeHundredLanes() : LaneFixtures.RandomDag(seed, 2000);

        var rows = LaneLayoutBuilder.Compute(commits);
        var reference = ReferenceLaneLayout.Compute(commits);

        Assert.Equal(reference.Count, rows.Count);
        for (var i = 0; i < rows.Count; i++)
        {
            Assert.Equal(
                CommitGraphGeometry.Segments(reference[i], 0f, 22f, 12f),
                CommitGraphGeometry.Segments(rows[i], 0f, 22f, 12f)
            );
            Assert.DoesNotContain(rows[i].Edges, edge => edge.Kind == GraphEdgeKind.PassThrough);
        }
    }

    [Fact]
    public void Derived_segments_are_right_after_every_batch_of_a_streamed_build()
    {
        var commits = LaneFixtures.RandomDag(2, 5000);
        var reference = ReferenceLaneLayout.Compute(commits);
        var builder = new LaneLayoutBuilder();
        var rows = new List<GraphRow>();
        var scratch = new List<GraphLane>();

        for (var start = 0; start < commits.Count; start += 500)
        {
            foreach (var (sha, parents) in commits.Skip(start).Take(500))
                rows.Add(builder.Add(sha, parents));

            for (var i = 0; i < rows.Count; i++)
            {
                Assert.Equal(
                    CommitGraphGeometry.Segments(reference[i], 0f, 22f, 12f),
                    CommitGraphGeometry.Segments(rows[i], 0f, 22f, 12f, scratch)
                );
                Assert.DoesNotContain(rows[i].Edges, edge => edge.Kind == GraphEdgeKind.PassThrough);
            }
        }
    }

    [Fact]
    public void A_hand_built_row_s_explicit_pass_through_edge_is_still_drawn()
    {
        var row = new GraphRow(
            1,
            0,
            [new(GraphEdgeKind.Incoming, 1, 1, 0), new(GraphEdgeKind.PassThrough, 0, 0, 5), new(GraphEdgeKind.Outgoing, 1, 1, 0)],
            2
        );

        var segments = CommitGraphGeometry.Segments(row, top: 0f, rowHeight: 22f, laneWidth: 12f);

        var lane0 = CommitGraphGeometry.LaneX(0, 12f);
        var lane1 = CommitGraphGeometry.LaneX(1, 12f);
        Assert.Equal(
            new[]
            {
                new GraphSegment(lane1, 0f, lane1, 11f, 0),
                new GraphSegment(lane0, 0f, lane0, 22f, 5),
                new GraphSegment(lane1, 11f, lane1, 22f, 0),
            },
            segments
        );
    }
}
