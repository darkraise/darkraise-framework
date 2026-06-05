namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Controls.CodeHighlighting;
using Darkraise.Win32UI.Theming;

/// <summary>
/// Bracket matching (caret-adjacent, token-aware) and auto-close pairs for <see cref="CodeDisplay"/>.
/// </summary>
[Collection("ThemeManager")]
public class CodeDisplayBracketTests
{
    private const int Right = 0x27,
        End = 0x23,
        Down = 0x28,
        Backspace = 0x08,
        Enter = 0x0D,
        CloseBracketKey = 0xDD;

    public CodeDisplayBracketTests() => ThemeManager.Initialize(AppTheme.Dark, AccentPreset.Blue, SurfacePalette.Neutral);

    private static CodeDisplay Editor(string code = "", CodeLanguage lang = CodeLanguage.PlainText) =>
        new()
        {
            Code = code,
            Language = lang,
            Width = 600,
            Height = 400,
            ReadOnly = false,
        };

    private static void Type(CodeDisplay cd, string s)
    {
        foreach (char ch in s)
            cd.OnChar(ch);
    }

    // ── Auto-close pairs ──

    [Fact]
    public void Type_OpenParen_InsertsPair_CaretBetween()
    {
        var cd = Editor("");
        cd.OnChar('(');
        Assert.Equal("()", cd.Code);
        Assert.Equal((0, 1), (cd.CaretLine, cd.CaretColumn));
    }

    [Fact]
    public void Type_ClosingParen_TypesOverExistingClose()
    {
        var cd = Editor("");
        cd.OnChar('('); // "()" caret (0,1)
        cd.OnChar(')'); // should type over, not insert another
        Assert.Equal("()", cd.Code);
        Assert.Equal((0, 2), (cd.CaretLine, cd.CaretColumn));
    }

    [Fact]
    public void Type_Quote_InsertsPair()
    {
        var cd = Editor("");
        cd.OnChar('"');
        Assert.Equal("\"\"", cd.Code);
        Assert.Equal((0, 1), (cd.CaretLine, cd.CaretColumn));
    }

    [Fact]
    public void Type_Quote_NotAutoClosedInsideWord()
    {
        var cd = Editor("dont");
        for (int i = 0; i < 3; i++)
            cd.HandleKey(Right, false, false); // caret after "don"
        cd.OnChar('\'');
        Assert.Equal("don't", cd.Code); // single quote, no pair (apostrophe)
    }

    [Fact]
    public void Type_OpenBracket_BeforeWord_InsertsSingle()
    {
        var cd = Editor("abc"); // caret at (0,0), next char is a word char
        cd.OnChar('(');
        Assert.Equal("(abc", cd.Code); // no auto-close — would glue onto the identifier
        Assert.Equal((0, 1), (cd.CaretLine, cd.CaretColumn));
    }

    [Fact]
    public void Type_OpenBracket_WrapsSelection()
    {
        var cd = Editor("abc");
        cd.SelectAll();
        cd.OnChar('(');
        Assert.Equal("(abc)", cd.Code);
        Assert.Equal("abc", cd.SelectedText); // inner text re-selected
    }

    [Fact]
    public void Backspace_InsideEmptyPair_DeletesBoth()
    {
        var cd = Editor("");
        cd.OnChar('('); // "()" caret (0,1)
        cd.HandleKey(Backspace, false, false);
        Assert.Equal("", cd.Code);
    }

    [Fact]
    public void AutoClosePair_IsOneUndoUnit()
    {
        var cd = Editor("");
        cd.OnChar('(');
        Assert.Equal("()", cd.Code);
        cd.Undo();
        Assert.Equal("", cd.Code);
    }

    [Fact]
    public void Disabled_AutoClose_InsertsLiteralBracket()
    {
        var cd = Editor("");
        cd.AutoCloseBrackets = false;
        cd.OnChar('(');
        Assert.Equal("(", cd.Code);
    }

    [Fact]
    public void Type_NestedPairs()
    {
        var cd = Editor("");
        Type(cd, "([");
        Assert.Equal("([])", cd.Code);
        Assert.Equal((0, 2), (cd.CaretLine, cd.CaretColumn));
    }

    // ── Bracket matching ──

