using Darkraise.Git.Conflicts;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Theming;

namespace Darkraise.Win32UI.Tests;

[Collection("ThemeManager")]
public class MergePanesModelTests
{
    private const int Backspace = 0x08;
    private const int Enter = 0x0D;

    public MergePanesModelTests() => ThemeManager.Initialize(AppTheme.Dark, AccentPreset.Blue, SurfacePalette.Neutral);

    private static ConflictDocument ThreeConflicts()
    {
        static ConflictRegion Common(params string[] lines) => new(ConflictRegionKind.Common, lines, lines, lines);
        return new ConflictDocument(
            "file.txt",
            [
                Common("a", "b"),
                new(ConflictRegionKind.Conflict, ["ours 0"], ["base 0"], ["theirs 0", "theirs 0 more"]),
                Common("c", "d", "e"),
                new(ConflictRegionKind.Conflict, ["ours 1", "ours 1 more"], ["base 1", "base 1 more"], ["theirs 1"]),
                Common("f"),
                new(ConflictRegionKind.Conflict, ["ours 2"], ["base 2"], ["theirs 2"]),
                Common("g", "h"),
            ],
            "\r\n"
        );
    }

    private static List<string> ResultLines(MergePanes panes)
    {
        var document = panes.ResultPane.TextDocument;
        return [.. Enumerable.Range(0, document.LineCount).Select(document.GetLine)];
    }

    [Theory]
    [InlineData(1, false)]
    [InlineData(2, false)]
    [InlineData(3, false)]
    [InlineData(4, false)]
    [InlineData(5, false)]
    [InlineData(1, true)]
    [InlineData(2, true)]
    [InlineData(3, true)]
    [InlineData(4, true)]
    [InlineData(5, true)]
    public void Random_edits_match_the_string_model(int seed, bool large)
    {
        var document = large ? MergeScaleFixture.Build(3_000, 300) : ThreeConflicts();
        var panes = MergePanesTests.Panes(document);
        panes.ConfirmReplace = _ => Task.FromResult(true);
        var model = new LegacyMergeModel(document);
        CodeDisplay[] both = [panes.ResultPane, model.Result];
        var random = new Random(seed);

        for (int step = 0; step < 500; step++)
        {
            int line = random.Next(panes.ResultPane.TextDocument.LineCount);
            int column = random.Next(panes.ResultPane.TextDocument.GetLine(line).Length + 1);
            int conflict = random.Next(panes.ConflictCount);
            bool theirs = random.Next(2) == 0;
            int kind = random.Next(100);
            if (kind < 85)
                Array.ForEach(both, pane => pane.SetCaretForTest(line, column));
            string did;
            switch (kind)
            {
                case < 25:
                    did = "type";
                    Array.ForEach(both, pane => pane.OnChar('x'));
                    break;
                case < 35:
                    did = "enter";
                    Array.ForEach(both, pane => pane.HandleKey(Enter, false, false));
                    break;
                case < 50:
                    did = "backspace";
                    Array.ForEach(both, pane => pane.HandleKey(Backspace, false, false));
                    break;
                case < 58:
                    did = "paste";
                    Array.ForEach(both, pane => pane.ClipboardGet = () => "p\r\nq\r\nr");
                    Array.ForEach(both, pane => pane.Paste());
                    break;
                case < 66:
                    did = "three carets";
                    Array.ForEach(both, pane => pane.AddCaretBelow());
                    Array.ForEach(both, pane => pane.AddCaretBelow());
                    Array.ForEach(both, pane => pane.OnChar('y'));
                    break;
                case < 81:
                    did = $"tick {conflict} {theirs}";
                    Assert.True(panes.ToggleTickAsync(conflict, theirs).IsCompletedSuccessfully);
                    model.ToggleTick(conflict, theirs);
                    break;
                case < 85:
                    did = $"tick all {theirs}";
                    Assert.True(panes.ToggleAllAsync(theirs).IsCompletedSuccessfully);
                    model.ToggleAll(theirs);
                    break;
                default:
                    did = kind < 94 ? "undo" : "redo";
                    Action<CodeDisplay> replay = kind < 94 ? pane => pane.Undo() : pane => pane.Redo();
                    replay(panes.ResultPane);
                    int repeats = 0;
                    do replay(model.Result);
                    while (++repeats < panes.ConflictCount && model.Result.Code != panes.ResultPane.Code);
                    break;
            }

            string at = $"seed {seed}, step {step}, {did} at {line}:{column}";
            var lines = ResultLines(panes);
            Assert.True(model.ResultText == panes.ResultText, $"{at}: result text");
            Assert.True(model.Choices.SequenceEqual(panes.Choices), $"{at}: choices");
            Assert.True(lines.SequenceEqual(panes.TrackerForTest!.ShadowForTest), $"{at}: shadow");
            var shown = lines[^1].Length == 0 ? lines[..^1] : lines;
            Assert.True(string.Concat(shown.Select(text => text + document.LineEnding)) == panes.ResultText, $"{at}: lines");
        }
    }

