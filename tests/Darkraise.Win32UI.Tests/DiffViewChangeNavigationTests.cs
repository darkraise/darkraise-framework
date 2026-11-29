using Darkraise.Git.Diff;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;
using static Darkraise.Win32UI.Tests.DiffLayoutTests;

namespace Darkraise.Win32UI.Tests;

[Collection("ThemeManager")]
public class DiffViewChangeNavigationTests
{
    public DiffViewChangeNavigationTests() => ThemeManager.Initialize();

    private static FileDiff TwoChanges() =>
        Diff(
            new DiffHunk(
                1,
                7,
                1,
                7,
                "@@ -1,7 +1,7 @@",
                [
                    Context(1, 1, "a"),
                    Context(2, 2, "b"),
                    Context(3, 3, "c"),
                    Deleted(4, "d"),
                    Added(4, "D"),
                    Context(5, 5, "e"),
                    Context(6, 6, "f"),
                    Context(7, 7, "g"),
                ]
            ),
            new DiffHunk(
                100,
                3,
                100,
                4,
                "@@ -100,3 +100,4 @@",
                [Context(100, 100, "x"), Added(101, "y"), Context(101, 102, "z"), Context(102, 103, "w")]
            )
        );

    private static DiffView View(FileDiff? diff)
    {
        var view = new DiffView { Diff = diff };
        view.ArrangeOverride(new Rectangle(0, 0, 400, 100));
        return view;
    }

    [Fact]
    public void WithoutADiff_ThereIsNowhereToGo()
    {
        var view = View(null);

        Assert.False(view.CanGoToNextChange);
        Assert.False(view.CanGoToPreviousChange);
    }

    [Fact]
    public void Next_WalksTheChangesInOrder_AndPreviousWalksBack()
    {
        var view = View(TwoChanges());

        Assert.True(view.CanGoToNextChange);
        Assert.False(view.CanGoToPreviousChange);
        view.GoToNextChange();
        var first = view.ScrollOffset;
        view.GoToNextChange();
        var second = view.ScrollOffset;
        var atLast = view.CanGoToNextChange;
        view.GoToPreviousChange();

        Assert.True(second > first, $"{first} then {second}");
        Assert.False(atLast);
        Assert.Equal(first, view.ScrollOffset);
        Assert.False(view.CanGoToPreviousChange);
        Assert.True(view.CanGoToNextChange);
    }

    [Fact]
    public void ANewDiff_ForgetsTheCurrentChange()
    {
        var view = View(TwoChanges());
        view.GoToNextChange();
        view.GoToNextChange();

        view.Diff = TwoChanges();

        Assert.True(view.CanGoToNextChange);
        Assert.False(view.CanGoToPreviousChange);
    }

    [Fact]
    public void SideBySide_NavigatesTheSameChanges()
    {
        var view = View(TwoChanges());
        view.Mode = DiffViewMode.SideBySide;

        view.GoToNextChange();
        view.GoToNextChange();

        Assert.False(view.CanGoToNextChange);
        Assert.True(view.CanGoToPreviousChange);
    }
}
