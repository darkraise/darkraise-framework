namespace Darkraise.Tests.Win32UI;

using System.Linq;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Controls.CodeHighlighting;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Theming;

/// <summary>
/// The built-in right-click context menu (T-5.21): item set + per-item enablement differ between a
/// read-only viewer and an editable buffer, a right-click inside an existing selection preserves it
/// while outside it moves the caret first (VS behaviour), and <see cref="CodeDisplay.UseBuiltInContextMenu"/>
/// lets a host opt out entirely. Asserts on the menu <see cref="CodeDisplay.DebugLastContextMenu"/> built by
/// the real <c>OnMouseDown</c> path — never on a live HWND popup (headless).
/// </summary>
[Collection("ThemeManager")]
public class CodeDisplayContextMenuTests
{
    private const int Right = 0x27;

    public CodeDisplayContextMenuTests() => ThemeManager.Initialize(AppTheme.Dark, AccentPreset.Blue, SurfacePalette.Neutral);

    // BuildContextMenu always reads ClipboardGet (to size the Paste item), even when Paste itself isn't
    // shown — default it to null here so no test in this file ever touches the real system clipboard
    // (the machine-global flake surface T-5.20 was careful to avoid); Paste-enablement tests override it.
    private static CodeDisplay Viewer(string code = "hello world") =>
        new()
        {
            Code = code,
            Language = CodeLanguage.CSharp,
            Width = 400,
            Height = 200,
            ClipboardGet = () => null,
            ClipboardSet = _ => true,
        }; // ReadOnly defaults true

    private static CodeDisplay Editor(string code = "hello world") =>
        new()
        {
            Code = code,
            Language = CodeLanguage.CSharp,
            Width = 400,
            Height = 200,
            ReadOnly = false,
            ClipboardGet = () => null,
            ClipboardSet = _ => true,
        };

    private static string[] ItemTexts(ContextMenu menu) => menu.Items.Select(i => i.IsSeparator ? "—" : i.Text).ToArray();

    // ── Item set: viewer vs editor ──

    [Fact]
    public void Viewer_ItemSet_IsCopySelectAllFindGoToLineOnly()
    {
        var cd = Viewer();
        cd.OnMouseDown(MouseButton.Right, 5, 5);

        var menu = cd.DebugLastContextMenu;
        Assert.NotNull(menu);
        Assert.Equal(["Copy", "—", "Select All", "—", "Find", "Go to Line"], ItemTexts(menu!));
    }

    [Fact]
    public void Editor_ItemSet_IsTheFullCommandSet()
    {
        var cd = Editor();
        cd.OnMouseDown(MouseButton.Right, 5, 5);

        var menu = cd.DebugLastContextMenu;
        Assert.NotNull(menu);
        Assert.Equal(
            [
                "Cut",
                "Copy",
                "Paste",
                "—",
                "Select All",
                "—",
                "Undo",
                "Redo",
                "—",
                "Toggle Line Comment",
                "Transform Case",
                "—",
                "Quick Fixes",
                "Rename",
                "—",
                "Find",
                "Go to Line",
                "Go to Symbol",
            ],
            ItemTexts(menu!)
        );
    }

    [Fact]
    public void Editor_TransformCase_IsASubmenuWithThreeCasings()
    {
        var cd = Editor();
        cd.OnMouseDown(MouseButton.Right, 5, 5);

        var transformCase = cd.DebugLastContextMenu!.Items.Single(i => i.Text == "Transform Case");
        Assert.True(transformCase.HasChildren);
        Assert.Equal(["UPPERCASE", "lowercase", "Capitalize Each Word"], transformCase.Children.Select(c => c.Text));
    }

    // ── Per-item enablement ──

    [Fact]
    public void Editor_Paste_DisabledWithEmptyClipboard()
    {
        var cd = Editor();
        cd.ClipboardGet = () => null;
        cd.OnMouseDown(MouseButton.Right, 5, 5);

        Assert.False(cd.DebugLastContextMenu!.Items.Single(i => i.Text == "Paste").IsEnabled);
    }

    [Fact]
    public void Editor_Paste_EnabledWithClipboardText()
    {
        var cd = Editor();
        cd.ClipboardGet = () => "clip";
        cd.OnMouseDown(MouseButton.Right, 5, 5);

        Assert.True(cd.DebugLastContextMenu!.Items.Single(i => i.Text == "Paste").IsEnabled);
    }