    [Fact]
    public async Task Tick_all_over_an_empty_side_changes_only_the_choice()
    {
        var panes = MergePanesTests.Panes();
        panes.Choose(0, ConflictChoice.Ours);
        panes.Choose(1, ConflictChoice.Theirs);
        string before = panes.ResultText;
        int choicesChanged = 0;
        int edits = 0;
        panes.ChoicesChanged += (_, _) => choicesChanged++;
        panes.ResultPane.EditApplied += _ => edits++;

        await panes.ToggleAllAsync(theirs: false);

        Assert.Equal(ConflictChoice.TheirsThenOurs, panes.Choices[1]);
        Assert.Equal(before, panes.ResultText);
        Assert.Equal((1, 0), (choicesChanged, edits));
    }

    // Ticking ours empties the first conflict; with the common line below it deleted, the second one, unresolved, empty
    // or with lines of its own, starts on the same line.
    [Theory]
    [InlineData(false, false)]
    [InlineData(true, true)]
    [InlineData(true, false)]
    public async Task Tick_all_keeps_an_empty_conflict_apart_from_the_one_below(bool tickBelow, bool belowIsEmpty)
    {
        static ConflictRegion Common(string line) => new(ConflictRegionKind.Common, [line], [line], [line]);
        var document = new ConflictDocument(
            "file.txt",
            [
                Common("a"),
                new(ConflictRegionKind.Conflict, [], ["base 0"], ["theirs 0"]),
                Common("c"),
                new(ConflictRegionKind.Conflict, belowIsEmpty ? [] : ["ours 1"], ["base 1"], ["theirs 1"]),
                Common("e"),
            ],
            "\n"
        );
        var panes = MergePanesTests.Panes(document);
        var model = new LegacyMergeModel(document);
        for (int conflict = 0; conflict < (tickBelow ? 2 : 1); conflict++)
        {
            await panes.ToggleTickAsync(conflict, theirs: false);
            model.ToggleTick(conflict, theirs: false);
        }
        panes.ResultPane.ReplaceLines(1, 1, []);
        model.Result.ReplaceLines(1, 1, []);
        Assert.Equal([(1, 0), (1, belowIsEmpty ? 0 : 1)], panes.TrackerForTest!.ConflictLines);

        await panes.ToggleAllAsync(theirs: true);
        model.ToggleAll(theirs: true);

        ConflictChoice below = tickBelow ? ConflictChoice.OursThenTheirs : ConflictChoice.Theirs;
        Assert.Equal([ConflictChoice.OursThenTheirs, below], panes.Choices);
        Assert.Equal(model.Choices, panes.Choices);
        Assert.Equal(model.ConflictLines, panes.TrackerForTest.ConflictLines);
        Assert.Equal(model.ResultText, panes.ResultText);
    }

    // Ticking ours empties the first conflict; with the common line below it deleted, it starts on the line of the second,
    // unresolved one. A tick of the second writes over its own marker on that shared line.
    [Fact]
    public async Task Ticking_a_conflict_below_an_empty_one_keeps_its_lines()
    {
        static ConflictRegion Common(string line) => new(ConflictRegionKind.Common, [line], [line], [line]);
        var document = new ConflictDocument(
            "file.txt",
            [
                Common("a"),
                new(ConflictRegionKind.Conflict, [], ["base 0"], ["theirs 0"]),
                Common("c"),
                new(ConflictRegionKind.Conflict, ["ours 1"], ["base 1"], ["theirs 1", "theirs 1 more"]),
                Common("e"),
            ],
            "\n"
        );
        var panes = MergePanesTests.Panes(document);
        var model = new LegacyMergeModel(document);
        await panes.ToggleTickAsync(0, theirs: false);
        model.ToggleTick(0, theirs: false);
        panes.ResultPane.ReplaceLines(1, 1, []);
        model.Result.ReplaceLines(1, 1, []);
        Assert.Equal([(1, 0), (1, 1)], panes.TrackerForTest!.ConflictLines);

        await panes.ToggleTickAsync(1, theirs: true);
        model.ToggleTick(1, theirs: true);

        Assert.Equal([(1, 0), (1, 2)], panes.TrackerForTest.ConflictLines);
        Assert.Equal([ConflictChoice.Ours, ConflictChoice.Theirs], panes.Choices);
        Assert.Equal(model.ConflictLines, panes.TrackerForTest.ConflictLines);
        Assert.Equal(model.Choices, panes.Choices);

        await panes.ToggleTickAsync(0, theirs: true);
        model.ToggleTick(0, theirs: true);

        Assert.Equal([(1, 1), (2, 2)], panes.TrackerForTest.ConflictLines);
        Assert.Equal([ConflictChoice.OursThenTheirs, ConflictChoice.Theirs], panes.Choices);
        Assert.Equal(["a", "theirs 0", "theirs 1", "theirs 1 more", "e"], ResultLines(panes));
        Assert.Equal(model.ConflictLines, panes.TrackerForTest.ConflictLines);
        Assert.Equal(model.Choices, panes.Choices);
        Assert.Equal(model.ResultText, panes.ResultText);
    }

