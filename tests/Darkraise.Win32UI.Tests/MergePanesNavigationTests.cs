using Darkraise.Git.Conflicts;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Core;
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
    public void TheNavigationIcons_AreChevrons_UntilTheHostSetsThem()
    {
        var panes = MergePanesTests.Panes();
        Assert.Equal((IconKind.ChevronUp, IconKind.ChevronDown), (panes.PreviousConflictIcon, panes.NextConflictIcon));
        Assert.Equal((IconKind.ChevronUp, IconKind.ChevronDown), (panes.PreviousButton.Icon, panes.NextButton.Icon));

        panes.PreviousConflictIcon = IconKind.ArrowUp;
        panes.NextConflictIcon = IconKind.ArrowDown;

        Assert.Equal((IconKind.ArrowUp, IconKind.ArrowDown), (panes.PreviousConflictIcon, panes.NextConflictIcon));
        Assert.Equal((IconKind.ArrowUp, IconKind.ArrowDown), (panes.PreviousButton.Icon, panes.NextButton.Icon));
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

/// <summary>
/// Ctrl+Z, Ctrl+Y and Ctrl+Shift+Z reach the result from any focus inside the panes. The keys go through the window's
/// router from the focused control, with the modifiers held through <see cref="InputState.KeyDownOverrideForTest"/>,
/// which is process-wide, hence the collection.
/// </summary>
[Collection("LiveInputState")]
public class MergePanesUndoKeysTests
{
    private const int VkShift = 0x10,
        VkControl = 0x11,
        VkAlt = 0x12,
        VkSpace = 0x20,
        VkY = 0x59,
        VkZ = 0x5A;

    private const string Unresolved = "a\n--- Merge Conflict ---\nc\n--- Merge Conflict ---\ne";
    private const string AllTheirs = "a\nb2\nb3\nc\nd2\ne";

    public MergePanesUndoKeysTests() => ThemeManager.Initialize(AppTheme.Dark, AccentPreset.Blue, SurfacePalette.Neutral);

    private static (InputRouter Router, MergePanes Panes) Wire(bool document = true)
    {
        var window = new Window { Width = 1200, Height = 700 };
        var router = new InputRouter(window);
        window.SetInputRouterForTest(router);
        var panes = new MergePanes { Palette = () => MergeViewTests.Colors, Document = document ? Sample() : null };
        window.Add(panes);
        window.SimulateHandleCreatedForTest();
        return (router, panes);
    }

    private static bool Press(InputRouter router, int key, params int[] held)
    {
        InputState.KeyDownOverrideForTest = held.Contains;
        try
        {
            return router.HandleKeyDown(key);
        }
        finally
        {
            InputState.KeyDownOverrideForTest = _ => false;
        }
    }

    // Focuses the theirs header tick and ticks it with Space, as a user does.
    private static void TickAllTheirs(InputRouter router, MergePanes panes)
    {
        router.SetFocus(panes.TheirsHeaderTick, focusVisible: true);
        Press(router, VkSpace);
        router.HandleKeyUp(VkSpace);
        AssertAllTheirs(panes);
    }

    private static void AssertAllTheirs(MergePanes panes)
    {
        Assert.Equal(AllTheirs, panes.ResultPane.Code);
        Assert.Equal([ConflictChoice.Theirs, ConflictChoice.Theirs], panes.Choices);
        Assert.Equal((true, false), (panes.TheirsHeaderTick.IsChecked, panes.TheirsHeaderTick.IsIndeterminate));
        Assert.All(panes.TheirsLines, l => Assert.Equal(GutterMarker.Ticked, panes.TheirsPane.GutterMarkers!(l.Start)));
        Assert.Equal("2/2", panes.CounterLabel.Text);
    }

    private static void AssertUnresolved(MergePanes panes)
    {
        Assert.Equal(Unresolved, panes.ResultPane.Code);
        Assert.Equal([null, null], panes.Choices);
        Assert.Equal((false, false), (panes.TheirsHeaderTick.IsChecked, panes.TheirsHeaderTick.IsIndeterminate));
        Assert.All(panes.TheirsLines, l => Assert.Equal(GutterMarker.Unticked, panes.TheirsPane.GutterMarkers!(l.Start)));
        Assert.Equal("0/2", panes.CounterLabel.Text);
    }

    [Theory]
    [InlineData(VkY, false)]
    [InlineData(VkZ, true)]
    public void FromAHeaderTick_CtrlZUndoesTickAll_AndBothRedoKeysRedoIt(int redoKey, bool redoShift)
    {
        var (router, panes) = Wire();
        TickAllTheirs(router, panes);

        Assert.True(Press(router, VkZ, VkControl));
        AssertUnresolved(panes);
        Assert.Same(panes.TheirsHeaderTick, router.FocusedControl);

        Assert.True(redoShift ? Press(router, redoKey, VkControl, VkShift) : Press(router, redoKey, VkControl));
        AssertAllTheirs(panes);
        Assert.Same(panes.TheirsHeaderTick, router.FocusedControl);
    }

    [Fact]
    public void FromAReadOnlySidePaneAndACounterButton_CtrlZUndoesAndCtrlYRedoes()
    {
        var (router, panes) = Wire();
        foreach (var focused in (Control[])[panes.TheirsPane, panes.OursPane, panes.NextButton])
        {
            TickAllTheirs(router, panes);
            router.SetFocus(focused);

            Assert.True(Press(router, VkZ, VkControl));
            AssertUnresolved(panes);
            Assert.True(Press(router, VkY, VkControl));
            AssertAllTheirs(panes);
            Assert.True(Press(router, VkZ, VkControl));
            Assert.Same(focused, router.FocusedControl);
        }
    }

    [Fact]
    public void InTheResult_OnePressUndoesOneStep()
    {
        var (router, panes) = Wire();
        panes.Choose(0, ConflictChoice.Ours);
        panes.Choose(1, ConflictChoice.Theirs);
        router.SetFocus(panes.ResultPane);

        Assert.True(Press(router, VkZ, VkControl));
        ConflictChoice?[] afterUndo = [.. panes.Choices];
        Assert.True(Press(router, VkZ, VkControl));
        ConflictChoice?[] afterSecondUndo = [.. panes.Choices];
        Assert.True(Press(router, VkY, VkControl));

        Assert.Equal([ConflictChoice.Ours, null], afterUndo);
        Assert.Equal([null, null], afterSecondUndo);
        Assert.Equal([ConflictChoice.Ours, null], panes.Choices);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void WithNothingToUndoOrWithoutADocument_TheKeysAreClaimedAndChangeNothing(bool document)
    {
        var (router, panes) = Wire(document);
        router.SetFocus(panes.TheirsHeaderTick);
        var before = panes.ResultPane.Code;

        Assert.True(Press(router, VkZ, VkControl));
        Assert.True(Press(router, VkY, VkControl));
        Assert.True(Press(router, VkZ, VkControl, VkShift));

        Assert.Equal(before, panes.ResultPane.Code);
        Assert.False(panes.ResultPane.CanUndo || panes.ResultPane.CanRedo);
    }

    [Theory]
    [InlineData(VkZ, new int[0])]
    [InlineData(VkY, new int[0])]
    [InlineData(VkZ, new[] { VkShift })]
    [InlineData(VkZ, new[] { VkControl, VkAlt })]
    [InlineData(VkY, new[] { VkControl, VkAlt })]
    [InlineData(VkZ, new[] { VkControl, VkShift, VkAlt })]
    public void WithoutCtrl_OrWithAlt_TheKeysPassOn(int key, int[] held)
    {
        var (router, panes) = Wire();
        TickAllTheirs(router, panes);

        Assert.False(Press(router, key, held));

        AssertAllTheirs(panes);
    }

    [Fact]
    public void WhileTheResultIsReadOnly_TheKeysPassOn()
    {
        var (router, panes) = Wire();
        TickAllTheirs(router, panes);
        panes.ResultPane.ReadOnly = true;

        Assert.False(Press(router, VkZ, VkControl));

        AssertAllTheirs(panes);
    }

    [Fact]
    public void TheFindBarsField_KeepsItsOwnCtrlZ()
    {
        var (router, panes) = Wire();
        TickAllTheirs(router, panes);
        panes.ResultPane.ShowFindBar();
        router.SetFocus(panes.ResultPane.FindBarForTest!.FindInput);

        Press(router, VkZ, VkControl);

        AssertAllTheirs(panes);
    }
}
