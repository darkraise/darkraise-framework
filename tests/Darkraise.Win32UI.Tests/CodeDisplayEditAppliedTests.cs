using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Controls.Editing;
using Darkraise.Win32UI.Theming;

namespace Darkraise.Win32UI.Tests;

[Collection("ThemeManager")]
public class CodeDisplayEditAppliedTests
{
    private const int Enter = 0x0D;
    private const int Left = 0x25;
    private const int Right = 0x27;

    public CodeDisplayEditAppliedTests() => ThemeManager.Initialize(AppTheme.Dark, AccentPreset.Blue, SurfacePalette.Neutral);

    private static CodeDisplay Editor(string code) =>
        new()
        {
            Code = code,
            Width = 600,
            Height = 400,
            ReadOnly = false,
        };

    private static void TypeAtThreeCarets(CodeDisplay editor)
    {
        editor.AddCaretBelow();
        editor.AddCaretBelow();
        Assert.Equal(3, editor.CaretCount);
        editor.OnChar('x');
    }

    [Theory]
    [InlineData("type", 1)]
    [InlineData("paste", 1)]
    [InlineData("replace lines", 1)]
    [InlineData("type at three carets", 3)]
    [InlineData("undo three carets", 3)]
    [InlineData("redo three carets", 3)]
    [InlineData("set the code", 1)]
    public void One_event_per_undo_unit(string edit, int changeCount)
    {
        var editor = Editor("one\ntwo\nthree\nfour\nfive");
        if (edit.EndsWith("do three carets", StringComparison.Ordinal))
            TypeAtThreeCarets(editor);
        if (edit == "redo three carets")
            editor.Undo();
        editor.ClipboardGet = () => "x\ny\nz";
        List<TextChange> changes = [];
        List<IReadOnlyList<TextChange>> units = [];
        int changesAtEvent = 0;
        editor.TextChanged += changes.Add;
        editor.EditApplied += unit =>
        {
            units.Add(unit);
            changesAtEvent = changes.Count;
        };

        switch (edit)
        {
            case "type":
                editor.OnChar('x');
                break;
            case "paste":
                editor.Paste();
                break;
            case "replace lines":
                editor.ReplaceLines(2, 1, ["a", "b"]);
                break;
            case "type at three carets":
                TypeAtThreeCarets(editor);
                break;
            case "undo three carets":
                editor.Undo();
                break;
            case "redo three carets":
                editor.Redo();
                break;
            case "set the code":
                editor.Code = "other";
                Assert.Equal([TextChange.Reset], changes);
                break;
        }

        Assert.Equal(changeCount, changes.Count);
        Assert.Equal(changes, Assert.Single(units));
        Assert.Equal(changes.Count, changesAtEvent);
    }

    [Fact]
    public void Changes_are_in_the_coordinates_before_each()
    {
        string[] before = [.. Enumerable.Range(0, 11).Select(i => i is 1 or 5 or 9 ? "mark" : $"line{i}")];
        var editor = Editor(string.Join('\n', before));
        editor.SetCaretForTest(1, 0);
        editor.SelectAllOccurrences();
        editor.HandleKey(Left, false, false);
        Assert.Equal([1, 5, 9], editor.DebugCaretPositions().Select(caret => caret.Line).Order());
        List<string[]> written = [];
        IReadOnlyList<TextChange> unit = [];
        editor.TextChanged += change =>
            written.Add([.. Enumerable.Range(change.StartLine, change.NewLineCount).Select(editor.TextDocument.GetLine)]);
        editor.EditApplied += changes => unit = changes;

        editor.HandleKey(Enter, false, false);

        Assert.Equal(3, unit.Count);
        var replayed = before.ToList();
        foreach (var (change, lines) in unit.Zip(written))
        {
            replayed.RemoveRange(change.StartLine, change.OldLineCount);
            replayed.InsertRange(change.StartLine, lines);
        }
        Assert.Equal(14, replayed.Count);
        Assert.Equal(editor.Code.Split('\n'), replayed);
    }

