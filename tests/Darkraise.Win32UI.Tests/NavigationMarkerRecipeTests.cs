namespace Darkraise.Win32UI.Tests;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Controls.Tabs;
using Darkraise.Win32UI.Controls.Tabs.Rendering;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

/// <summary>
/// Task 3.3 (ON-1..ON-4): navigation "current/open" markers drop solid accent blocks and accent
/// rails in favour of the SelectionFill recipe (translucent Primary tint + border, Foreground
/// labels) Task 3.1/3.2 already gave option rows and data surfaces — design-system.md §2.
/// </summary>
[Collection("ThemeManager")]
public class NavigationMarkerRecipeTests
{
    public NavigationMarkerRecipeTests() => ThemeManager.Initialize();

    // ── ON-1: Menu open item ──

    [Fact]
    public void Menu_OpenItem_PaintsSelectionFill_NotSolidPrimary()
    {
        var menu = new Menu();
        menu.Items.Add(new MenuItem { Text = "File" });
        menu.Items.Add(new MenuItem { Text = "Edit" });
        menu.SetOpenIndexForTest(0);

        var ctx = new RecordingDrawingContext();
        menu.OnPaintContent(ctx, new Rectangle(0, 0, 320, 32));

        var tokens = ThemeManager.Current;
        Assert.Contains(ctx.Rects, r => r.Op == "FillRoundedRect" && r.Color == tokens.SelectionFill);
        Assert.DoesNotContain(ctx.Rects, r => r.Color == tokens.Primary.Base);
    }

    [Fact]
    public void Menu_OpenItem_LabelStaysForeground_NotOnColor()
    {
        var menu = new Menu();
        menu.Items.Add(new MenuItem { Text = "File" });
        menu.Items.Add(new MenuItem { Text = "Edit" });
        menu.SetOpenIndexForTest(0);

        var ctx = new RecordingDrawingContext();
        menu.OnPaintContent(ctx, new Rectangle(0, 0, 320, 32));

        var tokens = ThemeManager.Current;
        var text = Assert.Single(ctx.Texts, t => t.Text == "File");
        Assert.Equal(tokens.Foreground, text.Color);
        Assert.DoesNotContain(ctx.Texts, t => t.Color == tokens.Primary.Foreground);
    }

    [Fact]
    public void Menu_HighlightedButNotOpenItem_KeepsNeutralSurface3Fill()
    {
        var menu = new Menu();
        menu.Items.Add(new MenuItem { Text = "File" });
        menu.Items.Add(new MenuItem { Text = "Edit" });
        menu.OnMouseMove(2, 2); // highlights index 0 without opening a dropdown (_openPopup stays null)

        var ctx = new RecordingDrawingContext();
        menu.OnPaintContent(ctx, new Rectangle(0, 0, 320, 32));

        var tokens = ThemeManager.Current;
        Assert.Contains(ctx.Rects, r => r.Op == "FillRoundedRect" && r.Color == tokens.Surface3);
        Assert.DoesNotContain(ctx.Rects, r => r.Color == tokens.SelectionFill);
    }

    // ── ON-2: SidebarItem active / active+hovered ──

    private static Label FindLabel(Control root)
    {
        foreach (var child in ((ContainerControl)root).Children)
        {
            if (child is Label l)
                return l;
        }
        throw new InvalidOperationException("no Label found");
    }

    private static Icon FindIcon(Control root)
    {
        foreach (var child in ((ContainerControl)root).Children)
        {
            if (child is Icon i)
                return i;
        }
        throw new InvalidOperationException("no Icon found");
    }

    [Fact]
    public void SidebarItem_Active_PaintsSelectionFill_WithPrimaryBorder_NotSurface2()
    {
        var item = new SidebarItem(IconKind.House, "Home") { IsActive = true };

        var style = item.CurrentBoxStyle;
        var tokens = ThemeManager.Current;

        Assert.Equal(tokens.SelectionFill, style.Background);
        Assert.NotEqual(tokens.Surface2, style.Background);
        Assert.Equal(tokens.Primary.Base, style.BorderColor);
        Assert.Equal(1f, style.BorderWidth);
    }

