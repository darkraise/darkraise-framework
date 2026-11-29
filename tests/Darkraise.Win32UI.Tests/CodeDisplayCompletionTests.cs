namespace Darkraise.Win32UI.Tests;

using System.Linq;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Controls.CodeHighlighting;
using Darkraise.Win32UI.Theming;

/// <summary>
/// Document-word autocomplete (Ctrl+Space): gather distinct identifiers from the document matching the typed
/// prefix, navigate the list, accept (replacing the prefix), and dismiss. The popup render is verified by
/// inspection; logic is driven via the public/debug API.
/// </summary>
[Collection("ThemeManager")]
public class CodeDisplayCompletionTests
{
    private const int Down = 0x28,
        End = 0x23,
        Left = 0x25,
        Esc = 0x1B;

    public CodeDisplayCompletionTests() => ThemeManager.Initialize(AppTheme.Dark, AccentPreset.Blue, SurfacePalette.Neutral);

    private static CodeDisplay Editor(string code) =>
        new()
        {
            Code = code,
            Width = 600,
            Height = 400,
            ReadOnly = false,
        };

    private static CodeDisplay AtLineEnd(string code, int line)
    {
        var cd = Editor(code);
        for (int i = 0; i < line; i++)
            cd.HandleKey(Down, false, false);
        cd.HandleKey(End, false, false);
        return cd;
    }

    [Fact]
    public void Trigger_GathersMatchingWords()
    {
        var cd = AtLineEnd("foobar\nfo", 1); // caret after "fo"
        cd.TriggerCompletion();
        Assert.True(cd.IsCompletionActive);
        Assert.Contains("foobar", cd.DebugCompletionItems());
    }

    [Fact]
    public void UndoAndRedo_CloseAnOpenList()
    {
        var cd = AtLineEnd("foobar\n", 1);
        cd.TypeForTest('f');
        cd.TypeForTest('o');
        cd.TriggerCompletion();
        Assert.True(cd.IsCompletionActive);
        cd.Undo();
        Assert.False(cd.IsCompletionActive);

        cd.TriggerCompletion();
        Assert.True(cd.IsCompletionActive);
        cd.Redo();
        Assert.False(cd.IsCompletionActive);
    }

    [Fact]
    public void Trigger_NoMatch_NotActive()
    {
        var cd = AtLineEnd("xyz\nab", 1); // nothing longer than "ab" starts with "ab"
        cd.TriggerCompletion();
        Assert.False(cd.IsCompletionActive);
    }

    [Fact]
    public void Accept_ReplacesPrefix()
    {
        var cd = AtLineEnd("foobar\nfo", 1);
        cd.TriggerCompletion();
        cd.AcceptCompletion();
        Assert.Equal("foobar\nfoobar", cd.Code);
        Assert.False(cd.IsCompletionActive);
    }

    [Fact]
    public void Down_MovesSelection()
    {
        var cd = AtLineEnd("albatross\nalpha\nal", 2);
        cd.TriggerCompletion(); // items: albatross, alpha (sorted)
        Assert.Equal(0, cd.DebugCompletionIndex);
        cd.HandleKey(Down, false, false); // intercepted by completion
        Assert.Equal(1, cd.DebugCompletionIndex);
    }

    [Fact]
    public void Esc_Dismisses()
    {
        var cd = AtLineEnd("foobar\nfo", 1);
        cd.TriggerCompletion();
        cd.HandleKey(Esc, false, false);
        Assert.False(cd.IsCompletionActive);
    }

    [Fact]
    public void CaretBeforePrefix_Dismisses()
    {
        var cd = AtLineEnd("foobar\nx fo", 1); // prefix "fo" starts at column 2
        cd.TriggerCompletion();
        Assert.True(cd.IsCompletionActive);
        cd.HandleKey(Left, false, false); // col 3 → still in prefix
        cd.HandleKey(Left, false, false); // col 2 → empty prefix
        cd.HandleKey(Left, false, false); // col 1 → before the word → dismiss
        Assert.False(cd.IsCompletionActive);
    }

    [Fact]
    public void TypingExtendsPrefix_KeepsActive()
    {
        var cd = AtLineEnd("apple\napricot\nap", 2);
        cd.TriggerCompletion(); // prefix "ap" → apple, apricot
        Assert.Equal(2, cd.DebugCompletionItems().Count);
        cd.OnChar('p'); // "app" → only "apple"
        Assert.True(cd.IsCompletionActive);
        Assert.Equal(["apple"], cd.DebugCompletionItems().ToArray());
    }

    [Fact]
    public void Trigger_ReadOnly_NoOp()
    {
        var cd = new CodeDisplay
        {
            Code = "foobar\nfo",
            Width = 400,
            Height = 200,
        }; // ReadOnly defaults true
        cd.TriggerCompletion();
        Assert.False(cd.IsCompletionActive);
    }
}
