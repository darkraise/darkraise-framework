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
}