    [Fact]
    public void BracketMatch_CaretAfterOpener_FindsCloser()
    {
        var cd = Editor("(a)");
        cd.HandleKey(Right, false, false); // caret at (0,1), just after '('
        Assert.True(cd.DebugBracketMatch(out var a, out var b));
        Assert.Equal((0, 0), a);
        Assert.Equal((0, 2), b);
    }

    [Fact]
    public void BracketMatch_CaretAfterCloser_FindsOpener()
    {
        var cd = Editor("(a)");
        cd.HandleKey(End, false, false); // caret at (0,3), just after ')'
        Assert.True(cd.DebugBracketMatch(out var a, out var b));
        Assert.Equal((0, 2), a);
        Assert.Equal((0, 0), b);
    }

    [Fact]
    public void BracketMatch_Nested_MatchesCorrectDepth()
    {
        var cd = Editor("(a(b)c)");
        cd.HandleKey(Right, false, false); // caret (0,1) after outer '('
        Assert.True(cd.DebugBracketMatch(out var a, out var b));
        Assert.Equal((0, 0), a);
        Assert.Equal((0, 6), b); // the outer ')', not the inner one
    }

    [Fact]
    public void BracketMatch_Unbalanced_ReturnsFalse()
    {
        var cd = Editor("(a");
        cd.HandleKey(Right, false, false); // caret after '('
        Assert.False(cd.DebugBracketMatch(out _, out _));
    }

    [Fact]
    public void BracketMatch_SkipsBracketInsideString()
    {
        // C#: ( "(" )  — the '(' inside the string must not be treated as a nesting bracket.
        var cd = new CodeDisplay
        {
            Code = "(\"(\")",
            Language = CodeLanguage.CSharp,
            Width = 600,
            Height = 400,
            ReadOnly = false,
        };
        cd.HandleKey(Right, false, false); // caret (0,1) after the code '('
        Assert.True(cd.DebugBracketMatch(out var a, out var b));
        Assert.Equal((0, 0), a);
        Assert.Equal((0, 4), b); // the closing ')', skipping the '(' inside the string at col 2
    }

    [Fact]
    public void BracketMatch_AcrossLines()
    {
        var cd = Editor("{\n  x\n}");
        cd.HandleKey(Right, false, false); // caret (0,1) after '{'
        Assert.True(cd.DebugBracketMatch(out var a, out var b));
        Assert.Equal((0, 0), a);
        Assert.Equal((2, 0), b);
    }

    // ── Smart indent on Enter ──

    [Fact]
    public void Enter_AfterOpener_AddsIndentLevel()
    {
        var cd = Editor("{");
        cd.HandleKey(End, false, false); // caret after '{'
        cd.HandleKey(Enter, false, false);
        Assert.Equal("{\n    ", cd.Code); // one indent level
        Assert.Equal((1, 4), (cd.CaretLine, cd.CaretColumn));
    }

    [Fact]
    public void Enter_BetweenMatchedBraces_ExpandsToThreeLines()
    {
        var cd = Editor("{}");
        cd.HandleKey(Right, false, false); // caret (0,1), between { and }
        cd.HandleKey(Enter, false, false);
        Assert.Equal("{\n    \n}", cd.Code);
        Assert.Equal((1, 4), (cd.CaretLine, cd.CaretColumn)); // on the indented middle line
    }

    [Fact]
    public void Enter_AfterOpener_PreservesBaseIndent()
    {
        var cd = Editor("  {");
        cd.HandleKey(End, false, false);
        cd.HandleKey(Enter, false, false);
        Assert.Equal("  {\n      ", cd.Code); // base 2 + one indent of 4 = 6 spaces
    }

    [Fact]
    public void Enter_NonOpenerLine_KeepsPlainAutoIndent()
    {
        var cd = Editor("  ab");
        cd.HandleKey(End, false, false);
        cd.HandleKey(Enter, false, false);
        Assert.Equal("  ab\n  ", cd.Code); // unchanged plain auto-indent
    }

    [Fact]
    public void TypeBraceThenEnter_CreatesIndentedBlock()
    {
        var cd = Editor("");
        cd.OnChar('{'); // auto-close → "{}" caret between
        cd.HandleKey(Enter, false, false);
        Assert.Equal("{\n    \n}", cd.Code);
        Assert.Equal((1, 4), (cd.CaretLine, cd.CaretColumn));
    }

