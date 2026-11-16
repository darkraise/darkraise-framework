using Darkraise.Git.Conflicts;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Theming;
using static Darkraise.Win32UI.Tests.MergeResolutionTests;

namespace Darkraise.Win32UI.Tests;

[Collection("ThemeManager")]
public class MergePanesNavigationTests
{
    private const int VkSpace = 0x20,
        VkUp = 0x26,
        VkDown = 0x28,
        VkN = 0x4E,
        VkP = 0x50;

    public MergePanesNavigationTests() => ThemeManager.Initialize(AppTheme.Dark, AccentPreset.Blue, SurfacePalette.Neutral);

    private static string[] Lines(string prefix, int count) => [.. Enumerable.Range(0, count).Select(i => $"{prefix}{i}")];

    // 100 common lines, conflict 0 (ours 1 line, theirs 3), 100 common lines, conflict 1 (ours 2, theirs 1), 100 common lines.
    private static ConflictDocument Long() =>
        new(
            "src/long.txt",
            [
                Common(Lines("x", 100)),
                Conflict(["o0"], ["b0"], ["t0", "t1", "t2"]),
                Common(Lines("y", 100)),
                Conflict(["o1", "o2"], ["b1"], ["t3"]),
                Common(Lines("z", 100)),
            ],
            "\n"
        );

    private static int TopLine(CodeDisplay pane) => pane.VerticalScrollOffset / pane.DebugRowHeight();

    [Fact]
    public void TheCounter_ReadsResolvedOverTotal_DestructiveUntilComplete_ThenSuccess()
    {
        var panes = MergePanesTests.Panes();
        var start = (panes.CounterLabel.Text, panes.CounterLabel.TextColor);

        panes.Choose(0, ConflictChoice.Ours);
        var half = panes.CounterLabel.Text;
        panes.Choose(1, ConflictChoice.Theirs);

        Assert.Equal(("0/2", ThemeColor.Destructive), start);
        Assert.Equal("1/2", half);
        Assert.Equal(("2/2", ThemeColor.Success), (panes.CounterLabel.Text, panes.CounterLabel.TextColor));
    }

    [Fact]
    public void NextAndPrevious_MoveTheCurrentConflict_AndStopAtTheEnds()
    {
        var panes = MergePanesTests.Panes();
        var raised = 0;
        panes.CurrentConflictChanged += (_, _) => raised++;
        var first = (panes.CurrentConflict, panes.PreviousButton.Enabled, panes.NextButton.Enabled);

        panes.NextButton.PerformClick();
        var second = (panes.CurrentConflict, panes.PreviousButton.Enabled, panes.NextButton.Enabled);
        panes.PreviousButton.PerformClick();

        Assert.Equal((0, false, true), first);
        Assert.Equal((1, true, false), second);
        Assert.Equal(0, panes.CurrentConflict);
        Assert.Equal(2, raised);
    }

    [Fact]
    public void SettingTheCurrentConflict_ScrollsEveryPaneToIt_WithOneLineOfContext()
    {
        var panes = MergePanesTests.Panes(Long());

        panes.CurrentConflict = 1;

        Assert.Equal(panes.TheirsLines[1].Start - 1, TopLine(panes.TheirsPane));
        Assert.Equal(panes.OursLines[1].Start - 1, TopLine(panes.OursPane));
        Assert.Equal(201 - 1, TopLine(panes.ResultPane)); // result: x0-x99, marker 100, y0-y99, marker 201
    }

    [Fact]
    public void ScrollingOnePane_ScrollsTheOthers_KeepingTheRegionsAligned()
    {
        var panes = MergePanesTests.Panes(Long());
        var row = panes.ResultPane.DebugRowHeight();

        panes.ResultPane.VerticalScrollOffset = 201 * row;

        Assert.Equal(panes.TheirsLines[1].Start, TopLine(panes.TheirsPane));
        Assert.Equal(panes.OursLines[1].Start, TopLine(panes.OursPane));
        panes.TheirsPane.VerticalScrollOffset = 50 * row;
        Assert.Equal(50, TopLine(panes.ResultPane));
        Assert.Equal(50, TopLine(panes.OursPane));
    }

