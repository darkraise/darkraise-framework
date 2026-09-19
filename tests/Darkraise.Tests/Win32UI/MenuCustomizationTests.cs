namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public class MenuCustomizationTests
{
    public MenuCustomizationTests() => ThemeManager.Initialize();

    // ── BackgroundColor ──

    [Fact]
    public void BackgroundColor_Override_ReplacesSurfaceHeaderInBoxStyle()
    {
        var custom = new Darkraise.Win32UI.Graphics.Color(200, 30, 30);
        var menu = new Menu { BackgroundColor = custom };

        Assert.Equal(custom, menu.CurrentBoxStyle.Background);
    }

    [Fact]
    public void BackgroundColor_Override_HasNoEffectWhenChromeless()
    {
        // Regression guard for the ShowChrome=false hosting path (WindowTitleBar): a custom
        // BackgroundColor must not resurrect a fill the chromeless bar deliberately omits.
        var custom = new Darkraise.Win32UI.Graphics.Color(200, 30, 30);
        var menu = new Menu { ShowChrome = false, BackgroundColor = custom };

        Assert.Null(menu.CurrentBoxStyle.Background);
    }

    // ── Universal border knobs still layer on top after ComputeBoxStyle changes ──

    [Fact]
    public void BorderColor_UniversalOverride_StillAppliesAfterCustomizationKnobsAdded()
    {
        var custom = new Darkraise.Win32UI.Graphics.Color(10, 200, 10);
        var menu = new Menu { BorderColor = custom };

        Assert.Equal(custom, menu.CurrentBoxStyle.BorderColor);
    }

    // ── ItemPadding: single source of truth across paint, hit-test, and dropdown positioning ──

    [Fact]
    public void ItemPadding_Override_GrowsPaintedItemWidthBySameAmountOnBothSides()
    {
        var menu = new Menu { Width = 320, Height = 32 };
        menu.Items.Add(new MenuItem { Text = "File" });
        menu.SetOpenIndexForTest(0); // force the highlight fill to be recorded

        var defaultCtx = new RecordingDrawingContext();
        menu.OnPaintContent(defaultCtx, new Rectangle(0, 0, 320, 32));
        float defaultWidth = Assert.Single(defaultCtx.Rects).W;

        menu.ItemPadding = 40; // default is Tokens.SpacingMd (12 at Comfortable density, but density-dependent)
        var customCtx = new RecordingDrawingContext();
        menu.OnPaintContent(customCtx, new Rectangle(0, 0, 320, 32));
        float customWidth = Assert.Single(customCtx.Rects).W;

        Assert.Equal(defaultWidth + (40 - ThemeManager.Current.SpacingMd) * 2, customWidth);
    }

    [Fact]
    public void ItemPadding_Override_MovesHitBoundaryToTheNewWidth()
    {
        var menu = new Menu { Width = 320 };
        var file = new MenuItem { Text = "File" };
        var edit = new MenuItem { Text = "Edit" };
        edit.Children.Add(new MenuItem { Text = "Copy" });
        menu.Items.Add(file);
        menu.Items.Add(edit);

        // DropdownPointForTest(1) == ToScreen(GetItemX(1), Height); with no HWND/tree ancestor and
        // Menu.X == 0, ToScreen degenerates to the raw local X, i.e. exactly GetItemX(1).
        int defaultBoundary = menu.DropdownPointForTest(1).X;

        menu.ItemPadding = 40;
        int customBoundary = menu.DropdownPointForTest(1).X;
        Assert.Equal(defaultBoundary + (40 - ThemeManager.Current.SpacingMd) * 2, customBoundary);

        // The hit-test path (IndexFromX, exercised through OnMouseDown) must recognize the SAME new
        // boundary as GetItemX just reported — not the stale default one.
        menu.OnMouseDown(MouseButton.Left, customBoundary, 0);
        Assert.Equal(1, menu.OpenIndexForTest);

        menu.CloseDropdown();
        menu.OnMouseDown(MouseButton.Left, customBoundary - 1, 0);
        // "File" (index 0) has no children/command, so OpenDropdown no-ops and OpenIndexForTest
        // stays at the closed sentinel (-1) rather than becoming 1.
        Assert.Equal(-1, menu.OpenIndexForTest);
    }

    [Fact]
    public void ItemPadding_Override_ShiftsDropdownScreenRectByTheSameDelta()
    {
        var menu = new Menu { Width = 320 };
        var file = new MenuItem { Text = "File" };
        var edit = new MenuItem { Text = "Edit" };
        edit.Children.Add(new MenuItem { Text = "Copy" });
        menu.Items.Add(file);
        menu.Items.Add(edit);

        menu.OpenDropdownForTest(1);
        int defaultLeft = menu.OpenPopupForTest!.TriggerScreenRect!.Value.Left;
        menu.CloseDropdown();

        menu.ItemPadding = 40;
        menu.OpenDropdownForTest(1);
        int customLeft = menu.OpenPopupForTest!.TriggerScreenRect!.Value.Left;

        Assert.Equal(defaultLeft + (40 - ThemeManager.Current.SpacingMd) * 2, customLeft);
    }

    [Fact]
    public void ItemPadding_Override_DeltaTracksCurrentDensity_NotAFixedTwelve()
    {
        // Guards against the delta assertions above regressing to a hardcoded "12" (Comfortable's
        // SpacingMd) that would only happen to pass because every test in this class runs under the
        // Comfortable default. Under Compact, SpacingMd is 10 (round(12 * 0.875)), so a hardcoded 12
        // would predict the wrong delta here.
        ThemeManager.SetDensity(Density.Compact);
        try
        {
            var menu = new Menu { Width = 320, Height = 32 };
            menu.Items.Add(new MenuItem { Text = "File" });
            menu.SetOpenIndexForTest(0);

            var defaultCtx = new RecordingDrawingContext();
            menu.OnPaintContent(defaultCtx, new Rectangle(0, 0, 320, 32));
            float defaultWidth = Assert.Single(defaultCtx.Rects).W;

            menu.ItemPadding = 40;
            var customCtx = new RecordingDrawingContext();
            menu.OnPaintContent(customCtx, new Rectangle(0, 0, 320, 32));
            float customWidth = Assert.Single(customCtx.Rects).W;

            Assert.Equal(10, ThemeManager.Current.SpacingMd); // pins the Compact value this test relies on
            Assert.Equal(defaultWidth + (40 - ThemeManager.Current.SpacingMd) * 2, customWidth);
        }
        finally
        {
            ThemeManager.SetDensity(Density.Comfortable);
        }
    }

    [Fact]
    public void ShowChrome_DoesNotGateTheItemPaddingOverride()
    {
        // Pins that ItemPaddingH's fallback (and its override) is completely independent of
        // ShowChrome — the title-bar-hosted path (CodeEditorWindow/DataManagerView) must keep
        // hit-testing exactly as it did before this task. Setting ItemPadding on BOTH instances (not
        // leaving it at the default on either) is what makes this able to fail: with no override in
        // play, ItemPaddingH's expression never references _showChrome at all, so a same-default
        // assertion here would hold even if ShowChrome silently gated the override — only comparing
        // two overridden instances actually exercises that ShowChrome cannot suppress it.
        //
        // This does NOT cover default-path parity (no ItemPadding override at all) — the second
        // assertion below does, by comparing two unset instances against each other.
        var chromed = new Menu { Width = 320, ItemPadding = 40 };
        var chromeless = new Menu
        {
            ShowChrome = false,
            Width = 320,
            ItemPadding = 40,
        };
        foreach (var menu in new[] { chromed, chromeless })
        {
            menu.Items.Add(new MenuItem { Text = "File" });
            menu.Items.Add(new MenuItem { Text = "Edit" });
        }

        Assert.Equal(chromed.DropdownPointForTest(1).X, chromeless.DropdownPointForTest(1).X);

        // Default-path parity: with no ItemPadding override on either side, ShowChrome must still
        // have no effect on hit-testing.
        var chromedDefault = new Menu { Width = 320 };
        var chromelessDefault = new Menu { ShowChrome = false, Width = 320 };
        foreach (var menu in new[] { chromedDefault, chromelessDefault })
        {
            menu.Items.Add(new MenuItem { Text = "File" });
            menu.Items.Add(new MenuItem { Text = "Edit" });
        }

        Assert.Equal(chromedDefault.DropdownPointForTest(1).X, chromelessDefault.DropdownPointForTest(1).X);
    }

    // ── ItemCornerRadius: per-item highlight fill switches from FillRectangle to FillRoundedRect ──

    [Fact]
    public void ItemCornerRadius_Override_SwitchesHighlightFillToRoundedRect()
    {
        var menu = new Menu
        {
            Width = 320,
            Height = 32,
            ItemStyle = MenuItemStyle.Strip,
        };
        menu.Items.Add(new MenuItem { Text = "File" });
        menu.SetOpenIndexForTest(0);

        var defaultCtx = new RecordingDrawingContext();
        menu.OnPaintContent(defaultCtx, new Rectangle(0, 0, 320, 32));
        Assert.Equal("FillRectangle", Assert.Single(defaultCtx.Rects).Op);

        menu.ItemCornerRadius = 6;
        var roundedCtx = new RecordingDrawingContext();
        menu.OnPaintContent(roundedCtx, new Rectangle(0, 0, 320, 32));
        var rounded = Assert.Single(roundedCtx.Rects);
        Assert.Equal("FillRoundedRect", rounded.Op);
        Assert.Equal(6f, rounded.Radius);
    }

    // ── ItemHoverFill / ItemOpenFill ──

    [Fact]
    public void ItemHoverFill_Override_ReplacesHoverHighlightColor()
    {
        var custom = new Darkraise.Win32UI.Graphics.Color(50, 60, 70);
        var menu = new Menu
        {
            Width = 320,
            Height = 32,
            ItemHoverFill = custom,
        };
        menu.Items.Add(new MenuItem { Text = "File" });
        // No open popup: highlight comes from _highlightedIndex, driven here directly via mouse-move.
        menu.OnMouseMove(5, 0);

        var ctx = new RecordingDrawingContext();
        menu.OnPaintContent(ctx, new Rectangle(0, 0, 320, 32));

        Assert.Equal(custom, Assert.Single(ctx.Rects).Color);
    }

    [Fact]
    public void ItemOpenFill_Override_ReplacesOpenHighlightColor()
    {
        var custom = new Darkraise.Win32UI.Graphics.Color(80, 90, 100);
        var menu = new Menu
        {
            Width = 320,
            Height = 32,
            ItemOpenFill = custom,
        };
        menu.Items.Add(new MenuItem { Text = "File" });
        menu.SetOpenIndexForTest(0);

        var ctx = new RecordingDrawingContext();
        menu.OnPaintContent(ctx, new Rectangle(0, 0, 320, 32));

        Assert.Equal(custom, Assert.Single(ctx.Rects).Color);
    }
}
