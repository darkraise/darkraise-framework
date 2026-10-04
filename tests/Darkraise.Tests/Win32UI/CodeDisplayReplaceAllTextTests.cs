namespace Darkraise.Tests.Win32UI;

using System.Collections.Generic;
using System.Linq;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Controls.CodeHighlighting;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Theming;

/// <summary>A host refreshing a document from disk: one undo step, the caret and the view kept.</summary>
[Collection("ThemeManager")]
public class CodeDisplayReplaceAllTextTests
{
    private const int End = 0x23;

    public CodeDisplayReplaceAllTextTests() => ThemeManager.Initialize(AppTheme.Dark, AccentPreset.Blue, SurfacePalette.Neutral);

    private static CodeDisplay Editor(string code) =>
        new()
        {
            Code = code,
            Language = CodeLanguage.CSharp,
            Width = 600,
            Height = 200,
            ReadOnly = false,
        };

    private static string Lines(int count, string word) =>
        string.Join("\n", Enumerable.Range(0, count).Select(i => $"{word} {i}"));

    private static void Render(CodeDisplay cd) =>
        VisualTreeRenderer.Render(cd, new RecordingDrawingContext(), cd.Width, cd.Height);

    private const int Down = 0x28;
    private const int F2 = 0x71;

    private static CodeDisplay WithCompletion()
    {
        var cd = Editor("foobar\nfo");
        cd.HandleKey(Down, false, false);
        cd.HandleKey(End, false, false);
        cd.TriggerCompletion();
        Assert.True(cd.IsCompletionActive);
        return cd;
    }

    [Fact]
    public void ReplaceAllText_EndsCompletion()
    {
        var cd = WithCompletion();
        cd.ReplaceAllText("different text\n");
        Assert.False(cd.IsCompletionActive);
    }

    [Fact]
    public void ReplaceAllText_WithTheSameText_KeepsCompletion()
    {
        var cd = WithCompletion();
        cd.ReplaceAllText("foobar\nfo");
        Assert.True(cd.IsCompletionActive);
    }

    [Fact]
    public void ReplaceAllText_EndsRename()
    {
        var cd = Editor("foo = 1");
        cd.HandleKey(F2, false, false);
        Assert.True(cd.DebugRenameActive);
        cd.ReplaceAllText("bar = 2\n");
        Assert.False(cd.DebugRenameActive);
    }

    [Fact]
    public void ReplaceAllText_EndsSnippet()
    {
        var cd = Editor("");
        cd.InsertSnippet("for ($1) {\n    $0\n}");
        Assert.True(cd.DebugSnippetActive);
        cd.ReplaceAllText("different text\n");
        Assert.False(cd.DebugSnippetActive);
    }

    [Fact]
    public void ReplaceAllText_DropsSecondaryCarets()
    {
        var cd = Editor("one\ntwo\nthree");
        cd.AddCaretBelow();
        Assert.Equal(2, cd.CaretCount);
        cd.ReplaceAllText("uno\ndos\ntres");
        Assert.Equal(1, cd.CaretCount);
    }

    [Fact]
    public void ReplaceAllText_IsOneUndoStep()
    {
        var cd = Editor("old text");
        Render(cd);
        cd.ReplaceAllText("new text\nsecond line");
        Assert.Equal("new text\nsecond line", cd.Code);
        Assert.True(cd.CanUndo);
        cd.Undo();
        Assert.Equal("old text", cd.Code);
        Assert.False(cd.CanUndo);
    }

    [Fact]
    public void ReplaceAllText_KeepsTheHistoryBeforeIt()
    {
        var cd = Editor("abc");
        Render(cd);
        cd.HandleKey(End, false, false);
        cd.OnChar('d');
        cd.ReplaceAllText("xyz");
        cd.Undo();
        Assert.Equal("abcd", cd.Code);
        Assert.True(cd.CanUndo);
    }

    [Fact]
    public void ReplaceAllText_KeepsTheScrollOffsetAndTheCaret()
    {
        var cd = Editor(Lines(200, "old"));
        Render(cd);
        cd.GoToLine(120);
        Render(cd);
        int scrolled = cd.VerticalScrollOffset;
        Assert.True(scrolled > 0);
        cd.ReplaceAllText(Lines(200, "new"));
        Render(cd);
        Assert.Equal(scrolled, cd.VerticalScrollOffset);
        Assert.Equal(119, cd.CaretLine);
    }

    [Fact]
    public void ReplaceAllText_WorksOnAReadOnlyEditor()
    {
        var cd = Editor("old");
        cd.ReadOnly = true;
        cd.ReplaceAllText("new");
        Assert.Equal("new", cd.Code);
        Assert.True(cd.CanUndo);
    }

    [Fact]
    public void ReplaceAllText_WithTheSameText_AddsNoUndoStep()
    {
        var cd = Editor("same\nlines");
        cd.ReplaceAllText("same\r\nlines");
        Assert.False(cd.CanUndo);
    }

    [Fact]
    public void SettingCode_StillStartsTheHistoryOver()
    {
        var cd = Editor("old");
        cd.ReplaceAllText("new");
        cd.Code = "fresh";
        Assert.False(cd.CanUndo);
    }
}
