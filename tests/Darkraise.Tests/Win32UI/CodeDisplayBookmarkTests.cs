namespace Darkraise.Tests.Win32UI;

using System.Linq;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Controls.CodeHighlighting;
using Darkraise.Win32UI.Theming;

/// <summary>
/// Bookmarks: toggle a line, navigate next/previous (wrapping), clear, and keep bookmark line numbers
/// correct when edits insert or remove lines.
/// </summary>
[Collection("ThemeManager")]
public class CodeDisplayBookmarkTests
{
    private const int Down = 0x28,
        Home = 0x24,
        Enter = 0x0D,
        F2 = 0x71;

    public CodeDisplayBookmarkTests() => ThemeManager.Initialize(AppTheme.Dark, AccentPreset.Blue, SurfacePalette.Neutral);

    private static CodeDisplay Editor(string code) =>
        new()
        {
            Code = code,
            Width = 600,
            Height = 400,
            ReadOnly = false,
        };

    [Fact]
    public void Toggle_AddsThenRemoves()
    {
        var cd = Editor("a\nb\nc");
        cd.ToggleBookmark();
        Assert.Equal([0], cd.Bookmarks.ToArray());
        cd.ToggleBookmark();
        Assert.Empty(cd.Bookmarks);
    }

    [Fact]
    public void NextBookmark_NavigatesAndWraps()
    {
        var cd = Editor("a\nb\nc\nd\ne");
        cd.HandleKey(Down, false, false);
        cd.ToggleBookmark(); // line 1
        cd.HandleKey(Down, false, false);
        cd.HandleKey(Down, false, false);
        cd.ToggleBookmark(); // line 3
        cd.HandleKey(Home, ctrl: true, shift: false); // caret to (0,0)

        cd.NextBookmark();
        Assert.Equal(1, cd.CaretLine);
        cd.NextBookmark();
        Assert.Equal(3, cd.CaretLine);
        cd.NextBookmark();
        Assert.Equal(1, cd.CaretLine); // wrapped
    }

    [Fact]
    public void PreviousBookmark_NavigatesAndWraps()
    {
        var cd = Editor("a\nb\nc\nd\ne");
        cd.HandleKey(Down, false, false);
        cd.ToggleBookmark(); // line 1
        cd.HandleKey(Down, false, false);
        cd.HandleKey(Down, false, false);
        cd.ToggleBookmark(); // line 3
        // caret currently at line 3
        cd.PreviousBookmark();
        Assert.Equal(1, cd.CaretLine);
        cd.PreviousBookmark();
        Assert.Equal(3, cd.CaretLine); // wrapped
    }

    [Fact]
    public void Clear_RemovesAll()
    {
        var cd = Editor("a\nb");
        cd.ToggleBookmark();
        cd.ClearBookmarks();
        Assert.Empty(cd.Bookmarks);
    }

    [Fact]
    public void InsertingLineAbove_ShiftsBookmarkDown()
    {
        var cd = Editor("a\nb\nc\nd");
        cd.HandleKey(Down, false, false);
        cd.HandleKey(Down, false, false);
        cd.ToggleBookmark(); // bookmark line 2
        Assert.Equal([2], cd.Bookmarks.ToArray());

        cd.HandleKey(Home, ctrl: true, shift: false); // caret to (0,0)
        cd.HandleKey(Enter, false, false); // insert a blank line at the top
        Assert.Equal([3], cd.Bookmarks.ToArray());
    }

    [Fact]
    public void SetText_ClearsBookmarks()
    {
        var cd = Editor("a\nb");
        cd.ToggleBookmark();
        cd.Code = "x\ny\nz"; // external replacement resets bookmarks
        Assert.Empty(cd.Bookmarks);
    }

    // Bookmark chords share F2 with rename (BeginRename, unconditional on any modifier before this
    // change). Each check proves the chord actually drove the bookmark action -- not merely that
    // nothing threw -- and that it did NOT instead fall through to the unmodified F2 rename case,
    // which is the exact failure mode a wrong case order would produce silently.

    [Fact]
    public void CtrlF2_TogglesBookmarkAtCaretLine()
    {
        var cd = Editor("a\nb\nc");
        cd.HandleKey(Down, ctrl: false, shift: false); // caret to line 1
        cd.HandleKey(F2, ctrl: true, shift: false);
        Assert.Equal([1], cd.Bookmarks.ToArray());
        Assert.False(cd.DebugRenameActive); // proves this did NOT fall through to rename

        cd.HandleKey(F2, ctrl: true, shift: false); // toggles back off
        Assert.Empty(cd.Bookmarks);
    }

    [Fact]
    public void AltF2_MovesToTheNextBookmark()
    {
        var cd = Editor("a\nb\nc\nd\ne");
        cd.HandleKey(Down, ctrl: false, shift: false);
        cd.ToggleBookmark(); // line 1
        cd.HandleKey(Down, ctrl: false, shift: false);
        cd.HandleKey(Down, ctrl: false, shift: false);
        cd.ToggleBookmark(); // line 3
        cd.HandleKey(Home, ctrl: true, shift: false); // caret back to (0,0)

        cd.HandleKey(F2, ctrl: false, shift: false, alt: true);
        Assert.Equal(1, cd.CaretLine);
        cd.HandleKey(F2, ctrl: false, shift: false, alt: true);
        Assert.Equal(3, cd.CaretLine);
        Assert.False(cd.DebugRenameActive);
    }

    [Fact]
    public void ShiftF2_MovesToThePreviousBookmark()
    {
        var cd = Editor("a\nb\nc\nd\ne");
        cd.HandleKey(Down, ctrl: false, shift: false);
        cd.ToggleBookmark(); // line 1
        cd.HandleKey(Down, ctrl: false, shift: false);
        cd.HandleKey(Down, ctrl: false, shift: false);
        cd.ToggleBookmark(); // line 3 -- caret is here now

        cd.HandleKey(F2, ctrl: false, shift: true);
        Assert.Equal(1, cd.CaretLine);
        Assert.False(cd.DebugRenameActive);
    }

    [Fact]
    public void CtrlF2_TogglesBookmarkEvenWhenReadOnly()
    {
        // Bookmarks are navigation, not an edit -- unlike rename (gated on !ReadOnly), they must
        // still work in a read-only editor. This app opens files read-only whenever it cannot
        // reproduce them, so a bookmark chord that stopped working there would be a real regression.
        var cd = Editor("a\nb\nc");
        cd.ReadOnly = true;
        cd.HandleKey(Down, ctrl: false, shift: false);
        cd.HandleKey(F2, ctrl: true, shift: false);
        Assert.Equal([1], cd.Bookmarks.ToArray());
    }

    [Fact]
    public void PlainF2_StillOpensRename_NotBookmarkToggle()
    {
        // The unmodified F2 arm is untouched: it must keep opening rename, and the new chords must
        // not have claimed it by accident.
        var cd = Editor("foo");
        cd.HandleKey(F2, ctrl: false, shift: false);
        Assert.True(cd.DebugRenameActive);
        Assert.Empty(cd.Bookmarks);
    }
}