    [Fact]
    public void Enter_ExpandBlock_IsOneUndoUnit()
    {
        var cd = Editor("{}");
        cd.HandleKey(Right, false, false);
        cd.HandleKey(Enter, false, false);
        cd.Undo();
        Assert.Equal("{}", cd.Code);
    }

    // ── Jump / select to matching bracket ──

    [Fact]
    public void JumpToMatchingBracket_FromOpener_GoesPastCloser()
    {
        var cd = Editor("(abc)");
        cd.HandleKey(Right, false, false); // caret (0,1), after '('
        cd.JumpToMatchingBracket();
        Assert.Equal((0, 5), (cd.CaretLine, cd.CaretColumn)); // just past ')'
    }

    [Fact]
    public void JumpToMatchingBracket_FromCloser_GoesPastOpener()
    {
        var cd = Editor("(abc)");
        cd.HandleKey(End, false, false); // caret (0,5), after ')'
        cd.JumpToMatchingBracket();
        Assert.Equal((0, 1), (cd.CaretLine, cd.CaretColumn)); // just past '('
    }

    [Fact]
    public void CtrlCloseBracket_JumpsToMatch()
    {
        var cd = Editor("(abc)");
        cd.HandleKey(Right, false, false);
        cd.HandleKey(CloseBracketKey, ctrl: true, shift: false);
        Assert.Equal((0, 5), (cd.CaretLine, cd.CaretColumn));
    }

    [Fact]
    public void SelectToMatchingBracket_SelectsThroughMatch()
    {
        var cd = Editor("(abc)");
        cd.HandleKey(Right, false, false); // caret (0,1), after '('
        cd.SelectToMatchingBracket();
        Assert.True(cd.HasSelection);
        Assert.Equal("abc)", cd.SelectedText); // from caret to just past ')'
    }

    // ── Auto-dedent on closing brace ──

    [Fact]
    public void CloseBrace_AutoDedents_ToOpenerIndent()
    {
        var cd = Editor("{\n        "); // line 1 over-indented (8 spaces)
        cd.HandleKey(Down, false, false);
        cd.HandleKey(End, false, false); // caret (1,8)
        cd.OnChar('}');
        Assert.Equal("{\n}", cd.Code); // dedented to the opener's (zero) indent
        Assert.Equal((1, 1), (cd.CaretLine, cd.CaretColumn));
    }

    [Fact]
    public void CloseBrace_AutoDedents_Nested()
    {
        var cd = Editor("    if {\n            "); // opener line indented 4, closer line indented 12
        cd.HandleKey(Down, false, false);
        cd.HandleKey(End, false, false); // caret (1,12)
        cd.OnChar('}');
        Assert.Equal("    if {\n    }", cd.Code); // aligned to the opener line's 4-space indent
        Assert.Equal((1, 5), (cd.CaretLine, cd.CaretColumn));
    }

    [Fact]
    public void CloseBrace_NoDedent_WhenAlreadyAligned()
    {
        var cd = Editor("{\n"); // line 1 empty, opener at indent 0
        cd.HandleKey(Down, false, false); // caret (1,0)
        cd.OnChar('}');
        Assert.Equal("{\n}", cd.Code); // plain insert, no spurious indent
        Assert.Equal((1, 1), (cd.CaretLine, cd.CaretColumn));
    }

    [Fact]
    public void CloseBrace_AtColumnZero_OfNonEmptyLine_InsertsNormally()
    {
        // Regression: at column 0 of a line with content, '}' must insert at the caret, not prepend the indent.
        var cd = Editor("    {\nsome code");
        cd.HandleKey(Down, false, false); // caret (1,0)
        cd.OnChar('}');
        Assert.Equal("    {\n}some code", cd.Code);
        Assert.Equal((1, 1), (cd.CaretLine, cd.CaretColumn));
    }

    [Fact]
    public void CloseBrace_AlignsByVisualColumn_NotCharCount()
    {
        // Opener indented with a tab (visual col 4); closer line has a single space (visual col 1) —
        // same char count as the tab indent, but visually misaligned, so the dedent must still fire.
        var cd = Editor("\t{\n "); // line 1 = one space
        cd.HandleKey(Down, false, false);
        cd.HandleKey(End, false, false); // caret (1,1)
        cd.OnChar('}');
        Assert.Equal("\t{\n\t}", cd.Code); // re-aligned to the tab indent
    }
}