    [Fact]
    public void Editor_Undo_DisabledWithEmptyHistory()
    {
        var cd = Editor();
        cd.OnMouseDown(MouseButton.Right, 5, 5);

        Assert.False(cd.DebugLastContextMenu!.Items.Single(i => i.Text == "Undo").IsEnabled);
        Assert.False(cd.DebugLastContextMenu!.Items.Single(i => i.Text == "Redo").IsEnabled);
    }

    [Fact]
    public void Editor_Undo_EnabledAfterAnEdit()
    {
        var cd = Editor();
        cd.OnChar('x'); // one undoable edit
        cd.OnMouseDown(MouseButton.Right, 5, 5);

        Assert.True(cd.DebugLastContextMenu!.Items.Single(i => i.Text == "Undo").IsEnabled);
    }

    [Fact]
    public void Editor_CutAndCopy_DisabledWithNoSelection()
    {
        var cd = Editor();
        cd.OnMouseDown(MouseButton.Right, 5, 5);

        Assert.False(cd.DebugLastContextMenu!.Items.Single(i => i.Text == "Cut").IsEnabled);
        Assert.False(cd.DebugLastContextMenu!.Items.Single(i => i.Text == "Copy").IsEnabled);
    }

    [Fact]
    public void Editor_CutAndCopy_EnabledWithASelection()
    {
        var cd = Editor("hello world");
        cd.HandleKey(Right, false, false); // caret (0,1)
        cd.HandleKey(Right, false, false); // caret (0,2)
        for (int i = 0; i < 6; i++)
            cd.HandleKey(Right, false, true); // extend to (0,8): selects "llo wo"

        var (x, y) = cd.PointAtForTest(0, 4); // inside [2, 8)
        cd.OnMouseDown(MouseButton.Right, x, y);

        Assert.True(cd.DebugLastContextMenu!.Items.Single(i => i.Text == "Cut").IsEnabled);
        Assert.True(cd.DebugLastContextMenu!.Items.Single(i => i.Text == "Copy").IsEnabled);
    }

    [Fact]
    public void Viewer_Copy_DisabledWithNoSelection()
    {
        var cd = Viewer();
        cd.OnMouseDown(MouseButton.Right, 5, 5);

        Assert.False(cd.DebugLastContextMenu!.Items.Single(i => i.Text == "Copy").IsEnabled);
    }

    [Fact]
    public void Viewer_Copy_EnabledWithASelection()
    {
        var cd = Viewer("hello world");
        cd.HandleKey(Right, false, false); // caret (0,1)
        cd.HandleKey(Right, false, false); // caret (0,2)
        for (int i = 0; i < 6; i++)
            cd.HandleKey(Right, false, true); // extend to (0,8): selects "llo wo"

        var (x, y) = cd.PointAtForTest(0, 4); // inside [2, 8)
        cd.OnMouseDown(MouseButton.Right, x, y);

        Assert.True(cd.DebugLastContextMenu!.Items.Single(i => i.Text == "Copy").IsEnabled);
    }

    // ── Selection preservation (right-click inside vs outside) ──

    [Fact]
    public void RightClick_InsideSelection_PreservesIt()
    {
        var cd = Editor("hello world");
        cd.HandleKey(Right, false, false); // caret (0,1)
        cd.HandleKey(Right, false, false); // caret (0,2)
        for (int i = 0; i < 6; i++)
            cd.HandleKey(Right, false, true); // extend to (0,8): selects "llo wo"
        Assert.Equal("llo wo", cd.SelectedText);

        var (x, y) = cd.PointAtForTest(0, 4); // inside [2, 8)
        cd.OnMouseDown(MouseButton.Right, x, y);

        Assert.True(cd.HasSelection);
        Assert.Equal("llo wo", cd.SelectedText);
    }

    [Fact]
    public void RightClick_OutsideSelection_MovesCaretAndCollapsesIt()
    {
        var cd = Editor("hello world");
        cd.HandleKey(Right, false, false);
        cd.HandleKey(Right, false, false);
        for (int i = 0; i < 6; i++)
            cd.HandleKey(Right, false, true); // selects "llo wo" == [2, 8)
        Assert.Equal("llo wo", cd.SelectedText);

        var (x, y) = cd.PointAtForTest(0, 10); // outside [2, 8)
        cd.OnMouseDown(MouseButton.Right, x, y);

        Assert.False(cd.HasSelection);
        Assert.Equal(10, cd.CaretColumn);
    }

