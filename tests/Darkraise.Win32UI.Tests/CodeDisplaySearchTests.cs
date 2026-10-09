namespace Darkraise.Win32UI.Tests;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Controls.CodeHighlighting;
using Darkraise.Win32UI.Theming;

/// <summary>
/// Find / replace behaviour for <see cref="CodeDisplay"/>: match computation (case, whole-word, regex),
/// navigation with wrap-around, replace / replace-all, and keeping matches in sync with edits.
/// </summary>
[Collection("ThemeManager")]
public class CodeDisplaySearchTests
{
    private const int End = 0x23,
        Right = 0x27,
        F3 = 0x72,
        Esc = 0x1B;

    public CodeDisplaySearchTests() => ThemeManager.Initialize(AppTheme.Dark, AccentPreset.Blue, SurfacePalette.Neutral);

    private static CodeDisplay Editor(string code = "", CodeLanguage lang = CodeLanguage.PlainText) =>
        new()
        {
            Code = code,
            Language = lang,
            Width = 600,
            Height = 400,
            ReadOnly = false,
        };

    // ── Match computation ──

    [Fact]
    public void Find_HighlightsMatches_AndSelectsFirst()
    {
        var cd = Editor("foo bar foo");
        cd.Find("foo");
        Assert.Equal(2, cd.MatchCount);
        Assert.Equal(0, cd.CurrentMatchIndex);
        Assert.Equal("foo", cd.SelectedText);
        Assert.Equal((0, 3), (cd.CaretLine, cd.CaretColumn)); // selection end of first "foo"
    }

    [Fact]
    public void Find_IsCaseInsensitiveByDefault()
    {
        var cd = Editor("Foo foo FOO");
        cd.Find("foo");
        Assert.Equal(3, cd.MatchCount);
    }

    [Fact]
    public void Find_CaseSensitive_MatchesExactCase()
    {
        var cd = Editor("Foo foo FOO");
        cd.Find("foo", caseSensitive: true);
        Assert.Equal(1, cd.MatchCount);
    }

    [Fact]
    public void Find_WholeWord_ExcludesSubstrings()
    {
        var cd = Editor("foo foobar foo");
        cd.Find("foo", wholeWord: true);
        Assert.Equal(2, cd.MatchCount); // not the "foo" inside "foobar"
    }

    [Fact]
    public void Find_Regex_MatchesPattern()
    {
        var cd = Editor("a1 b2 c3");
        cd.Find("[a-z][0-9]", regex: true);
        Assert.Equal(3, cd.MatchCount);
    }

    [Fact]
    public void Find_InvalidRegex_YieldsNoMatchesWithoutThrowing()
    {
        var cd = Editor("abc");
        cd.Find("(unclosed", regex: true);
        Assert.Equal(0, cd.MatchCount);
    }

    [Fact]
    public void Find_AcrossLines_CountsAll()
    {
        var cd = Editor("foo\nbar foo\nfoo");
        cd.Find("foo");
        Assert.Equal(3, cd.MatchCount);
    }

    [Fact]
    public void Find_SelectsFirstMatchAtOrAfterCaret()
    {
        var cd = Editor("x y x");
        cd.HandleKey(Right, false, false);
        cd.HandleKey(Right, false, false); // caret at (0,2), past the first x
        cd.Find("x");
        Assert.Equal(1, cd.CurrentMatchIndex); // the second x (col 4)
    }

    // ── Navigation ──

    [Fact]
    public void FindNext_CyclesWithWrap()
    {
        var cd = Editor("x x x");
        cd.Find("x"); // current 0
        cd.FindNext();
        Assert.Equal(1, cd.CurrentMatchIndex);
        cd.FindNext();
        Assert.Equal(2, cd.CurrentMatchIndex);
        cd.FindNext();
        Assert.Equal(0, cd.CurrentMatchIndex); // wrapped
    }

    [Fact]
    public void FindPrevious_WrapsBackward()
    {
        var cd = Editor("x x x");
        cd.Find("x"); // current 0
        cd.FindPrevious();
        Assert.Equal(2, cd.CurrentMatchIndex);
    }

    [Fact]
    public void F3_AdvancesMatch()
    {
        var cd = Editor("x x");
        cd.Find("x");
        cd.HandleKey(F3, false, false);
        Assert.Equal(1, cd.CurrentMatchIndex);
    }