    [Theory]
    [InlineData("type")]
    [InlineData("undo")]
    [InlineData("type at three carets")]
    [InlineData("delete at three carets")]
    [InlineData("apply edits")]
    [InlineData("snippet")]
    public void The_caret_is_final_when_the_event_fires(string edit)
    {
        const int Backspace = 0x08;
        var editor = Editor("one\ntwo\nthree\nfour");
        if (edit == "undo")
        {
            editor.SetCaretForTest(1, 2);
            editor.OnChar('x');
            editor.SetCaretForTest(3, 0);
        }
        else if (edit == "snippet")
        {
            editor.InsertSnippet("$1 + $1");
        }
        else if (edit.EndsWith("three carets", StringComparison.Ordinal))
        {
            editor.HandleKey(Right, false, false);
            editor.AddCaretBelow();
            editor.AddCaretBelow();
        }
        List<(int, int)[]> atEvent = [];
        editor.EditApplied += _ => atEvent.Add([.. editor.DebugCaretPositions()]);
        (int, int)[] started = [.. editor.DebugCaretPositions()];

        switch (edit)
        {
            case "type" or "type at three carets" or "snippet":
                editor.OnChar('x');
                break;
            case "undo":
                editor.Undo();
                break;
            case "delete at three carets":
                editor.HandleKey(Backspace, false, false);
                break;
            case "apply edits":
                editor.ApplyEdits([
                    new CodeTextEdit
                    {
                        StartLine = 1,
                        StartColumn = 0,
                        NewText = "ab",
                    },
                    new CodeTextEdit
                    {
                        StartLine = 2,
                        StartColumn = 0,
                        NewText = "cd",
                    },
                ]);
                break;
        }

        (int, int)[] final = [.. editor.DebugCaretPositions()];
        Assert.NotEqual(started, final);
        Assert.Equal(final, Assert.Single(atEvent));
    }

    private static string[] Numbered(int count) => [.. Enumerable.Range(0, count).Select(i => $"line {i}")];

    [Fact]
    public void ReplaceLinesBatch_is_one_undo_step()
    {
        LineReplacement[] batch = [new(2, 1, ["a"]), new(10, 2, []), new(20, 0, ["b", "c"]), new(49, 1, ["z"])];
        string original = string.Join('\n', Numbered(50));
        var oneByOne = Editor(original);
        foreach (var item in batch.Reverse())
            oneByOne.ReplaceLines(item.Start, item.Count, item.Lines);
        var editor = Editor(original);
        List<IReadOnlyList<TextChange>> units = [];
        editor.EditApplied += units.Add;

        editor.ReplaceLinesBatch(batch);

        string replaced = editor.Code;
        Assert.Equal(oneByOne.Code, replaced);
        Assert.Equal(50, replaced.Split('\n').Length);
        var starts = Assert.Single(units).Select(change => change.StartLine).ToList();
        Assert.Equal([49, 20, 10, 2], starts);
        Assert.Equal((2, 0), (editor.CaretLine, editor.CaretColumn));

        editor.Undo();
        Assert.Equal(original, editor.Code);
        Assert.Equal(2, units.Count);
        Assert.False(editor.CanUndo);

        editor.Redo();
        Assert.Equal(replaced, editor.Code);
        Assert.Equal(3, units.Count);
    }

    [Theory]
    [InlineData("empty")]
    [InlineData("same text")]
    public void ReplaceLinesBatch_without_a_change_is_silent(string batch)
    {
        var editor = Editor("one\ntwo\nthree");
        editor.SetCaretForTest(2, 1);
        int events = 0;
        editor.TextChanged += _ => events++;
        editor.EditApplied += _ => events++;

        editor.ReplaceLinesBatch(batch == "empty" ? [] : [new(0, 1, ["one"]), new(1, 0, []), new(2, 1, ["three"])]);

        Assert.Equal(0, events);
        Assert.False(editor.CanUndo);
        Assert.Equal((2, 1), (editor.CaretLine, editor.CaretColumn));
    }