    [Fact]
    public void SidebarItem_Active_LabelIsDefaultColor_IconStaysPrimary()
    {
        var item = new SidebarItem(IconKind.House, "Home") { IsActive = true };

        var label = FindLabel(item);
        var icon = FindIcon(item);

        Assert.Equal(ThemeColor.Default, label.TextColor);
        Assert.Equal(ThemeColor.Primary, icon.Color);
    }

    // A SidebarItem's real host: the Sidebar is a Panel with Surface = SurfaceLevel.Sidebar (its
    // internal section panels are Surface = None, which the HostSurface walk passes through).
    private static SidebarItem OnSidebarHost(SidebarItem item)
    {
        var host = new Panel { Surface = SurfaceLevel.Sidebar };
        host.Add(item);
        return item;
    }

    [Fact]
    public void SidebarItem_PlainHover_OnSidebarHost_StepsToSurface2()
    {
        // ON-19 + the seam's rung fix: SurfaceSidebar sits on rung 1 — in light mode it is DERIVED
        // toward Surface1 (SurfaceStyles.DeriveSidebar), so the old Surface1 hover was invisible
        // there by construction. The step resolves from the host: Surface2.
        var item = OnSidebarHost(new SidebarItem(IconKind.House, "Home"));
        item.IsHovered = true;
        item.OnMouseEnter();

        var style = item.CurrentBoxStyle;
        var tokens = ThemeManager.Current;

        Assert.Equal(tokens.Surface2, style.Background);
        Assert.Null(style.BorderColor);
    }

    [Fact]
    public void SidebarItem_Pressed_OnSidebarHost_StepsToSurface3()
    {
        // ON-19 pressed half: SidebarItem had no pressed state at all — one further step (§6).
        var item = OnSidebarHost(new SidebarItem(IconKind.House, "Home"));
        item.IsHovered = true;
        item.IsPressed = true;

        Assert.Equal(ThemeManager.Current.Surface3, item.CurrentBoxStyle.Background);
    }

    [Fact]
    public void SidebarItem_ActiveAndHovered_CompositesHoverStepBeneathSelectionFill()
    {
        var item = OnSidebarHost(new SidebarItem(IconKind.House, "Home") { IsActive = true });
        item.IsHovered = true;
        item.OnMouseEnter(); // SidebarItem's override re-invalidates the cached box style

        var tokens = ThemeManager.Current;
        // BoxStyle carries one Background layer, so the neutral hover step (Surface2 on the
        // Sidebar host) and the translucent SelectionFill accent are pre-composited via straight
        // alpha-over: interpolate RGB toward SelectionFill by SelectionFill's own alpha, then pin
        // alpha back to opaque.
        var expected = Color.Lerp(tokens.Surface2, tokens.SelectionFill, tokens.SelectionFill.A / 255f).WithAlpha(255);

        var style = item.CurrentBoxStyle;
        Assert.Equal(expected, style.Background);
        Assert.NotEqual(tokens.SelectionFill, style.Background); // distinguishable from active-only
        Assert.NotEqual(tokens.Surface2, style.Background); // distinguishable from plain hover
        Assert.Equal(tokens.Primary.Base, style.BorderColor);
    }

    // ── ON-3: Pagination current-page marker, per variant ──

    [Fact]
    public void Pagination_DefaultCurrent_PaintsSelectionFill_ForegroundBoldLabel()
    {
        var p = new Pagination
        {
            Variant = PaginationVariant.Default,
            TotalPages = 5,
            CurrentPage = 3,
        };
        var ctx = new RecordingDrawingContext();
        p.OnPaintContent(ctx, new Rectangle(0, 0, 400, 40));

        var tokens = ThemeManager.Current;
        Assert.Contains(ctx.Rects, r => r.Op == "FillRoundedRect" && r.Color == tokens.SelectionFill);
        Assert.DoesNotContain(ctx.Rects, r => r.Color == tokens.Primary.Base);
        Assert.Contains(ctx.Texts, t => t.Text == "3" && t.Color == tokens.Foreground && t.FontStyle == 1);
    }

