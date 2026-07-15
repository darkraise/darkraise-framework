namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public class DropdownMenuTests
{
    public DropdownMenuTests() => ThemeManager.Initialize();

    private static MenuItemsView View(params MenuItem[] items)
    {
        // Parent the view the way production does — DropdownMenu is a Popover (ProvidedSurface =
        // Overlay) that Add()s its content on open — so HostSurface resolves the real menu host.
        var v = new MenuItemsView(items) { IsVisualNode = true };
        new Popover().Add(v);
        var size = v.MeasureOverride(new Size(400, 600));
        v.ArrangeOverride(new Rectangle(0, 0, size.Width, size.Height));
        return v;
    }

    private static RecordingDrawingContext Render(MenuItemsView v)
    {
        var ctx = new RecordingDrawingContext();
        VisualTreeRenderer.Render(v, ctx, v.Width, v.Height);
        return ctx;
    }

    private static bool SameRgb(Color a, Color b) => a.R == b.R && a.G == b.G && a.B == b.B;

    // ── Sizing: matches the context menu (MinItemWidth), not the old fixed 200 ──

    [Fact]
    public void Measure_ShortItems_UsesContextMenuMinWidth()
    {
        var v = new MenuItemsView([new MenuItem { Text = "Hi" }]);
        var size = v.MeasureOverride(new Size(400, 600));
        Assert.Equal(MenuRendering.MinItemWidth, size.Width);
        Assert.Equal(MenuItemsView.VerticalPad * 2 + ThemeManager.Current.ControlHeight, size.Height);
    }

    // ── Hover highlight: inset rounded fill, one step above the Overlay host ──

    [Fact]
    public void Hover_DrawsInsetRoundedHighlight_HostStepIsSurface3_OnOverlayHost()
    {
        // Identical to the context menu: both paths resolve their host to Overlay (MenuPopup's
        // ctor stamp, this view through its Popover parent), and §3.1's overlay-hover rule lands
        // the one-visible-step-up fill on Surface3 there.
        var v = View(new MenuItem { Text = "Profile" });
        v.OnMouseMove(10, MenuItemsView.VerticalPad + 4); // over row 0
        var ctx = Render(v);

        var surface3 = ThemeManager.Current.Surface3;
        var hl = Assert.Single(ctx.Rects, r => r.Op == "FillRoundedRect" && SameRgb(r.Color, surface3));
        Assert.Equal(MenuRendering.HighlightMarginX, hl.X);
        Assert.Equal(v.Width - MenuRendering.HighlightMarginX * 2, hl.W);
    }

    [Fact]
    public void DisabledItem_DoesNotPaintHighlight()
    {
        var v = View(new MenuItem { Text = "Off", IsEnabled = false });
        v.OnMouseMove(10, MenuItemsView.VerticalPad + 4);
        var ctx = Render(v);

        var surface3 = ThemeManager.Current.Surface3;
        Assert.DoesNotContain(ctx.Rects, r => r.Op == "FillRoundedRect" && SameRgb(r.Color, surface3));
    }

    // ── Separator: a ForegroundSubtle line like the context menu (not a Divider control) ──

    [Fact]
    public void Separator_DrawsForegroundSubtleLine()
    {
        // ForegroundSubtle, not BorderSubtle/Border (§M #9 follow-up): the list renders on
        // SurfaceOverlay, where Border tops out at 1.91:1 and BorderHover at 2.26:1 across every
        // palette x mode combination — both fail the §10 2:1 hairline floor. ForegroundSubtle is
        // the same measured-passing recipe Divider.OnOverlay uses for the identical host surface.
        var v = View(new MenuItem { Text = "A" }, MenuItem.Separator(), new MenuItem { Text = "B" });
        var ctx = Render(v);

        var subtle = ThemeManager.Current.ForegroundSubtle;
        Assert.Contains(ctx.Rects, r => r.Op == "DrawLine" && SameRgb(r.Color, subtle));
        Assert.DoesNotContain(ctx.Rects, r => r.Op == "DrawLine" && SameRgb(r.Color, ThemeManager.Current.BorderSubtle));
    }

    // ── Click: invokes the item command and asks the owner to dismiss ──

    [Fact]
    public void Click_InvokesCommandAndRequestsDismiss()
    {
        bool clicked = false,
            dismissed = false;
        var v = View(new MenuItem { Text = "Profile", Command = new Darkraise.Mvvm.RelayCommand(() => clicked = true) });
        v.Dismiss = () => dismissed = true;

        v.OnMouseDown(MouseButton.Left, 10, MenuItemsView.VerticalPad + 4);
        v.OnMouseUp(MouseButton.Left, 10, MenuItemsView.VerticalPad + 4);

        Assert.True(clicked);
        Assert.True(dismissed);
    }

    [Fact]
    public void DisabledItem_DoesNotInvoke()
    {
        bool clicked = false;
        var v = View(
            new MenuItem
            {
                Text = "Off",
                IsEnabled = false,
                Command = new Darkraise.Mvvm.RelayCommand(() => clicked = true),
            }
        );

        v.OnMouseDown(MouseButton.Left, 10, MenuItemsView.VerticalPad + 4);
        v.OnMouseUp(MouseButton.Left, 10, MenuItemsView.VerticalPad + 4);

        Assert.False(clicked);
    }

    // ── DropdownMenu integration: now renders via the shared menu renderer ──

    [Fact]
    public void DropdownMenu_UsesMenuItemsViewContent()
    {
        var dm = new DropdownMenu();
        dm.AddItem("Profile", () => { });
        dm.AddSeparator();
        dm.AddItem("Sign out", () => { });

        Assert.IsType<MenuItemsView>(dm.Content);
    }

    [Fact]
    public void DropdownMenu_AddItem_WiresActionThroughCommand()
    {
        bool ran = false;
        var dm = new DropdownMenu();
        dm.AddItem("Go", () => ran = true);

        var view = Assert.IsType<MenuItemsView>(dm.Content);
        view.IsVisualNode = true;
        var size = view.MeasureOverride(new Size(400, 600));
        view.ArrangeOverride(new Rectangle(0, 0, size.Width, size.Height));

        view.OnMouseDown(MouseButton.Left, 10, MenuItemsView.VerticalPad + 4);
        view.OnMouseUp(MouseButton.Left, 10, MenuItemsView.VerticalPad + 4);

        Assert.True(ran);
    }

    [Fact]
    public void DropdownMenu_AddItem_IsChainable()
    {
        var dm = new DropdownMenu();
        var returned = dm.AddItem("A", () => { });
        Assert.Same(dm, returned);
        Assert.Same(dm, dm.AddSeparator());
    }
}