    [Theory]
    [InlineData(20, 1, 10, 1)]
    [InlineData(10, 3, 12, 1)]
    [InlineData(10, 1, 51, 0)]
    public void ReplaceLinesBatch_refuses_a_bad_list(int firstStart, int firstCount, int secondStart, int secondCount)
    {
        string original = string.Join('\n', Numbered(50));
        var editor = Editor(original);
        int changes = 0;
        editor.TextChanged += _ => changes++;

        Assert.Throws<ArgumentException>(() =>
            editor.ReplaceLinesBatch([new(firstStart, firstCount, ["a"]), new(secondStart, secondCount, ["b"])])
        );

        Assert.Equal(original, editor.Code);
        Assert.Equal(0, changes);
    }

    // The items are applied bottom-up, so a null list in the first item would otherwise fail after the last was applied.
    [Fact]
    public void ReplaceLinesBatch_refuses_a_null_list_before_changing_anything()
    {
        string original = string.Join('\n', Numbered(50));
        var editor = Editor(original);
        int changes = 0;
        editor.TextChanged += _ => changes++;

        Assert.ThrowsAny<ArgumentException>(() => editor.ReplaceLinesBatch([new(0, 1, null!), new(5, 1, ["x"])]));

        Assert.Equal(original, editor.Code);
        Assert.Equal(0, changes);
        editor.ReplaceLines(1, 1, ["y"]);
        Assert.True(editor.CanUndo);
        editor.Undo();
        Assert.Equal(original, editor.Code);
    }

    [Theory]
    [InlineData("batch")]
    [InlineData("enter at three carets")]
    public void Whole_passes_run_once_per_unit(string edit)
    {
        var editor = new CodeDisplay { Code = string.Join('\n', Numbered(900)), ReadOnly = false };
        editor.Find("line 1");
        editor.SetCaretForTest(0, 2);
        if (edit == "enter at three carets")
        {
            editor.AddCaretBelow();
            editor.AddCaretBelow();
        }
        var timings = new CodePassTimings();
        editor.PassTimingsForTest = timings;

        if (edit == "batch")
            editor.ReplaceLinesBatch([
                .. Enumerable.Range(0, 300).Select(i => new LineReplacement(i * 3, 1, ["line 1", "added"])),
            ]);
        else
            editor.HandleKey(Enter, false, false);

        Assert.Equal(edit == "batch" ? 1200 : 903, editor.TextDocument.LineCount);
        Assert.Equal(1, timings.Passes["SearchMatches"].Calls);
        Assert.Equal(1, timings.Passes["MaxCols"].Calls);
        Assert.Equal(1, timings.Passes["HostLayout"].Calls);
    }

    [Fact]
    public void Deferred_passes_run_before_the_caret_is_placed_typing()
    {
        var editor = Editor("short\n" + new string('w', 200));
        editor.Width = 300;
        editor.SetCaretForTest(1, 200);

        editor.OnChar('x');

        int afterTyping = editor.HorizontalScrollOffset;
        Assert.True(afterTyping > 0);
        editor.SetCaretForTest(1, 201);
        Assert.Equal(editor.HorizontalScrollOffset, afterTyping);
    }

    [Fact]
    public void Deferred_passes_run_before_the_caret_is_placed_undo()
    {
        var editor = Editor("foo\nfoo\nx\nfoo\nfoo");
        editor.Find("foo");
        editor.SetCaretForTest(3, 0);
        editor.ReplaceLines(0, 0, ["foo"]);

        editor.Undo();

        Assert.Equal((3, 0), (editor.CaretLine, editor.CaretColumn));
        Assert.Equal(2, editor.CurrentMatchIndex);
    }
}
