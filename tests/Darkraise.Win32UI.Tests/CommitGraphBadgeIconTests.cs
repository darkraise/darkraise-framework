using Darkraise.Git.Graph;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

namespace Darkraise.Win32UI.Tests;

/// <summary><see cref="CommitGraph.BadgeIconFor"/>: the host's icons on the ref badges.</summary>
[Collection("ThemeManager")]
public sealed class CommitGraphBadgeIconTests : IDisposable
{
    private const float IconAndGap = CommitGraphGeometry.BadgeIconSize + CommitGraphGeometry.BadgeIconGap;

    public CommitGraphBadgeIconTests() => ThemeManager.Initialize();

    public void Dispose() => ThemeManager.Initialize();

    private static CommitGraph Graph(params RefBadgeKind[] kinds)
    {
        var row = new CommitGraphRow(
            $"{0:x40}",
            $"{0:x8}",
            "plain subject",
            "Ada Lovelace",
            new DateTimeOffset(2026, 10, 4, 20, 53, 0, TimeSpan.Zero),
            new GraphRow(0, 0, [], 1),
            [.. kinds.Select(kind => new RefBadge(kind.ToString(), kind, 0))],
            IsHead: false
        );
        var graph = new CommitGraph { Rows = [row] };
        graph.ArrangeOverride(new Rectangle(0, 0, 800, 220));
        return graph;
    }

    private static RecordingDrawingContext Paint(CommitGraph graph)
    {
        var ctx = new RecordingDrawingContext();
        graph.PaintForTest(ctx);
        return ctx;
    }

    private static RecordingDrawingContext.RecordedRect[] Chips(RecordingDrawingContext ctx) =>
        [.. ctx.Rects.Where(rect => rect.Op == "FillRoundedRectWithBorder")];

    // The vertices of the icons a badge paints; a row without lane edges strokes no other path.
    private static IReadOnlyList<(float X, float Y)>[] Drawn(params IconKind[] icons)
    {
        var ctx = new RecordingDrawingContext();
        foreach (var icon in icons)
            ListBoxItemContext.DrawIcon(ctx, icon, 0, 0, CommitGraphGeometry.BadgeIconSize, ThemeManager.Current.Foreground);
        return [.. ctx.PathPoints];
    }

    [Theory]
    [InlineData(RefBadgeKind.LocalBranch, IconKind.None)]
    [InlineData(RefBadgeKind.CurrentBranch, IconKind.Check)]
    [InlineData(RefBadgeKind.RemoteBranch, IconKind.Cloud)]
    [InlineData(RefBadgeKind.Tag, IconKind.Tag)]
    [InlineData(RefBadgeKind.Stash, IconKind.Archive)]
    [InlineData(RefBadgeKind.Worktree, IconKind.Folder)]
    [InlineData(RefBadgeKind.Head, IconKind.None)]
    public void Without_a_map_every_kind_keeps_its_icon(RefBadgeKind kind, IconKind icon)
    {
        var ctx = Paint(Graph(kind));

        Assert.Single(Chips(ctx));
        Assert.Equal(Drawn(icon), ctx.PathPoints);
    }

    [Fact]
    public void A_map_changes_the_worktree_chips_icon_and_not_its_width()
    {
        var graph = Graph(RefBadgeKind.Worktree);
        var before = Paint(graph);

        graph.BadgeIconFor = kind => kind == RefBadgeKind.Worktree ? IconKind.FolderGit2 : null;
        var after = Paint(graph);

        Assert.Equal(Drawn(IconKind.Folder), before.PathPoints);
        Assert.Equal(Drawn(IconKind.FolderGit2), after.PathPoints);
        Assert.Equal(Chips(before), Chips(after));
    }

