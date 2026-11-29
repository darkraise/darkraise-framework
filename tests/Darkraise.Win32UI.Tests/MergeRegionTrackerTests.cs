using Darkraise.Git.Conflicts;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Theming;
using static Darkraise.Win32UI.Tests.MergeResolutionTests;

namespace Darkraise.Win32UI.Tests;

// Sample(): a | conflict 0 (ours b1; base b0; theirs b2,b3) | c | conflict 1 (ours none; base d0; theirs d2) | e
[Collection("ThemeManager")]
public class MergeRegionTrackerTests
{
    private const string Marker = "--- Merge Conflict ---";
    private const int Down = 0x28,
        End = 0x23,
        Home = 0x24;

    public MergeRegionTrackerTests() => ThemeManager.Initialize(AppTheme.Dark, AccentPreset.Blue, SurfacePalette.Neutral);

    private static (MergeRegionTracker Tracker, CodeDisplay Result) Track()
    {
        var tracker = new MergeRegionTracker(Sample());
        var result = new CodeDisplay
        {
            Code = tracker.Text,
            Width = 400,
            Height = 200,
            ReadOnly = false,
        };
        result.TextChanged += change => tracker.Apply(change, line => result.Code.Split('\n')[line]);
        return (tracker, result);
    }

    private static void Tick((MergeRegionTracker Tracker, CodeDisplay Result) t, int conflict, ConflictChoice choice)
    {
        var (start, count) = t.Tracker.ConflictLines[conflict];
        t.Tracker.SetChoice(conflict, choice);
        t.Result.ReplaceLines(start, count, t.Tracker.LinesFor(conflict, choice));
    }

    private static void MoveTo(CodeDisplay display, int line)
    {
        display.HandleKey(Home, true, false);
        for (var i = 0; i < line; i++)
            display.HandleKey(Down, false, false);
        display.HandleKey(End, false, false);
    }

    [Fact]
    public void TheInitialText_MarksEachUnresolvedConflict()
    {
        var (tracker, _) = Track();

        Assert.Equal($"a\n{Marker}\nc\n{Marker}\ne", tracker.Text);
        Assert.Equal([(1, 1), (3, 1)], tracker.ConflictLines);
        Assert.Equal([null, null], tracker.Choices);
    }

    [Fact]
    public void ATick_RewritesTheRegion_AndShiftsTheRegionsBelow()
    {
        var t = Track();

        Tick(t, 0, ConflictChoice.Theirs);

        Assert.Equal("a\nb2\nb3\nc\n" + Marker + "\ne", t.Result.Code);
        Assert.Equal(ConflictChoice.Theirs, t.Tracker.Choices[0]);
        Assert.Equal([(1, 2), (4, 1)], t.Tracker.ConflictLines);
    }

    [Fact]
    public void TypingInsideARegion_MakesItCustom()
    {
        var t = Track();
        Tick(t, 0, ConflictChoice.Ours);
        MoveTo(t.Result, 1);

        t.Result.OnChar('!');

        Assert.Equal(ConflictChoice.Custom, t.Tracker.Choices[0]);
        Assert.Null(t.Tracker.Choices[1]);
    }

    [Fact]
    public void AnEditAcrossARegionsEdge_GrowsTheRegion_AndMakesItCustom()
    {
        var t = Track();
        Tick(t, 0, ConflictChoice.Ours);

        t.Result.ReplaceLines(0, 2, ["a b1"]);

        Assert.Equal(ConflictChoice.Custom, t.Tracker.Choices[0]);
        Assert.Equal((0, 1), t.Tracker.ConflictLines[0]);
        Assert.Equal((2, 1), t.Tracker.ConflictLines[1]);
    }

    [Fact]
    public void AnEditOutsideRegions_KeepsEveryChoice_AndShiftsOnlyWhatIsBelow()
    {
        var t = Track();
        Tick(t, 0, ConflictChoice.Ours);

        t.Result.ReplaceLines(0, 0, ["header", "more"]);

        Assert.Equal(ConflictChoice.Ours, t.Tracker.Choices[0]);
        Assert.Equal([(3, 1), (5, 1)], t.Tracker.ConflictLines);
    }

    [Fact]
    public void UndoingATick_UnresolvesTheConflict_AndRedoResolvesItAgain()
    {
        var t = Track();
        Tick(t, 0, ConflictChoice.Theirs);

        t.Result.Undo();
        var afterUndo = t.Tracker.Choices[0];
        t.Result.Redo();

        Assert.Null(afterUndo);
        Assert.Equal(ConflictChoice.Theirs, t.Tracker.Choices[0]);
    }

    [Fact]
    public void PastingSeveralLinesInsideARegion_GrowsItAsCustom()
    {
        var t = Track();
        Tick(t, 0, ConflictChoice.Ours);
        MoveTo(t.Result, 1);
        t.Result.ClipboardGet = () => "x\ny";

        t.Result.Paste();

        Assert.Equal(ConflictChoice.Custom, t.Tracker.Choices[0]);
        Assert.Equal((1, 2), t.Tracker.ConflictLines[0]);
    }

    [Fact]
    public void AMultiCaretEdit_ReachingBothConflicts_MakesBothCustom()
    {
        var t = Track();
        Tick(t, 0, ConflictChoice.Ours);
        Tick(t, 1, ConflictChoice.Theirs);
        MoveTo(t.Result, 1);
        t.Result.AddCaretBelow();
        t.Result.AddCaretBelow();

        t.Result.OnChar('!');

        Assert.Equal([ConflictChoice.Custom, ConflictChoice.Custom], t.Tracker.Choices);
    }

    [Fact]
    public void AnEmptyResolution_KeepsItsPlace_AndTypingThereBelongsToIt()
    {
        var t = Track();
        Tick(t, 1, ConflictChoice.Ours);

        var empty = t.Tracker.ConflictLines[1];
        t.Result.ReplaceLines(empty.Start, 0, ["typed"]);

        Assert.Equal((3, 0), empty);
        Assert.Equal(ConflictChoice.Custom, t.Tracker.Choices[1]);
        Assert.Equal((3, 1), t.Tracker.ConflictLines[1]);
    }

    [Fact]
    public void TypingARegionBackToASidesText_TakesThatChoice()
    {
        var t = Track();
        Tick(t, 0, ConflictChoice.Ours);

        t.Result.ReplaceLines(1, 1, ["b2", "b3"]);

        Assert.Equal(ConflictChoice.Theirs, t.Tracker.Choices[0]);
    }

    [Fact]
    public void AddingTheOtherSide_GrowsTheRegionOverBothSides()
    {
        var t = Track();
        Tick(t, 0, ConflictChoice.Ours);

        Tick(t, 0, ConflictChoice.OursThenTheirs);

        Assert.Equal((1, 3), t.Tracker.ConflictLines[0]);
        Assert.Equal((5, 1), t.Tracker.ConflictLines[1]);
        Assert.Equal(ConflictChoice.OursThenTheirs, t.Tracker.Choices[0]);
    }

    [Fact]
    public void EnterAtTheEndOfARegion_KeepsTheNewLineInside()
    {
        var t = Track();
        Tick(t, 0, ConflictChoice.Ours);
        MoveTo(t.Result, 1);

        t.Result.HandleKey(0x0D, false, false);

        Assert.Equal((1, 2), t.Tracker.ConflictLines[0]);
        Assert.Equal(ConflictChoice.Custom, t.Tracker.Choices[0]);
    }
}
