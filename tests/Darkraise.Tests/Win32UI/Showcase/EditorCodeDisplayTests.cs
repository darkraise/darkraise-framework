namespace Darkraise.Tests.Win32UI.Showcase;

using Darkraise.Win32UI.Theming;
using Darkraise.Win32UIShowcase.CodeEditor;
using Darkraise.Win32UIShowcase.CodeEditor.Providers;

/// <summary>
/// The app-local auto-trigger subclass (spec §5.2: typing <c>e.Ke</c> opens completion).
/// Drives the REAL typed-character path (OnChar) HWND-free; the popup session itself is
/// the stock CodeDisplay built-in.
/// </summary>
[Collection("ThemeManager")]
public class EditorCodeDisplayTests
{
    private const int VkEnd = 0x23;

    public EditorCodeDisplayTests() => ThemeManager.Initialize(AppTheme.Dark, AccentPreset.Blue, SurfacePalette.Neutral);

    private static EditorCodeDisplay Editor(string code)
    {
        var editor = new EditorCodeDisplay
        {
            Code = code,
            ReadOnly = false,
            Width = 600,
            Height = 400,
        };
        editor.ClearCompletionProviders();
        editor.AddCompletionProvider(new KeyEventArgsCompletionProvider());
        return editor;
    }

    [Fact]
    public void TypingAMemberAccessOnE_OpensTheCompletionList()
    {
        var editor = Editor("var x = e");
        editor.HandleKey(VkEnd, ctrl: false, shift: false);

        editor.OnChar('.');
        Assert.False(editor.IsCompletionActive); // the dot alone must not open it

        editor.OnChar('K');

        Assert.True(editor.IsCompletionActive);
        Assert.Equal(["Key", "KeyChar", "KeyCode", "KeyData", "KeyValue"], editor.DebugCompletionItems());
    }

    [Fact]
    public void TypingAnOrdinaryIdentifier_DoesNotOpenTheList()
    {
        var editor = Editor("var x = e");
        editor.HandleKey(VkEnd, ctrl: false, shift: false);

        editor.OnChar('K'); // "var x = eK" — no dot before the word

        Assert.False(editor.IsCompletionActive);
    }

    [Fact]
    public void TypingAfterTheWrongReceiver_DoesNotOpenTheList()
    {
        var editor = Editor("var x = evt.");
        editor.HandleKey(VkEnd, ctrl: false, shift: false);

        editor.OnChar('K'); // member access, but the provider gates on receiver 'e'

        Assert.False(editor.IsCompletionActive);
    }

    [Fact]
    public void ReadOnlyEditors_NeverAutoTrigger()
    {
        var editor = Editor("var x = e.");
        editor.ReadOnly = true;
        editor.HandleKey(VkEnd, ctrl: false, shift: false);

        editor.OnChar('K');

        Assert.False(editor.IsCompletionActive);
    }
}