    [Fact]
    public void An_added_icon_widens_the_chip_and_moves_its_text_the_next_chip_and_the_hit_test_with_it()
    {
        var graph = Graph(RefBadgeKind.LocalBranch, RefBadgeKind.Head);
        var before = Paint(graph);
        var edge = Chips(before)[0].X + Chips(before)[0].W;
        Assert.Equal((-1, -1), graph.RefBadgeAt(edge + 1f, 11f));

        graph.BadgeIconFor = kind => kind == RefBadgeKind.LocalBranch ? IconKind.GitBranch : null;
        var after = Paint(graph);

        Assert.Equal(Drawn(IconKind.GitBranch), after.PathPoints);
        Assert.Equal(Chips(before)[0].W + IconAndGap, Chips(after)[0].W, 0.01);
        Assert.Equal(Chips(before)[0].X, Chips(after)[0].X);
        Assert.Equal(Chips(before)[1].X + IconAndGap, Chips(after)[1].X, 0.01);
        Assert.Equal(Chips(before)[1].W, Chips(after)[1].W, 0.01);
        Assert.Equal(TextX(before, "LocalBranch") + IconAndGap, TextX(after, "LocalBranch"), 0.01);
        Assert.Equal(TextX(before, "plain subject") + IconAndGap, TextX(after, "plain subject"), 0.01);
        Assert.Equal((0, 0), graph.RefBadgeAt(edge + 1f, 11f));

        static float TextX(RecordingDrawingContext ctx, string text) => Assert.Single(ctx.Texts, t => t.Text == text).X;
    }

    [Fact]
    public void A_null_answer_removes_the_icon_and_narrows_the_chip()
    {
        var graph = Graph(RefBadgeKind.Tag);
        var before = Assert.Single(Chips(Paint(graph)));

        graph.BadgeIconFor = _ => null;
        var after = Paint(graph);

        Assert.Empty(after.PathPoints);
        Assert.Equal(before.W - IconAndGap, Assert.Single(Chips(after)).W, 0.01);
    }

    [Fact]
    public void A_hook_that_throws_paints_as_a_null_answer_and_clearing_it_restores_the_icons()
    {
        var graph = Graph(RefBadgeKind.Tag, RefBadgeKind.Worktree);
        var before = Paint(graph);
        graph.BadgeIconFor = _ => null;
        var none = Paint(graph);

        graph.BadgeIconFor = _ => throw new InvalidOperationException("no icon");
        AssertPaints(none);
        graph.BadgeIconFor = null;
        AssertPaints(before);

        void AssertPaints(RecordingDrawingContext expected)
        {
            var ctx = Paint(graph);
            Assert.Equal(expected.PathPoints, ctx.PathPoints);
            Assert.Equal(expected.Rects, ctx.Rects);
            Assert.Equal(expected.Texts, ctx.Texts);
        }
    }

    [Fact]
    public void The_width_statics_ask_the_map_they_are_given()
    {
        var branch = new RefBadge("feature", RefBadgeKind.LocalBranch, 0);
        static IconKind? Map(RefBadgeKind kind) => kind == RefBadgeKind.LocalBranch ? IconKind.GitBranch : null;

        Assert.True(CommitGraphGeometry.HasIcon(RefBadgeKind.LocalBranch, Map));
        Assert.False(CommitGraphGeometry.HasIcon(RefBadgeKind.Tag, Map));
        Assert.Equal(50f, CommitGraphGeometry.BadgeWidth(branch, 24f, Map));
        // The chip fits without its icon and not with it.
        Assert.Single(CommitGraphGeometry.LayoutBadges([branch], 0f, 40f, _ => 24f));
        Assert.Empty(CommitGraphGeometry.LayoutBadges([branch], 0f, 40f, _ => 24f, iconFor: Map));
    }

    [Fact]
    public void Setting_the_hook_repaints()
    {
        var window = WindowTreeFixture.Create();
        var graph = Graph(RefBadgeKind.Tag);
        window.Add(graph);
        window.TakePendingInvalidation();

        graph.BadgeIconFor = _ => IconKind.Bookmark;

        Assert.NotNull(window.PendingDirtyForTest);
    }
}