    [Fact]
    public void RightClick_OverOpenFindBar_PreservesSelectionAndDoesNotOpenTheMenu()
    {
        var cd = Editor("hello world");

        // ShowFindBar()+LayoutForTest() must run BEFORE any other layout-triggering call: EnsureInputLayout
        // only calls UpdateLayout (which arranges the bar) the FIRST time, while _contentRect is still
        // unset — a HandleKey call first would already have populated it and left FindBarRectForTest at
        // its unarranged default, same as CodeDisplayFindReplaceBarTests' own ShowFindBar()+LayoutForTest() ordering.
        cd.ShowFindBar();
        cd.LayoutForTest();
        var barRect = cd.FindBarRectForTest;
        int barCenterX = barRect.X + barRect.Width / 2;
        int barCenterY = barRect.Y + barRect.Height / 2;

        cd.HandleKey(Right, false, false);
        cd.HandleKey(Right, false, false);
        for (int i = 0; i < 6; i++)
            cd.HandleKey(Right, false, true); // selects "llo wo" == [2, 8)
        Assert.Equal("llo wo", cd.SelectedText);

        cd.OnMouseDown(MouseButton.Right, barCenterX, barCenterY);

        // The bar's own chrome — not the text underneath it — owns this pixel: the caret must not have
        // jumped there, the search selection must survive, and the code menu must not have opened on top.
        Assert.True(cd.HasSelection);
        Assert.Equal("llo wo", cd.SelectedText);
        Assert.Null(cd.DebugLastContextMenu);
    }

    // ── Opt-out ──

    [Fact]
    public void OptOut_NeverBuildsTheBuiltInMenu()
    {
        var cd = Editor();
        cd.UseBuiltInContextMenu = false;
        cd.OnMouseDown(MouseButton.Right, 5, 5);

        Assert.Null(cd.DebugLastContextMenu);
    }

    [Fact]
    public void OptOut_StillMovesTheCaret()
    {
        var cd = Editor("hello world");
        cd.UseBuiltInContextMenu = false;
        var (x, y) = cd.PointAtForTest(0, 4);

        cd.OnMouseDown(MouseButton.Right, x, y);

        Assert.Equal(4, cd.CaretColumn);
    }

    [Fact]
    public void UseBuiltInContextMenu_DefaultsToTrue()
    {
        var cd = Editor();
        Assert.True(cd.UseBuiltInContextMenu);
    }

    // ── Icons ──

    [Fact]
    public void EveryCommand_CarriesAnIcon()
    {
        var cd = Editor();
        cd.OnMouseDown(MouseButton.Right, 5, 5);

        var menu = cd.DebugLastContextMenu!;
        var bare = menu.Items.Where(i => !i.IsSeparator && i.Icon is null).Select(i => i.Text).ToArray();
        Assert.Empty(bare);
    }

    [Fact]
    public void SubmenuChildren_CarryIconsToo()
    {
        var cd = Editor();
        cd.OnMouseDown(MouseButton.Right, 5, 5);

        var transformCase = cd.DebugLastContextMenu!.Items.Single(i => i.Text == "Transform Case");
        Assert.NotEmpty(transformCase.Children);
        Assert.All(transformCase.Children, child => Assert.NotNull(child.Icon));
    }

    [Fact]
    public void TheViewerMenu_IsIconedAsWell()
    {
        var cd = Viewer();
        cd.OnMouseDown(MouseButton.Right, 5, 5);

        var menu = cd.DebugLastContextMenu!;
        Assert.All(menu.Items.Where(i => !i.IsSeparator), i => Assert.NotNull(i.Icon));
    }

    [Fact]
    public void CutCopyPaste_UseTheirConventionalGlyphs()
    {
        var cd = Editor();
        cd.OnMouseDown(MouseButton.Right, 5, 5);

        var menu = cd.DebugLastContextMenu!;
        Assert.Equal(IconKind.Scissors, menu.Items.Single(i => i.Text == "Cut").Icon);
        Assert.Equal(IconKind.Copy, menu.Items.Single(i => i.Text == "Copy").Icon);
        Assert.Equal(IconKind.ClipboardPaste, menu.Items.Single(i => i.Text == "Paste").Icon);
    }
}