    [Fact]
    public void Pagination_OutlinedCurrent_PaintsPrimaryBorder_TransparentFill_PrimaryBoldLabel()
    {
        var p = new Pagination
        {
            Variant = PaginationVariant.Outlined,
            TotalPages = 5,
            CurrentPage = 3,
        };
        var ctx = new RecordingDrawingContext();
        p.OnPaintContent(ctx, new Rectangle(0, 0, 400, 40));

        var tokens = ThemeManager.Current;
        Assert.Contains(ctx.Rects, r => r.Op == "DrawRoundedRect" && r.Color == tokens.Primary.Base);
        Assert.DoesNotContain(ctx.Rects, r => r.Op == "FillRoundedRectWithBorder"); // dropped Surface2 fill
        Assert.Contains(ctx.Texts, t => t.Text == "3" && t.Color == tokens.Primary.Base && t.FontStyle == 1);
    }

    [Fact]
    public void Pagination_FilledCurrent_StaysSolidPrimary_OnColorBoldLabel()
    {
        var p = new Pagination
        {
            Variant = PaginationVariant.Filled,
            TotalPages = 5,
            CurrentPage = 3,
        };
        var ctx = new RecordingDrawingContext();
        p.OnPaintContent(ctx, new Rectangle(0, 0, 400, 40));

        var tokens = ThemeManager.Current;
        Assert.Contains(ctx.Rects, r => r.Op == "FillRoundedRect" && r.Color == tokens.Primary.Base);
        Assert.Contains(ctx.Texts, t => t.Text == "3" && t.Color == tokens.Primary.Foreground && t.FontStyle == 1);
    }

    // ── ON-4: UnderlineTabStripRenderer.PaintLeft active row ──

    private static TabStripRenderContext MakeLeftRc(TabItem[] tabs, Rectangle[] bounds, int activeIndex, int hoverIndex) =>
        new()
        {
            Position = TabPosition.Left,
            StripBounds = new Rectangle(0, 0, 160, 200),
            Tabs = tabs,
            TabBounds = bounds,
            ActiveIndex = activeIndex,
            HoverIndex = hoverIndex,
            FocusIndex = -1,
            PressedCloseIndex = -1,
            CloseHoverIndex = -1,
            HasKeyboardFocus = false,
            Tokens = ThemeManager.Current,
            Renderer = ThemeRenderer.Instance,
        };

    private static Rectangle[] TwoLeftBounds() => new[] { new Rectangle(0, 0, 160, 32), new Rectangle(0, 32, 160, 32) };

    [Fact]
    public void UnderlineLeft_ActiveRow_PaintsSelectionFillAndPrimaryBorder_NoEdgeRail()
    {
        var tabs = new[] { new TabItem("Overview"), new TabItem("Details") };
        var ctx = new RecordingDrawingContext();
        new UnderlineTabStripRenderer().PaintStrip(ctx, MakeLeftRc(tabs, TwoLeftBounds(), activeIndex: 0, hoverIndex: -1));

        var tokens = ThemeManager.Current;
        Assert.Contains(ctx.Rects, r => r.Op == "FillRoundedRect" && r.Color == tokens.SelectionFill);
        Assert.Contains(ctx.Rects, r => r.Op == "DrawRoundedRect" && r.Color == tokens.Primary.Base);

        // The banned 2px accent rail must be gone.
        Assert.DoesNotContain(ctx.Rects, r => r.Op == "FillRectangle" && r.Color == tokens.Primary.Base && r.W == 2);
    }

    [Fact]
    public void UnderlineLeft_ActiveRow_LabelUsesForeground_NotAccent()
    {
        var tabs = new[] { new TabItem("Overview"), new TabItem("Details") };
        var ctx = new RecordingDrawingContext();
        new UnderlineTabStripRenderer().PaintStrip(ctx, MakeLeftRc(tabs, TwoLeftBounds(), activeIndex: 0, hoverIndex: -1));

        var tokens = ThemeManager.Current;
        Assert.Contains(ctx.Texts, t => t.Text == "Overview" && t.Color == tokens.Foreground);
        Assert.DoesNotContain(ctx.Texts, t => t.Text == "Overview" && t.Color == tokens.Primary.Base);
    }
}