    // The tick restores a line the edit removed: the change narrows to an insertion on the line both conflicts start at,
    // which the empty one would take if the tracker did not know which conflict the tick rewrites.
    [Fact]
    public async Task Ticking_a_custom_conflict_below_an_empty_one_keeps_its_lines()
    {
        static ConflictRegion Common(string line) => new(ConflictRegionKind.Common, [line], [line], [line]);
        var document = new ConflictDocument(
            "file.txt",
            [
                Common("a"),
                new(ConflictRegionKind.Conflict, [], ["base 0"], ["theirs 0"]),
                Common("c"),
                new(ConflictRegionKind.Conflict, ["ours 1"], ["base 1"], ["theirs 1", "theirs 1 more"]),
                Common("e"),
            ],
            "\n"
        );
        var panes = MergePanesTests.Panes(document);
        var model = new LegacyMergeModel(document);
        await panes.ToggleTickAsync(0, theirs: false);
        model.ToggleTick(0, theirs: false);
        panes.ResultPane.ReplaceLines(1, 1, []);
        model.Result.ReplaceLines(1, 1, []);
        await panes.ToggleTickAsync(1, theirs: true);
        model.ToggleTick(1, theirs: true);
        panes.ResultPane.ReplaceLines(1, 1, []);
        model.Result.ReplaceLines(1, 1, []);
        Assert.Equal([(1, 0), (1, 1)], panes.TrackerForTest!.ConflictLines);
        Assert.Equal([ConflictChoice.Ours, ConflictChoice.Custom], panes.Choices);

        await panes.ToggleTickAsync(1, theirs: true);
        model.ToggleTick(1, theirs: true);

        Assert.Equal([(1, 0), (1, 2)], panes.TrackerForTest.ConflictLines);
        Assert.Equal([ConflictChoice.Ours, ConflictChoice.Theirs], panes.Choices);
        Assert.Equal(["a", "theirs 1", "theirs 1 more", "e"], ResultLines(panes));
        Assert.Equal(model.ConflictLines, panes.TrackerForTest.ConflictLines);
        Assert.Equal(model.Choices, panes.Choices);

        await panes.ToggleTickAsync(0, theirs: true);
        model.ToggleTick(0, theirs: true);

        Assert.Equal([(1, 1), (2, 2)], panes.TrackerForTest.ConflictLines);
        Assert.Equal([ConflictChoice.OursThenTheirs, ConflictChoice.Theirs], panes.Choices);
        Assert.Equal(model.ConflictLines, panes.TrackerForTest.ConflictLines);
        Assert.Equal(model.Choices, panes.Choices);
        Assert.Equal(model.ResultText, panes.ResultText);
    }

