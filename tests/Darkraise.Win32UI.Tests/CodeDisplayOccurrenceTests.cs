namespace Darkraise.Win32UI.Tests;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Controls.CodeHighlighting;
using Darkraise.Win32UI.Theming;

/// <summary>
/// Occurrence highlighting on <see cref="CodeDisplay"/>: every other instance of the word under the caret
/// (whole-word, case-sensitive) or of a single-line selection (substring, case-sensitive). The painting is
/// focus-gated, so these tests drive the computation directly via the <c>DebugOccurrences</c> hook, which
/// bypasses the focus check.
/// </summary>
[Collection("ThemeManager")]
public class CodeDisplayOccurrenceTests
{
    private const int Right = 0x27,
        Down = 0x28,
        End = 0x23,
        Delete = 0x2E;

    public CodeDisplayOccurrenceTests() => ThemeManager.Initialize(AppTheme.Dark, AccentPreset.Blue, SurfacePalette.Neutral);

    private static CodeDisplay Editor(string code) =>
        new()
        {
            Code = code,
            Width = 600,
            Height = 400,
            ReadOnly = false,
        };

    [Fact]
    public void HighlightOccurrences_DefaultsTrue()
    {
        Assert.True(Editor("a").HighlightOccurrences);
    }

    [Fact]
    public void WordUnderCaret_HighlightsAllOccurrences()
    {
        var cd = Editor("foo\nfoo\nbar"); // caret (0,0) is inside the first "foo"
        Assert.Equal([(0, 0, 3), (1, 0, 3)], cd.DebugOccurrences());
    }

    [Fact]
    public void WordUnderCaret_SingleOccurrence_NotHighlighted()
    {
        var cd = Editor("foo\nbar");
        Assert.Empty(cd.DebugOccurrences());
    }

    [Fact]
    public void WordUnderCaret_IsCaseSensitive()
    {
        var cd = Editor("x\nX\nx"); // caret on lowercase "x"; uppercase "X" must be excluded
        Assert.Equal([(0, 0, 1), (2, 0, 1)], cd.DebugOccurrences());
    }

    [Fact]
    public void WordUnderCaret_RequiresWholeWord()
    {
        var cd = Editor("x\nxy\nx"); // "x" inside "xy" must be excluded
        Assert.Equal([(0, 0, 1), (2, 0, 1)], cd.DebugOccurrences());
    }

    [Fact]
    public void CaretNotOnWord_NotHighlighted()
    {
        var cd = Editor("  x\n  x"); // caret (0,0) sits on whitespace
        Assert.Empty(cd.DebugOccurrences());
    }

    [Fact]
    public void Selection_HighlightsSubstringOccurrences()
    {
        var cd = Editor("abab");
        cd.HandleKey(Right, false, true);
        cd.HandleKey(Right, false, true); // select "ab" on line 0
        Assert.Equal([(0, 0, 2), (0, 2, 2)], cd.DebugOccurrences());
    }

    [Fact]
    public void Selection_MatchesInsideWords()
    {
        var cd = Editor("ab abc"); // substring "ab" appears inside "abc" too
        cd.HandleKey(Right, false, true);
        cd.HandleKey(Right, false, true); // select "ab"
        Assert.Equal([(0, 0, 2), (0, 3, 2)], cd.DebugOccurrences());
    }

    [Fact]
    public void Selection_MultiLine_NotHighlighted()
    {
        var cd = Editor("ab\nab");
        cd.HandleKey(Down, false, true); // selection spans two lines
        Assert.Empty(cd.DebugOccurrences());
    }

    [Fact]
    public void Selection_Whitespace_NotHighlighted()
    {
        var cd = Editor("  \n  ");
        cd.HandleKey(Right, false, true);
        cd.HandleKey(Right, false, true); // select two spaces
        Assert.Empty(cd.DebugOccurrences());
    }

    [Fact]
    public void ActiveSearch_SuppressesOccurrences()
    {
        var cd = Editor("foo\nfoo");
        cd.Find("foo"); // a live search owns the highlight; occurrences step aside
        Assert.Empty(cd.DebugOccurrences());
    }

    [Fact]
    public void Disabled_NotHighlighted()
    {
        var cd = Editor("foo\nfoo");
        cd.HighlightOccurrences = false;
        Assert.Empty(cd.DebugOccurrences());
    }

    [Fact]
    public void Recomputes_WhenCaretMoves()
    {
        var cd = Editor("x\nx\nyy\nyy");
        Assert.Equal([(0, 0, 1), (1, 0, 1)], cd.DebugOccurrences()); // on "x"
        cd.HandleKey(Down, false, false);
        cd.HandleKey(Down, false, false); // caret now on "yy"
        Assert.Equal([(2, 0, 2), (3, 0, 2)], cd.DebugOccurrences());
    }

    [Fact]
    public void Recomputes_WhenTypingAddsAnOccurrence()
    {
        var cd = Editor("foo ");
        cd.HandleKey(End, false, false); // caret on whitespace after the lone "foo"
        Assert.Empty(cd.DebugOccurrences());
        cd.OnChar('f');
        cd.OnChar('o');
        cd.OnChar('o'); // now "foo foo" — a second occurrence exists
        Assert.Equal([(0, 0, 3), (0, 4, 3)], cd.DebugOccurrences());
    }

    [Fact]
    public void Recomputes_WhenEditingDropsBelowTwoOccurrences()
    {
        var cd = Editor("foo foo"); // caret (0,0) on "foo" → two occurrences
        Assert.Equal(2, cd.DebugOccurrences().Count);
        cd.HandleKey(Delete, ctrl: true, shift: false); // delete the first "foo " → "foo"
        Assert.Empty(cd.DebugOccurrences()); // only one left → nothing to highlight
    }
}