    [Fact]
    public void ScrollingOnePane_PartWayIntoARow_KeepsTheOthersInStep()
    {
        var panes = MergePanesTests.Panes(Long());
        var row = panes.ResultPane.DebugRowHeight();

        panes.TheirsPane.VerticalScrollOffset = 50 * row + row / 3;

        Assert.Equal(row / 3, panes.OursPane.VerticalScrollOffset % row);
        Assert.Equal(row / 3, panes.ResultPane.VerticalScrollOffset % row);
        Assert.Equal(50, TopLine(panes.OursPane));
    }

    [Fact]
    public void AltDownAndAltUp_MoveBetweenConflicts_InEveryPane()
    {
        var panes = MergePanesTests.Panes();

        Assert.True(panes.PaneKey(panes.ResultPane, VkDown, ctrl: false, shift: false, alt: true));
        var afterResult = panes.CurrentConflict;
        Assert.True(panes.PaneKey(panes.OursPane, VkUp, ctrl: false, shift: false, alt: true));

        Assert.Equal(1, afterResult);
        Assert.Equal(0, panes.CurrentConflict);
    }

    [Fact]
    public void NAndP_MoveInTheSidePanes_NotInTheResult()
    {
        var panes = MergePanesTests.Panes();

        panes.PaneKey(panes.ResultPane, VkN, ctrl: false, shift: false, alt: false);
        var inResult = panes.CurrentConflict;
        panes.PaneKey(panes.TheirsPane, VkN, ctrl: false, shift: false, alt: false);
        var afterN = panes.CurrentConflict;
        panes.PaneKey(panes.TheirsPane, VkP, ctrl: false, shift: false, alt: false);

        Assert.Equal(0, inResult);
        Assert.Equal(1, afterN);
        Assert.Equal(0, panes.CurrentConflict);
    }

    [Fact]
    public void Space_InASidePane_TogglesThatSidesTickOnTheCurrentConflict()
    {
        var panes = MergePanesTests.Panes();

        panes.PaneKey(panes.OursPane, VkSpace, ctrl: false, shift: false, alt: false);
        var afterOurs = panes.Choices[0];
        panes.PaneKey(panes.TheirsPane, VkSpace, ctrl: false, shift: false, alt: false);

        Assert.Equal(ConflictChoice.Ours, afterOurs);
        Assert.Equal(ConflictChoice.OursThenTheirs, panes.Choices[0]);
    }

    [Fact]
    public void F6_CyclesTheirsOursResult_AndShiftF6GoesBack()
    {
        var panes = MergePanesTests.Panes();

        Assert.Same(panes.OursPane, panes.NextPane(panes.TheirsPane, backwards: false));
        Assert.Same(panes.ResultPane, panes.NextPane(panes.OursPane, backwards: false));
        Assert.Same(panes.TheirsPane, panes.NextPane(panes.ResultPane, backwards: false));
        Assert.Same(panes.ResultPane, panes.NextPane(panes.TheirsPane, backwards: true));
    }

    [Fact]
    public void TheConflictMenu_ListsTheRegionsChoicesPlusClear_AndBaseResolvesToBase()
    {
        var panes = MergePanesTests.Panes();
        var items = panes.ConflictMenu(0).Where(i => !i.IsSeparator).ToList();

        Assert.Equal(["Ours", "Theirs", "Ours + theirs", "Theirs + ours", "Base", "Clear"], items.Select(i => i.Text));
        Assert.False(items[^1].IsEnabled);
        items.Single(i => i.Text == "Base").Command!.Execute(null);

        Assert.Equal(ConflictChoice.Base, panes.Choices[0]);
        Assert.StartsWith("a\nb0\nc\n", panes.ResultPane.Code);
        Assert.True(panes.ConflictMenu(0).Single(i => i.Text == "Clear").IsEnabled);
    }

    [Fact]
    public void AConflictWithoutABase_OffersNoBase()
    {
        var panes = MergePanesTests.Panes(new ConflictDocument("n.txt", [Common("a"), Conflict(["x"], [], ["y"])], "\n"));

        Assert.DoesNotContain(panes.ConflictMenu(0), i => i.Text == "Base");
    }
}