    // ── Replace ──

    [Fact]
    public void Replace_ReplacesCurrentMatch_AndAdvances()
    {
        var cd = Editor("foo foo");
        cd.Find("foo");
        cd.Replace("bar");
        Assert.Equal("bar foo", cd.Code);
        Assert.Equal(1, cd.MatchCount); // one "foo" left
        Assert.Equal("foo", cd.SelectedText); // advanced to it
    }

    [Fact]
    public void ReplaceAll_ReplacesEveryMatch_AsOneUndo()
    {
        var cd = Editor("foo foo foo");
        cd.Find("foo");
        int n = cd.ReplaceAll("x");
        Assert.Equal(3, n);
        Assert.Equal("x x x", cd.Code);
        cd.Undo();
        Assert.Equal("foo foo foo", cd.Code); // single undo unit
    }

    [Fact]
    public void ReplaceAll_AcrossLines()
    {
        var cd = Editor("a foo\nfoo b\nfoo");
        cd.Find("foo");
        cd.ReplaceAll("X");
        Assert.Equal("a X\nX b\nX", cd.Code);
    }

    [Fact]
    public void Replace_OnReadOnly_IsNoOp()
    {
        var cd = new CodeDisplay
        {
            Code = "foo foo",
            Width = 400,
            Height = 200,
        }; // ReadOnly defaults true
        cd.Find("foo");
        cd.Replace("bar");
        Assert.Equal(0, cd.ReplaceAll("bar"));
        Assert.Equal("foo foo", cd.Code);
    }

    // ── Sync with edits / lifecycle ──

    [Fact]
    public void Matches_UpdateWhenDocumentEdited()
    {
        var cd = Editor("foo");
        cd.Find("foo");
        Assert.Equal(1, cd.MatchCount);
        cd.HandleKey(End, false, false);
        foreach (char ch in " foo")
            cd.OnChar(ch);
        Assert.Equal(2, cd.MatchCount); // recomputed after typing
    }

    [Fact]
    public void ClearSearch_RemovesMatches()
    {
        var cd = Editor("foo foo");
        cd.Find("foo");
        cd.ClearSearch();
        Assert.Equal(0, cd.MatchCount);
        Assert.Equal("", cd.SearchQuery);
    }

    [Fact]
    public void Esc_ClearsActiveSearch()
    {
        var cd = Editor("foo foo");
        cd.Find("foo");
        cd.HandleKey(Esc, false, false);
        Assert.Equal(0, cd.MatchCount);
    }

    [Fact]
    public void Find_EmptyQuery_ClearsSearch()
    {
        var cd = Editor("foo");
        cd.Find("foo");
        cd.Find("");
        Assert.Equal(0, cd.MatchCount);
    }

    [Fact]
    public void SetText_ClearsSearch()
    {
        var cd = Editor("foo foo");
        cd.Find("foo");
        cd.Code = "nothing here";
        Assert.Equal(0, cd.MatchCount);
        Assert.Equal("", cd.SearchQuery);
    }

    // ── Fixes from adversarial review ──

    [Fact]
    public void Replace_FiresStateChangedOnce()
    {
        var cd = Editor("foo foo");
        cd.Find("foo");
        int count = 0;
        cd.StateChanged += () => count++;
        cd.Replace("bar");
        Assert.Equal(1, count); // not a double-fire (edit + re-select)
    }

    [Fact]
    public void CurrentMatch_ReanchorsNearCaret_WhenEditRemovesCurrent()
    {
        var cd = Editor("foo foo foo");
        cd.Find("foo");
        cd.FindNext();
        cd.FindNext(); // current = 2 (third foo), selected
        const int Backspace = 0x08;
        cd.HandleKey(Backspace, false, false); // delete the selected third foo
        Assert.Equal(2, cd.MatchCount);
        Assert.Equal(0, cd.CurrentMatchIndex); // re-anchored to caret (wrapped), not clamped to last
    }

    [Fact]
    public void Undo_WithActiveSearch_KeepsCurrentMatchValid()
    {
        var cd = Editor("foo foo");
        cd.Find("foo");
        cd.Replace("bar"); // "bar foo"
        cd.Undo(); // back to "foo foo"
        Assert.Equal(2, cd.MatchCount);
        Assert.InRange(cd.CurrentMatchIndex, 0, 1);
    }
}
