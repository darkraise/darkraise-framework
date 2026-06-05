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
        Enter = 0x0D;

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
}
