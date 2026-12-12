using Darkraise.Win32UI.Controls;

namespace Darkraise.Win32UI.Tests;

public class CodeDocumentTests
{
    private const int Lines = 30_000;

    private static readonly string LargeText = string.Join('\n', Enumerable.Range(0, Lines).Select(i => $"line {i}"));

    public sealed record Edit(int StartLine, int StartCol, int EndLine, int EndCol, string Text, int OldLines, int NewLines);

    public static TheoryData<string, bool, Edit[]> EditSequences =>
        new()
        {
            { "insert at line start", false, [new(0, 0, 0, 0, "x", 1, 1), new(15_000, 0, 15_000, 0, "y", 1, 1)] },
            { "insert at line end", false, [new(7, 6, 7, 6, "x", 1, 1), new(Lines - 1, 99, Lines - 1, 99, "y", 1, 1)] },
            { "insert lines", false, [new(100, 2, 100, 2, "a\nb\nc", 1, 3), new(101, 1, 101, 1, "z", 1, 1)] },
            { "delete across three lines", false, [new(20_000, 3, 20_002, 4, "", 3, 1)] },
            { "replace the whole range", false, [new(0, 0, Lines - 1, 99, "new\ntext", Lines, 2)] },
            { "carriage returns in the inserted text", false, [new(5, 1, 5, 1, "a\r\nb\rc\r\n", 1, 4)] },
            { "an empty document", true, [new(0, 0, 0, 0, "a\nb", 1, 2), new(0, 0, 1, 1, "", 2, 1)] },
        };

    [Theory]
    [MemberData(nameof(EditSequences))]
    public void Edits_join_nothing_until_the_text_is_read(string name, bool empty, Edit[] edits)
    {
        Assert.NotEmpty(name);
        var document = new CodeDocument { Text = empty ? "" : LargeText };
        var expected = (empty ? "" : LargeText).Split('\n').ToList();
        List<TextChange> changes = [];
        document.Changed += changes.Add;

        foreach (var edit in edits)
        {
            document.ReplaceRange(edit.StartLine, edit.StartCol, edit.EndLine, edit.EndCol, edit.Text);
            Splice(expected, edit);
        }

        Assert.Equal(0, document.WholeTextJoinsForTest);
        Assert.Equal(edits.Select(edit => new TextChange(edit.StartLine, edit.OldLines, edit.NewLines, false)), changes);

        string text = document.Text;
        Assert.Same(text, document.Text);
        Assert.Equal(1, document.WholeTextJoinsForTest);
        Assert.Equal(expected, Enumerable.Range(0, document.LineCount).Select(document.GetLine));
        Assert.Equal(string.Join('\n', expected), text);
    }

    [Fact]
    public void Setting_the_text_replaces_a_stale_text()
    {
        var document = new CodeDocument { Text = "a\nb" };
        document.ReplaceRange(0, 0, 0, 0, "x");

        document.SetText("c\r\nd");

        Assert.Equal("c\nd", document.Text);
        Assert.Equal(0, document.WholeTextJoinsForTest);
    }

    private static void Splice(List<string> lines, Edit edit)
    {
        string prefix = lines[edit.StartLine][..Math.Min(edit.StartCol, lines[edit.StartLine].Length)];
        string suffix = lines[edit.EndLine][Math.Min(edit.EndCol, lines[edit.EndLine].Length)..];
        string inserted = edit.Text.Replace("\r\n", "\n").Replace('\r', '\n');
        lines.RemoveRange(edit.StartLine, edit.EndLine - edit.StartLine + 1);
        lines.InsertRange(edit.StartLine, (prefix + inserted + suffix).Split('\n'));
    }
}
