namespace Darkraise.Win32UI.Tests;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Controls.CodeHighlighting;
using Darkraise.Win32UI.Controls.Completion;
using Darkraise.Win32UI.Theming;

/// <summary>Snippet sessions: insertion, tab-stop navigation, placeholder selection, and linked mirror editing.</summary>
[Collection("ThemeManager")]
public class CodeDisplaySnippetTests
{
    private const int Tab = 0x09,
        Enter = 0x0D,
        Esc = 0x1B,
        Backspace = 0x08,
        VkZ = 0x5A;

    public CodeDisplaySnippetTests() => ThemeManager.Initialize(AppTheme.Dark, AccentPreset.Blue, SurfacePalette.Neutral);

    private static CodeDisplay Editor(string code = "") =>
        new()
        {
            Code = code,
            Language = CodeLanguage.CSharp,
            Width = 600,
            Height = 400,
            ReadOnly = false,
        };

    private static void Type(CodeDisplay cd, string s)
    {
        foreach (char c in s)
            cd.OnChar(c);
    }

    [Fact]
    public void Insert_RendersBodyAndStartsSession()
    {
        var cd = Editor();
        cd.InsertSnippet("for ($1) {\n    $0\n}");
        Assert.Equal("for () {\n    \n}", cd.Code);
        Assert.True(cd.DebugSnippetActive);
        Assert.Equal(2, cd.DebugSnippetStopCount);
        Assert.Equal(1, cd.DebugSnippetCurrentStop); // caret sits at $1 first
        Assert.Equal((0, 5), (cd.CaretLine, cd.CaretColumn));
    }

    [Fact]
    public void PlainBody_InsertsWithoutSession()
    {
        var cd = Editor();
        cd.InsertSnippet("Console.WriteLine();");
        Assert.Equal("Console.WriteLine();", cd.Code);
        Assert.False(cd.DebugSnippetActive);
    }

    [Fact]
    public void PlaceholderDefault_IsSelected()
    {
        var cd = Editor();
        cd.InsertSnippet("var ${1:name} = 0;");
        Assert.Equal("var name = 0;", cd.Code);
        Assert.True(cd.HasSelection);
        Assert.Equal("name", cd.SelectedText);
    }

    [Fact]
    public void TypingAtStop_ReplacesPlaceholder()
    {
        var cd = Editor();
        cd.InsertSnippet("var ${1:name} = 0;");
        Type(cd, "total");
        Assert.Equal("var total = 0;", cd.Code);
    }

    [Fact]
    public void Tab_MovesToNextStopAndEndsAtExit()
    {
        var cd = Editor();
        cd.InsertSnippet("for ($1) {\n    $0\n}");
        Type(cd, "i < n");
        Assert.Equal("for (i < n) {\n    \n}", cd.Code);
        cd.HandleKey(Tab, false, false); // → $0 (final) ends the session
        Assert.False(cd.DebugSnippetActive);
        Assert.Equal((1, 4), (cd.CaretLine, cd.CaretColumn));
    }

    [Fact]
    public void ShiftTab_MovesToPreviousStop()
    {
        var cd = Editor();
        cd.InsertSnippet("$1 $2 $0");
        cd.HandleKey(Tab, false, false); // → $2
        Assert.Equal(2, cd.DebugSnippetCurrentStop);
        cd.HandleKey(Tab, ctrl: false, shift: true); // Shift+Tab → $1
        Assert.Equal(1, cd.DebugSnippetCurrentStop);
    }

    [Fact]
    public void MirroredPlaceholders_EditTogether()
    {
        var cd = Editor();
        cd.InsertSnippet("$1 = $1;");
        Assert.Equal(" = ;", cd.Code);
        Type(cd, "x");
        Assert.Equal("x = x;", cd.Code);
        Type(cd, "y");
        Assert.Equal("xy = xy;", cd.Code);
    }

    [Fact]
    public void BackspaceAtStop_IsMirrored()
    {
        var cd = Editor();
        cd.InsertSnippet("$1=$1");
        Type(cd, "ab");
        Assert.Equal("ab=ab", cd.Code);
        cd.HandleKey(Backspace, false, false);
        Assert.Equal("a=a", cd.Code);
    }

    [Fact]
    public void Typing_ViaKeyDownThenChar_KeepsSessionAndMirrors()
    {
        // Real input delivers a keydown (VK) before the WM_CHAR; the keydown must not cancel the session.
        var cd = Editor();
        cd.InsertSnippet("$1=$1");
        cd.HandleKey(0x58, false, false); // 'X' key-down
        cd.OnChar('x');
        Assert.True(cd.DebugSnippetActive);
        Assert.Equal("x=x", cd.Code);
    }

    [Fact]
    public void ArrowKey_LeavesSnippetMode()
    {
        var cd = Editor();
        cd.InsertSnippet("f($1)");
        cd.HandleKey(0x27, false, false); // Right arrow ends the session
        Assert.False(cd.DebugSnippetActive);
    }

    [Fact]
    public void Escape_EndsSession()
    {
        var cd = Editor();
        cd.InsertSnippet("f($1)");
        cd.HandleKey(Esc, false, false);
        Assert.False(cd.DebugSnippetActive);
    }

    [Fact]
    public void Undo_RemovesSnippetInsertion()
    {
        var cd = Editor("x");
        cd.HandleKey(0x23, false, false); // End → caret after x
        cd.InsertSnippet("($1)");
        Assert.Equal("x()", cd.Code);
        cd.HandleKey(VkZ, true, false);
        Assert.Equal("x", cd.Code);
        Assert.False(cd.DebugSnippetActive);
    }

    [Fact]
    public void SnippetCompletionItem_StartsSession()
    {
        var cd = Editor("cw");
        cd.HandleKey(0x23, false, false); // End
        cd.AddCompletionProvider(new ForSnippetProvider());
        cd.TriggerCompletion();
        cd.AcceptCompletion();
        Assert.Equal("for () {\n    \n}", cd.Code);
        Assert.True(cd.DebugSnippetActive);
    }

    private sealed class ForSnippetProvider : ICompletionProvider
    {
        public IEnumerable<CompletionItem> GetCompletions(CompletionContext context)
        {
            if ("cw".StartsWith(context.Prefix, System.StringComparison.OrdinalIgnoreCase) && context.Prefix.Length > 0)
                yield return new CompletionItem
                {
                    Label = "cw",
                    Kind = CompletionItemKind.Snippet,
                    Snippet = "for ($1) {\n    $0\n}",
                };
        }
    }
}
