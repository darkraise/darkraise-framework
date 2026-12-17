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

    private const int Conflicts = 300;

    private static void Replace(List<string> lines, TextChange change, IReadOnlyList<string> newLines)
    {
        lines.RemoveRange(change.StartLine, change.OldLineCount);
        lines.InsertRange(change.StartLine, newLines);
    }

    // Every marker replaced, last conflict first: two lines equal to its first side, one line, or three lines.
    private static List<(TextChange Change, IReadOnlyList<string> NewLines)> ReplaceEveryMarker(MergeRegionTracker tracker)
    {
        List<(TextChange, IReadOnlyList<string>)> changes = [];
        for (int conflict = Conflicts - 1; conflict >= 0; conflict--)
        {
            IReadOnlyList<string> lines = (conflict % 3) switch
            {
                0 => tracker.LinesFor(conflict, ConflictChoice.Ours),
                1 => [$"typed {conflict}"],
                _ => [$"typed {conflict}", "", "more"],
            };
            changes.Add((new TextChange(tracker.ConflictLines[conflict].Start, 1, lines.Count, false), lines));
        }
        return changes;
    }

    [Fact]
    public void A_bottom_up_batch_equals_applying_each_change()
    {
        var document = MergeScaleFixture.Build(3_000, Conflicts);
        var batched = new MergeRegionTracker(document);
        var oneByOne = new MergeRegionTracker(document);
        var changes = ReplaceEveryMarker(batched);
        var lines = oneByOne.Text.Split('\n').ToList();

        batched.ApplyBatch(changes);
        foreach (var (change, newLines) in changes)
        {
            Replace(lines, change, newLines);
            oneByOne.Apply(change, line => lines[line]);
        }

        Assert.Equal(oneByOne.ConflictLines, batched.ConflictLines);
        Assert.Equal(oneByOne.Choices, batched.Choices);
        Assert.Equal(oneByOne.ShadowForTest, batched.ShadowForTest);
        Assert.Equal(lines, batched.ShadowForTest);
        Assert.Equal([ConflictChoice.Ours, ConflictChoice.Custom, ConflictChoice.Custom], batched.Choices.Take(3));
    }

    [Fact]
    public void A_top_down_batch_applies_one_at_a_time()
    {
        var tracker = new MergeRegionTracker(MergeScaleFixture.Build(3_000, Conflicts));
        (int, int)[] initial = [.. tracker.ConflictLines];
        tracker.ApplyBatch(ReplaceEveryMarker(tracker));
        Assert.NotEqual(initial, tracker.ConflictLines);
        var undo = Enumerable
            .Range(0, Conflicts)
            .Select(conflict =>
                (
                    new TextChange(initial[conflict].Item1, tracker.ConflictLines[conflict].Count, 1, false),
                    (IReadOnlyList<string>)[Marker]
                )
            )
            .ToList();

        tracker.ApplyBatch(undo);

        Assert.Equal(initial, tracker.ConflictLines);
        Assert.All(tracker.Choices, choice => Assert.Null(choice));
        Assert.Equal(tracker.Text.Split('\n'), tracker.ShadowForTest);
    }

    // Neighbouring, empty and grown conflicts under edits that cross, touch and miss them.
    [Fact]
    public void Random_bottom_up_batches_move_ranges_as_single_changes_do()
    {
        var random = new Random(20261212);
        for (int round = 0; round < 2_000; round++)
        {
            List<ConflictRegion> regions = [];
            for (int i = 0; i < 6; i++)
            {
                string[] common = [.. Enumerable.Range(0, random.Next(0, 3)).Select(line => $"common {i} {line}")];
                regions.Add(new ConflictRegion(ConflictRegionKind.Common, common, common, common));
                regions.Add(new ConflictRegion(ConflictRegionKind.Conflict, ["ours"], ["base"], []));
            }
            var document = new ConflictDocument("file", regions, "\n");
            var batched = new MergeRegionTracker(document);
            var oneByOne = new MergeRegionTracker(document);
            var lines = batched.Text.Split('\n').ToList();
            for (int batch = 0; batch < 3; batch++)
            {
                List<(TextChange, IReadOnlyList<string>)> changes = [];
                for (int end = lines.Count - random.Next(0, 2); end > 0; end -= random.Next(0, 3))
                {
                    int start = Math.Max(0, end - random.Next(1, 4));
                    string[] added =
                    [
                        .. Enumerable
                            .Range(0, random.Next(1, 4))
                            .Select(line => random.Next(2) == 0 && start + line < end ? lines[start + line] : $"new {line}"),
                    ];
                    if (random.Next(4) == 0 && lines.Count > end)
                    {
                        // As the document reports whole lines deleted: the line after them is rewritten unchanged.
                        added = [lines[end - 1]];
                    }
                    var change = new TextChange(start, end - start, added.Length, false);
                    changes.Add((change, added));
                    Replace(lines, change, added);
                    oneByOne.Apply(change, line => lines[line]);
                    end = start;
                }

                batched.ApplyBatch(changes);

                Assert.Equal(oneByOne.ConflictLines, batched.ConflictLines);
                Assert.Equal(lines, batched.ShadowForTest);
            }
        }
    }

    [Fact]
    public void A_reset_is_ignored()
    {
        var tracker = new MergeRegionTracker(Sample());

        tracker.ApplyBatch([(TextChange.Reset, [])]);

        Assert.Equal([(1, 1), (3, 1)], tracker.ConflictLines);
        Assert.Equal(tracker.Text.Split('\n'), tracker.ShadowForTest);
    }

    [Fact]
    public void LinesFor_builds_one_resolution_per_state()
    {
        var tracker = new MergeRegionTracker(MergeScaleFixture.Build(3_000, Conflicts));

        for (int i = 0; i < 1_000; i++)
            tracker.LinesFor(i % Conflicts, i % 2 == 0 ? ConflictChoice.Ours : ConflictChoice.TheirsThenOurs);
        Assert.Equal(1, tracker.ResolutionBuildsForTest);

        tracker.SetChoice(0, ConflictChoice.Theirs);
        tracker.LinesFor(0, ConflictChoice.Theirs);
        Assert.Equal(2, tracker.ResolutionBuildsForTest);

        tracker.ApplyBatch(ReplaceEveryMarker(tracker));
        Assert.Equal(3, tracker.ResolutionBuildsForTest);
    }

    [Fact]
    public void ConflictAt_finds_each_range()
    {
        var tracker = new MergeRegionTracker(MergeScaleFixture.Build(3_000, Conflicts));
        tracker.ApplyBatch(ReplaceEveryMarker(tracker));
        var (emptied, count) = tracker.ConflictLines[7];
        tracker.ApplyBatch([(new TextChange(emptied, count + 1, 1, false), [tracker.ShadowForTest[emptied + count]])]);
        Assert.Equal(0, tracker.ConflictLines[7].Count);

        int[] expected =
        [
            .. Enumerable
                .Range(0, tracker.ShadowForTest.Count)
                .Select(line =>
                    tracker.ConflictLines.ToList().FindIndex(range => range.Start <= line && line < range.Start + range.Count)
                ),
        ];

        Assert.Equal(expected, Enumerable.Range(0, expected.Length).Select(tracker.ConflictAt));
        Assert.Equal(-1, tracker.ConflictAt(expected.Length));
        Assert.Equal(-1, tracker.ConflictAt(-1));
    }
}
