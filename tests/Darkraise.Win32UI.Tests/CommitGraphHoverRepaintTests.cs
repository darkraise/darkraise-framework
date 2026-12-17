using Darkraise.Git.Graph;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Controls.Scrolling;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

namespace Darkraise.Win32UI.Tests;

[Collection("ThemeManager")]
public sealed class CommitGraphHoverRepaintTests
{
    public CommitGraphHoverRepaintTests() => ThemeManager.Initialize();

    private static CommitGraphRow Row(int index) =>
        new(
            $"{index:x40}",
            $"{index:x8}",
            $"subject {index}",
            "Ada Lovelace",
            new DateTimeOffset(2026, 10, 4, 20, 53, 0, TimeSpan.Zero),
            new GraphRow(0, 0, [], 1),
            index == 0 ? [new RefBadge("main", RefBadgeKind.LocalBranch, 0)] : [],
            IsHead: false
        );

    private static (Window Window, CommitGraph Graph) InWindow()
    {
        var window = WindowTreeFixture.Create();
        var graph = new CommitGraph { Rows = Enumerable.Range(0, 20).Select(Row).ToArray(), RowHeight = 22 };
        window.Add(graph);
        (graph.X, graph.Y, graph.Width, graph.Height) = (0, 0, 800, 220);
        graph.ArrangeOverride(new Rectangle(0, 0, 800, 220));
        window.TakePendingInvalidation();
        return (window, graph);
    }

    private static int ContentWidth => 800 - ScrollbarPainter.StripWidth;

    [Fact]
    public void Moving_the_hover_dirties_exactly_the_two_rows()
    {
        var (window, graph) = InWindow();
        graph.MouseMoveForTest(100, 50);
        window.TakePendingInvalidation();

        graph.MouseMoveForTest(100, 70);

        Assert.Equal(new Rectangle(0, 44, ContentWidth, 44), window.PendingDirtyForTest);
        Assert.False(window.PendingWholeWindowForTest);
    }

    [Fact]
    public void Leaving_dirties_only_the_row_that_was_hovered()
    {
        var (window, graph) = InWindow();
        graph.MouseMoveForTest(100, 70);
        window.TakePendingInvalidation();

        graph.MouseLeaveForTest();

        Assert.Equal(new Rectangle(0, 66, ContentWidth, 22), window.PendingDirtyForTest);
    }

    [Fact]
    public void Badge_hit_testing_survives_a_hover_repaint()
    {
        var (window, graph) = InWindow();
        var (ctx, recorder) = CommitGraphRecorder.Create();
        graph.PaintForTest(ctx);
        var chip = recorder.Calls.First(call => call.Method == "FillRoundedRectWithBorder");
        var x = (float)chip.Arguments[0]! + (float)chip.Arguments[2]! / 2f;
        var y = (float)chip.Arguments[1]! + (float)chip.Arguments[3]! / 2f;
        graph.MouseMoveForTest(100, 50);
        window.TakePendingInvalidation();

        graph.MouseMoveForTest(100, 70);
        Assert.Equal(new Rectangle(0, 44, ContentWidth, 44), window.PendingDirtyForTest);
        var (second, _) = CommitGraphRecorder.Create();
        graph.PaintForTest(second);

        Assert.Equal((0, 0), graph.RefBadgeAt(x, y));
    }

    [Fact]
    public void Scrolling_still_repaints_the_whole_control()
    {
        var (window, graph) = InWindow();

        Assert.True(graph.MouseWheelForTest(-120));

        Assert.True(
            window.PendingDirtyForTest is { } dirty && dirty.X <= 0 && dirty.Y <= 0 && dirty.Right >= 800 && dirty.Bottom >= 220
        );
    }
}