    [Fact]
    public async Task Tick_all_is_one_edit()
    {
        var panes = MergePanesTests.Panes(MergeScaleFixture.Build(30_000, 300));
        string before = panes.ResultText;
        panes.ResultPane.Find("resolved");
        var timings = new CodePassTimings();
        panes.ResultPane.PassTimingsForTest = timings;
        List<int> units = [];
        int resultChanged = 0;
        int choicesChanged = 0;
        panes.ResultPane.EditApplied += changes => units.Add(changes.Count);
        panes.ResultChanged += (_, _) => resultChanged++;
        panes.ChoicesChanged += (_, _) => choicesChanged++;

        await panes.ToggleAllAsync(theirs: true);

        Assert.Equal([300], units);
        Assert.Equal((1, 1), (resultChanged, choicesChanged));
        Assert.All(panes.Choices, choice => Assert.Equal(ConflictChoice.Theirs, choice));
        foreach (string pass in (string[])["SearchMatches", "MaxCols", "HostLayout"])
            Assert.True(timings.Passes.TryGetValue(pass, out var stats) && stats.Calls == 1, $"{pass} ran {stats.Calls} times");

        panes.ResultPane.Undo();

        Assert.Equal(before, panes.ResultText);
        Assert.Equal(2, resultChanged);
        Assert.False(panes.ResultPane.CanUndo);
        Assert.Equal(300, panes.UnresolvedCount);
    }

    [Fact]
    public async Task Tick_all_visits_lines_linearly()
    {
        List<double> perConflict = [];
        foreach (int conflicts in (int[])[300, 1_000, 3_000])
        {
            var panes = MergePanesTests.Panes(MergeScaleFixture.Build(conflicts * 10, conflicts));
            var timings = new CodePassTimings();
            panes.ResultPane.PassTimingsForTest = timings;
            int builds = panes.TrackerForTest!.ResolutionBuildsForTest;

            await panes.ToggleAllAsync(theirs: true);

            builds = panes.TrackerForTest.ResolutionBuildsForTest - builds;
            Assert.InRange(builds, 1, 2);
            perConflict.Add((timings.Passes.Values.Sum(pass => pass.LinesVisited) + builds) / (double)conflicts);
        }

        Assert.InRange(perConflict.Max() / perConflict.Min(), 1, 1.5);
    }

    [Fact]
    public void Typing_reads_no_whole_text()
    {
        var panes = MergePanesTests.Panes(MergeScaleFixture.Build(30_000, 300));
        panes.ResultPane.SetCaretForTest(15_000, 0);
        Assert.False(panes.HasEdits);

        for (int i = 0; i < 100; i++)
            panes.ResultPane.OnChar('x');

        Assert.StartsWith(new string('x', 100), panes.ResultPane.TextDocument.GetLine(15_000), StringComparison.Ordinal);
        Assert.Equal(0, panes.ResultPane.TextDocument.WholeTextJoinsForTest);
        Assert.True(panes.HasEdits);
        Assert.Equal(0, panes.ResultPane.TextDocument.WholeTextJoinsForTest);
    }

    [Fact]
    public void A_final_empty_line_is_no_edit()
    {
        var panes = MergePanesTests.Panes();
        var pane = panes.ResultPane;

        pane.ReplaceLines(pane.TextDocument.LineCount, 0, [""]);
        Assert.False(panes.HasEdits);

        pane.ReplaceLines(pane.TextDocument.LineCount, 0, [""]);
        Assert.True(panes.HasEdits);
    }

    // The first scroll lands on the first conflict, which every state has on the same line; the undo's lands far below
    // conflicts whose ranges the same undo moves.
    [Fact]
    public async Task A_scroll_during_an_edit_syncs_to_the_new_ranges()
    {
        var panes = MergePanesTests.Panes(MergeScaleFixture.Build(3_000, 300));
        panes.ResultPane.SetCaretForTest(2_000, 0);
        panes.ResultPane.VerticalScrollOffset = int.MaxValue;

        await panes.ToggleAllAsync(theirs: true);
        Assert.Equal(panes.TrackerForTest!.ConflictLines[0].Start, TopLine(panes.ResultPane));
        Assert.Equal(TheirsLineBeside(panes, TopLine(panes.ResultPane)), TopLine(panes.TheirsPane));

        panes.ResultPane.Undo();
        Assert.InRange(TopLine(panes.ResultPane), 1_900, 2_000);
        Assert.Equal(TheirsLineBeside(panes, TopLine(panes.ResultPane)), TopLine(panes.TheirsPane));
    }

    private static int TopLine(CodeDisplay pane) => pane.VerticalScrollOffset / pane.DebugRowHeight();

    private static int TheirsLineBeside(MergePanes panes, int line)
    {
        var result = panes.TrackerForTest!.ConflictLines;
        int conflict = Enumerable.Range(0, result.Count).Last(c => result[c].Start <= line);
        int offset = line - result[conflict].Start;
        var theirs = panes.TheirsLines[conflict];
        return offset < result[conflict].Count
            ? theirs.Start + Math.Min(offset, theirs.Count - 1)
            : theirs.Start + theirs.Count + offset - result[conflict].Count;
    }
}
