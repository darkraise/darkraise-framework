namespace Darkraise.Win32UI.Tests;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Controls.Scrolling;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public class SidebarTests
{
    public SidebarTests()
    {
        ThemeManager.Initialize(AppTheme.Dark, AccentPreset.Blue, SurfacePalette.Neutral);
    }

    // ── Active-state label width (bold must not clip) ──

    private static Label FindLabel(Control root)
    {
        if (root is Label l)
            return l;
        if (root is ContainerControl cc)
        {
            foreach (var child in cc.Children)
            {
                try
                {
                    return FindLabel(child);
                }
                catch (InvalidOperationException) { }
            }
        }
        throw new InvalidOperationException("no Label found");
    }

    [Fact]
    public void Item_Activation_WidensLabelForBoldText()
    {
        var item = new SidebarItem(IconKind.House, "Documentation Center");
        var host = new Panel();
        host.Add(item);
        host.IsVisualNode = true;
        ContainerControl.PropagateVisualMode(host);
        host.ArrangeOverride(new Rectangle(0, 0, 240, 40));

        var label = FindLabel(item);
        int regularWidth = label.Width;
        Assert.True(regularWidth > 0);

        item.IsActive = true; // bolds the label — its arranged box must grow

        // In the app the label's relayout request walks to the HWND-backed
        // scroll host; this window-less visual tree has none, so drive the
        // same layout pass explicitly and assert the bold re-measure.
        host.PerformLayout();

        Assert.True(
            label.Width > regularWidth,
            $"bold label should re-measure wider (regular {regularWidth}, bold {label.Width})"
        );
    }

    private sealed class CountingPanel : Panel
    {
        public int Layouts;

        public override void PerformLayout()
        {
            Layouts++;
            base.PerformLayout();
        }
    }

    [Fact]
    public void Item_Activation_RequestsHostRelayout()
    {
        // Non-visual HWND-less host: PerformLayout no-ops, but the call itself
        // is the observable RequestHostLayout contract (the label's FontWeight
        // change must trigger a host re-measure, or bold text paints into the
        // regular-weight box and clips).
        var host = new CountingPanel();
        var item = new SidebarItem(IconKind.House, "Documentation Center");
        host.Add(item);
        // Visual item subtree inside a non-visual host — the app's shape, so
        // the label's relayout walk passes through the item to the host.
        item.IsVisualNode = true;
        ContainerControl.PropagateVisualMode(item);

        int baseline = host.Layouts;
        item.IsActive = true;
        Assert.True(host.Layouts > baseline, "activation must request a host relayout for the bolded label");

        int afterActivation = host.Layouts;
        item.IsActive = true; // same value — guarded, no extra relayout
        Assert.Equal(afterActivation, host.Layouts);
    }

    // ── SidebarItem sizing ──

    [Fact]
    public void Item_Expanded_FillsAvailableWidthAtControlHeight()
    {
        var item = new SidebarItem(IconKind.House, "Home");
        var size = item.MeasureOverride(new Size(200, int.MaxValue));
        Assert.Equal(200, size.Width);
        Assert.Equal(ThemeManager.Current.ControlHeight, size.Height);
    }

    [Fact]
    public void Item_Collapsed_MeasuresSquare()
    {
        var item = new SidebarItem(IconKind.House, "Home") { IsCollapsed = true };
        var size = item.MeasureOverride(new Size(200, int.MaxValue));
        Assert.Equal(ThemeManager.Current.ControlHeight, size.Height);
        Assert.Equal(size.Height, size.Width);
    }

    [Fact]
    public void Item_Collapsed_ExplicitHeightKeepsSquare()
    {
        var item = new SidebarItem(IconKind.House, "Home") { Height = 40, IsCollapsed = true };
        var size = item.MeasureOverride(new Size(200, int.MaxValue));
        Assert.Equal(40, size.Height);
        Assert.Equal(40, size.Width);
    }

    [Fact]
    public void Item_CollapseRoundTrip_RestoresFullWidth()
    {
        var item = new SidebarItem(IconKind.House, "Home");
        item.IsCollapsed = true;
        item.IsCollapsed = false;
        var size = item.MeasureOverride(new Size(200, int.MaxValue));
        Assert.Equal(200, size.Width);
    }

    // ── Hug honesty (§13.1, Task 6.6): unbounded measure reports real content width ──

    [Fact]
    public void Item_Expanded_Unbounded_ReportsIconLabelContentWidth()
    {
        var item = new SidebarItem(IconKind.House, "Documentation Center");
        var size = item.MeasureOverride(new Size(int.MaxValue, 200));
        Assert.True(size.Width < int.MaxValue / 2, $"width must be finite, was {size.Width}");

        // Independently derive the expected width via the same StackLayout.Measure the control
        // delegates to (icon + SpacingSm gap + label, insets by the expanded SpacingMd/6 padding)
        // rather than re-encoding the icon/gap/label math by hand.
        var stack = new StackLayout(Orientation.Horizontal, ThemeManager.Current.SpacingSm) { Align = StackAlign.Center };
        var children = new Control[]
        {
            new Icon
            {
                Kind = IconKind.House,
                IconSize = 16,
                IsHitTestVisible = false,
            },
            new Label
            {
                Text = "Documentation Center",
                FontSizeKind = FontSize.Sm,
                IsHitTestVisible = false,
            },
        };
        int expected = stack.Measure(children, new Size(int.MaxValue, 200), item.Padding).Width;

        Assert.Equal(expected, size.Width);
    }

    [Fact]
    public void Item_Collapsed_IgnoresUnboundedWidth_StaysSquare()
    {
        var item = new SidebarItem(IconKind.House, "Documentation Center") { IsCollapsed = true };
        var size = item.MeasureOverride(new Size(int.MaxValue, 200));
        Assert.Equal(ThemeManager.Current.ControlHeight, size.Width);
        Assert.Equal(ThemeManager.Current.ControlHeight, size.Height);
    }

    // ── SidebarItem tooltip ──

    [Fact]
    public void Item_Collapsed_AttachesRightTooltipWithLabel()
    {
        var item = new SidebarItem(IconKind.House, "Home");
        Assert.Null(item.LabelTooltip);

        item.IsCollapsed = true;

        Assert.NotNull(item.LabelTooltip);
        Assert.Equal("Home", item.LabelTooltip!.Text);
        Assert.Equal(PopoverPlacement.Right, item.LabelTooltip.Placement);
        Assert.Same(item, item.LabelTooltip.Target);
        Assert.Equal(TimeSpan.Zero, item.LabelTooltip.OpenDelay);
        // The rail tip anchors to the item's edge, not the cursor, so it aligns to the icon square.
        Assert.False(item.LabelTooltip.AnchorToCursor);
    }

    [Fact]
    public void Item_Expanded_DetachesTooltip()
    {
        var item = new SidebarItem(IconKind.House, "Home");
        item.IsCollapsed = true;
        item.IsCollapsed = false;
        Assert.Null(item.LabelTooltip!.Target);
    }

    [Fact]
    public void Item_LabelChange_UpdatesTooltipTextWhileCollapsed()
    {
        var item = new SidebarItem(IconKind.House, "Home");
        item.IsCollapsed = true;
        item.Label = "Dashboard";
        Assert.Equal("Dashboard", item.LabelTooltip!.Text);
    }

    [Fact]
    public void Item_EmptyLabel_GetsNoTooltip()
    {
        var item = new SidebarItem(IconKind.House, "");
        item.IsCollapsed = true;
        Assert.Null(item.LabelTooltip);
    }

    // ── Sidebar propagation ──

    [Fact]
    public void Sidebar_Collapse_PropagatesToSectionItems()
    {
        var sidebar = new Sidebar();
        var section = sidebar.AddSection("Main");
        var item = section.AddItem(IconKind.House, "Home");

        sidebar.IsCollapsed = true;

        Assert.True(item.IsCollapsed);
        Assert.NotNull(item.LabelTooltip);
        Assert.Same(item, item.LabelTooltip!.Target);
    }

    [Fact]
    public void Sidebar_Collapse_PropagatesToFooterItem()
    {
        var sidebar = new Sidebar();
        var footer = new SidebarItem(IconKind.Settings, "Settings");
        sidebar.Footer = footer;

        sidebar.IsCollapsed = true;

        Assert.True(footer.IsCollapsed);
        Assert.Equal("Settings", footer.LabelTooltip!.Text);
    }

    [Fact]
    public void Sidebar_FooterAssignedWhileCollapsed_InheritsCollapsedState()
    {
        var sidebar = new Sidebar { IsCollapsed = true };
        var footer = new SidebarItem(IconKind.Settings, "Settings");
        sidebar.Footer = footer;

        Assert.True(footer.IsCollapsed);
        Assert.NotNull(footer.LabelTooltip);
    }

    [Fact]
    public void Item_CustomPadding_SurvivesCollapseRoundTrip()
    {
        var item = new SidebarItem(IconKind.House, "Home") { Padding = new Padding(20, 10) };
        item.IsCollapsed = true;
        Assert.Equal(new Padding(0), item.Padding);
        item.IsCollapsed = false;
        Assert.Equal(new Padding(20, 10), item.Padding);
    }

    [Fact]
    public void Sidebar_ButtonFooter_KeepsStretchWhenCollapsed()
    {
        var sidebar = new Sidebar();
        sidebar.Footer = new Button { Text = "Sign out" };

        sidebar.IsCollapsed = true;

        Assert.Equal(StackAlign.Stretch, sidebar.FooterAlignment);
    }

    [Fact]
    public void Sidebar_SidebarItemFooter_CentersOnlyWhileCollapsed()
    {
        var sidebar = new Sidebar();
        sidebar.Footer = new SidebarItem(IconKind.Settings, "Settings");

        sidebar.IsCollapsed = true;
        Assert.Equal(StackAlign.Center, sidebar.FooterAlignment);

        sidebar.IsCollapsed = false;
        Assert.Equal(StackAlign.Stretch, sidebar.FooterAlignment);
    }

    [Fact]
    public void Sidebar_FooterReplacedWhileCollapsed_UpdatesAlignment()
    {
        var sidebar = new Sidebar { IsCollapsed = true };
        sidebar.Footer = new Button { Text = "Sign out" };
        Assert.Equal(StackAlign.Stretch, sidebar.FooterAlignment);

        sidebar.Footer = new SidebarItem(IconKind.Settings, "Settings");
        Assert.Equal(StackAlign.Center, sidebar.FooterAlignment);
    }

    [Fact]
    public void Sidebar_Collapsed_CentersCollapseToggleInTheRail()
    {
        var sidebar = new Sidebar();
        sidebar.IsVisualNode = true;
        ContainerControl.PropagateVisualMode(sidebar); // ctor-time Add ran before visual mode was set
        sidebar.ArrangeOverride(new Rectangle(0, 0, sidebar.Width, 600));

        sidebar.IsCollapsed = true;

        // The strip's right padding reserves the scrollbar lane, so the toggle
        // centers within the lane-reduced width: content spans x = 8 .. Width - 22
        // → toggle X = 8 + (Width - 30 - toggle.Width) / 2
        //            = (Width - StripWidth - toggle.Width) / 2.
        var (strip, toggle) = FindCollapseToggle(sidebar);
        Assert.Equal((sidebar.Width - ScrollbarPainter.StripWidth - toggle.Width) / 2, strip.X + toggle.X);
    }

    [Fact]
    public void Sidebar_Expanded_DocksCollapseToggleRight()
    {
        var sidebar = new Sidebar();
        sidebar.IsVisualNode = true;
        ContainerControl.PropagateVisualMode(sidebar); // ctor-time Add ran before visual mode was set
        sidebar.ArrangeOverride(new Rectangle(0, 0, sidebar.Width, 600));

        sidebar.IsCollapsed = true;
        sidebar.IsCollapsed = false;

        var (strip, toggle) = FindCollapseToggle(sidebar);
        Assert.Equal(sidebar.Width - strip.Padding.Right - toggle.Width, strip.X + toggle.X);
    }

    [Fact]
    public void Sidebar_CollapsedWithOverflow_AlignsToggleBodyAndFooterCenters()
    {
        var sidebar = new Sidebar();
        sidebar.IsVisualNode = true;
        ContainerControl.PropagateVisualMode(sidebar);
        var section = sidebar.AddSection("Main");
        for (int i = 0; i < 12; i++)
            section.AddItem(IconKind.House, $"Item {i}");
        var footer = new SidebarItem(IconKind.Settings, "Settings");
        sidebar.Footer = footer;
        ContainerControl.PropagateVisualMode(sidebar); // late-added children need visual mode too

        // Short rail so the 12-item list overflows and the scrollbar engages.
        sidebar.ArrangeOverride(new Rectangle(0, 0, sidebar.Width, 240));
        sidebar.IsCollapsed = true;

        var (strip, toggle) = FindCollapseToggle(sidebar);
        var item = section.Items.First();
        int toggleCenter = strip.X + toggle.X + toggle.Width / 2;
        int itemCenter = AbsoluteX(item, sidebar) + item.Width / 2;
        int footerCenter = AbsoluteX(footer, sidebar) + footer.Width / 2;

        // All three columns center within the lane-reduced width, so every center
        // sits at (CollapsedWidth - StripWidth) / 2 = (62 - 14) / 2 = 24:
        // body item centers in the 48px scroll viewport; the toggle in the strip's
        // 62 - 8 - 22 content; the footer square in the host's 62 - 4 - 18 content.
        Assert.Equal((sidebar.CollapsedWidth - ScrollbarPainter.StripWidth) / 2, itemCenter);
        Assert.True(Math.Abs(toggleCenter - itemCenter) <= 1, $"toggle {toggleCenter} vs item {itemCenter}");
        Assert.True(Math.Abs(footerCenter - itemCenter) <= 1, $"footer {footerCenter} vs item {itemCenter}");
    }

    // ── Visual separation from the content area ──

    [Fact]
    public void SidebarSurface_DiffersFromContentBackground_InBothModes()
    {
        try
        {
            ThemeManager.SetTheme(AppTheme.Dark);
            Assert.NotEqual(ThemeManager.Current.SurfaceBase, ThemeManager.Current.SurfaceSidebar);
            ThemeManager.SetTheme(AppTheme.Light);
            Assert.NotEqual(ThemeManager.Current.SurfaceBase, ThemeManager.Current.SurfaceSidebar);
        }
        finally
        {
            ThemeManager.SetTheme(AppTheme.Dark); // restore this class's ctor default
        }
    }

    [Fact]
    public void Sidebar_PaintsRightEdgeDividerAtItsCurrentWidth()
    {
        var sidebar = new Sidebar();
        sidebar.IsVisualNode = true;
        ContainerControl.PropagateVisualMode(sidebar);
        sidebar.ArrangeOverride(new Rectangle(0, 0, sidebar.Width, 600));

        var ctx = new RecordingDrawingContext();
        Darkraise.Win32UI.Graphics.VisualTreeRenderer.Render(sidebar, ctx, sidebar.Width, 600);

        var border = ThemeManager.Current.Border;
        var divider = ctx.Rects.First(r =>
            r.Op == "DrawLine"
            && r.W == 0
            && r.H == 600
            && r.Color.R == border.R
            && r.Color.G == border.G
            && r.Color.B == border.B
        );
        Assert.Equal(sidebar.Width - 0.5f, divider.X, 1);
    }

    // ── Collapse/expand width transition ──

    [Fact]
    public void Sidebar_CollapseTransition_KeepsRowsAndFadesLabelsOut()
    {
        var (sidebar, item) = AnimatedSidebar();

        sidebar.IsCollapsed = true;

        // Rows stay expanded-form while the edge slides; labels fade, not hide.
        Assert.False(item.IsCollapsed);
        Assert.Equal(256, sidebar.Width);

        var fx = (Darkraise.Win32UI.Graphics.IFrameTickable)sidebar;
        fx.OnFrameTick(120f); // half of 240ms -> eased Entrance(0.5) (Sidebar is a plain tween, not a §7 overlay exit)
        float eased = Easing.Entrance(0.5f);
        Assert.Equal(256 + (int)MathF.Round((62 - 256) * eased), sidebar.Width);
        Assert.False(item.IsCollapsed);
        Assert.Equal(1f - eased, item.LabelFadeForTests, 3);

        fx.OnFrameTick(120f); // completion: square swap happens here
        Assert.Equal(62, sidebar.Width);
        Assert.True(item.IsCollapsed);
        Assert.Equal(0f, item.LabelFadeForTests); // collapsed labels settle hidden (the title keeps its space)
    }

    [Fact]
    public void Sidebar_ExpandTransition_RestoresRowsUpFrontAndFadesLabelsIn()
    {
        var (sidebar, item) = AnimatedSidebar();
        var fx = (Darkraise.Win32UI.Graphics.IFrameTickable)sidebar;
        sidebar.IsCollapsed = true;
        fx.OnFrameTick(240f); // settle collapsed
        Assert.Equal(62, sidebar.Width);

        sidebar.IsCollapsed = false;

        // Rows return immediately so the icon column stays put; labels start transparent.
        Assert.False(item.IsCollapsed);
        Assert.Equal(0f, item.LabelFadeForTests);

        fx.OnFrameTick(120f);
        Assert.InRange(sidebar.Width, 63, 255);
        Assert.Equal(Easing.Entrance(0.5f), item.LabelFadeForTests, 3);

        fx.OnFrameTick(120f);
        Assert.Equal(256, sidebar.Width);
        Assert.Equal(1f, item.LabelFadeForTests);
    }

    [Fact]
    public void Sidebar_ReversedMidTransition_RetargetsFromCurrentWidth()
    {
        var (sidebar, item) = AnimatedSidebar();
        var fx = (Darkraise.Win32UI.Graphics.IFrameTickable)sidebar;
        sidebar.IsCollapsed = true;
        fx.OnFrameTick(120f); // mid-collapse at width 86
        int midWidth = sidebar.Width;

        sidebar.IsCollapsed = false; // reverse mid-flight

        Assert.Equal(midWidth, sidebar.Width); // retarget starts where the rail is now
        fx.OnFrameTick(240f);
        Assert.Equal(256, sidebar.Width);
        Assert.False(item.IsCollapsed);
        Assert.Equal(1f, item.LabelFadeForTests);
    }

    [Fact]
    public void Sidebar_ReversedBeforeFirstTick_CancelsTheStaleAnimation()
    {
        var (sidebar, item) = AnimatedSidebar();
        var fx = (Darkraise.Win32UI.Graphics.IFrameTickable)sidebar;

        sidebar.IsCollapsed = true; // arms the tween toward 48; width still 256
        sidebar.IsCollapsed = false; // snap path (width already at target) must cancel it

        fx.OnFrameTick(120f); // a straggler tick must be a no-op
        Assert.Equal(256, sidebar.Width);
        Assert.False(item.IsCollapsed);
        Assert.Equal(1f, item.LabelFadeForTests);
    }

    [Fact]
    public void Sidebar_ReversedMidFade_ContinuesFromCurrentOpacity()
    {
        var (sidebar, item) = AnimatedSidebar();
        var fx = (Darkraise.Win32UI.Graphics.IFrameTickable)sidebar;
        float eased = Easing.Entrance(0.5f);
        float fadeAfterFirstTick = 1f - eased;

        sidebar.IsCollapsed = true;
        fx.OnFrameTick(120f);
        Assert.Equal(fadeAfterFirstTick, item.LabelFadeForTests, 3);

        sidebar.IsCollapsed = false; // reverse: fade resumes from fadeAfterFirstTick, no snap to 0

        Assert.Equal(fadeAfterFirstTick, item.LabelFadeForTests, 3);
        // Each toggle is its own fresh 0..1 tween (Sidebar is a plain tween, not a §7 overlay exit —
        // both directions share the same Entrance-family curve), so the second tick reuses the same
        // eased value: fadeAfterFirstTick + (1 - fadeAfterFirstTick) * eased = (1 - eased) + eased^2.
        fx.OnFrameTick(120f);
        Assert.Equal(fadeAfterFirstTick + eased * eased, item.LabelFadeForTests, 3);
        fx.OnFrameTick(120f);
        Assert.Equal(1f, item.LabelFadeForTests);
    }

    [Fact]
    public void Sidebar_TitledSection_PreservesTitleSpace_ItemDoesNotMove()
    {
        var (sidebar, item) = AnimatedSidebar(); // section titled "Main"
        int expandedY = AbsoluteY(item, sidebar);

        sidebar.IsCollapsed = true;
        ((Darkraise.Win32UI.Graphics.IFrameTickable)sidebar).OnFrameTick(240f); // settle collapsed
        Assert.True(item.IsCollapsed);

        // The section title keeps its vertical footprint when collapsed (only its text fades),
        // so the first item stays at exactly the same Y — no hop on toggle.
        Assert.Equal(expandedY, AbsoluteY(item, sidebar));
    }

    [Fact]
    public void Sidebar_TitledSection_RowDoesNotMoveVerticallyDuringCollapse()
    {
        var (sidebar, item) = AnimatedSidebar(); // section titled "Main"
        var fx = (Darkraise.Win32UI.Graphics.IFrameTickable)sidebar;
        int startY = AbsoluteY(item, sidebar);

        sidebar.IsCollapsed = true;
        int prevY = AbsoluteY(item, sidebar);
        Assert.Equal(startY, prevY); // nothing moves before the first tick

        int maxDelta = 0;
        for (int i = 0; i < 10; i++)
        {
            fx.OnFrameTick(25f);
            int y = AbsoluteY(item, sidebar);
            maxDelta = Math.Max(maxDelta, Math.Abs(y - prevY));
            prevY = y;
        }

        // The title's space is reserved (not reclaimed), so the row never moves vertically.
        Assert.True(maxDelta <= 1, $"row moved {maxDelta}px vertically during collapse");
        Assert.Equal(startY, prevY);
    }

    private static int AbsoluteY(Control control, Control root)
    {
        int y = 0;
        for (Control? c = control; c is not null && c != root; c = c.Parent)
            y += c.Y;
        return y;
    }

    [Fact]
    public void Sidebar_WithoutScheduler_SnapsInstantly()
    {
        var sidebar = new Sidebar();
        var section = sidebar.AddSection("Main");
        var item = section.AddItem(IconKind.House, "Home");

        sidebar.IsCollapsed = true;

        Assert.Equal(62, sidebar.Width);
        Assert.True(item.IsCollapsed);

        sidebar.IsCollapsed = false;
        Assert.Equal(256, sidebar.Width);
        Assert.False(item.IsCollapsed);
        Assert.Equal(1f, item.LabelFadeForTests);
    }

    [Fact]
    public void Sidebar_IconColumn_StaysStaticThroughTheTransition()
    {
        var (sidebar, item) = AnimatedSidebar();
        // Expanded row: section inset + item left padding + half the 16px icon.
        int expandedIconCenter = AbsoluteX(item, sidebar) + item.Padding.Left + 8;

        sidebar.IsCollapsed = true;
        var fx = (Darkraise.Win32UI.Graphics.IFrameTickable)sidebar;
        fx.OnFrameTick(120f);
        int midIconCenter = AbsoluteX(item, sidebar) + item.Padding.Left + 8; // still row-form

        fx.OnFrameTick(120f);
        int collapsedIconCenter = AbsoluteX(item, sidebar) + item.Width / 2; // centered square

        Assert.Equal(expandedIconCenter, midIconCenter);
        Assert.Equal(expandedIconCenter, collapsedIconCenter);
        // The icon centers in the lane-reduced viewport: (62 - 14) / 2 = 24.
        Assert.Equal((sidebar.CollapsedWidth - ScrollbarPainter.StripWidth) / 2, collapsedIconCenter);
    }

    [Fact]
    public void Sidebar_PaintsDividerAboveTheFooter()
    {
        var sidebar = new Sidebar();
        sidebar.IsVisualNode = true;
        ContainerControl.PropagateVisualMode(sidebar);
        var footer = new SidebarItem(IconKind.Settings, "Settings");
        sidebar.Footer = footer;
        ContainerControl.PropagateVisualMode(sidebar);
        sidebar.ArrangeOverride(new Rectangle(0, 0, sidebar.Width, 600));

        var ctx = new RecordingDrawingContext();
        Darkraise.Win32UI.Graphics.VisualTreeRenderer.Render(sidebar, ctx, sidebar.Width, 600);

        var footerHost = (Panel)footer.Parent!;
        var border = ThemeManager.Current.Border;
        var divider = ctx.Rects.First(r =>
            r.Op == "DrawLine"
            && r.H == 0
            && r.W == sidebar.Width
            && r.Color.R == border.R
            && r.Color.G == border.G
            && r.Color.B == border.B
        );
        Assert.Equal(footerHost.Y - 0.5f, divider.Y, 1);
    }

    private static (Sidebar Sidebar, SidebarItem Item) AnimatedSidebar()
    {
        var sidebar = new Sidebar { ForceAnimateForTests = true };
        sidebar.IsVisualNode = true;
        ContainerControl.PropagateVisualMode(sidebar);
        var section = sidebar.AddSection("Main");
        var item = section.AddItem(IconKind.House, "Home");
        sidebar.ArrangeOverride(new Rectangle(0, 0, sidebar.Width, 600));
        return (sidebar, item);
    }

    private static int AbsoluteX(Control control, Control root)
    {
        int x = 0;
        for (Control? c = control; c is not null && c != root; c = c.Parent)
            x += c.X;
        return x;
    }

    private static (Panel Strip, SidebarCollapseButton Toggle) FindCollapseToggle(Sidebar sidebar)
    {
        foreach (var child in sidebar.Children)
            if (child is Panel strip)
                foreach (var grand in strip.Children)
                    if (grand is SidebarCollapseButton toggle)
                        return (strip, toggle);
        throw new Xunit.Sdk.XunitException("Collapse toggle not found in the sidebar tree.");
    }

    [Fact]
    public void Sidebar_Header_SitsLeftOfToggle_WhenExpanded()
    {
        var sidebar = new Sidebar();
        sidebar.IsVisualNode = true;
        ContainerControl.PropagateVisualMode(sidebar);
        var header = new Label { Text = "Acme" };
        sidebar.Header = header;
        sidebar.ArrangeOverride(new Rectangle(0, 0, sidebar.Width, 600));

        Assert.Same(header, sidebar.Header);
        Assert.True(header.Parent!.Visible); // the header slot is shown
        var (_, toggle) = FindCollapseToggle(sidebar);
        Assert.True(AbsoluteX(header, sidebar) < AbsoluteX(toggle, sidebar)); // header is left of the toggle
    }

    [Fact]
    public void Sidebar_Header_HiddenWhenCollapsed_ToggleRemains()
    {
        var sidebar = new Sidebar();
        var header = new Label { Text = "Acme" };
        sidebar.Header = header;
        Assert.True(header.Parent!.Visible);

        sidebar.IsCollapsed = true;

        Assert.False(header.Parent!.Visible); // header content hidden in collapsed mode
        var (_, toggle) = FindCollapseToggle(sidebar);
        Assert.True(toggle.Visible); // only the toggle remains
    }

    [Fact]
    public void Sidebar_Header_ReshownAfterExpand()
    {
        var sidebar = new Sidebar();
        var header = new Label { Text = "Acme" };
        sidebar.Header = header;
        sidebar.IsCollapsed = true;
        Assert.False(header.Parent!.Visible);

        sidebar.IsCollapsed = false;
        Assert.True(header.Parent!.Visible); // returns when expanded again
    }

    [Fact]
    public void Sidebar_Expand_DetachesItemTooltips()
    {
        var sidebar = new Sidebar();
        var section = sidebar.AddSection("Main");
        var item = section.AddItem(IconKind.House, "Home");

        sidebar.IsCollapsed = true;
        sidebar.IsCollapsed = false;

        Assert.False(item.IsCollapsed);
        Assert.Null(item.LabelTooltip!.Target);
    }

    // ── Reduced motion (Task 5.3, M-27): TransitionDuration's read point clamps via MotionSettings ──

    [Fact]
    public void FrameTick_CollapsingMidFlight_SettlesOneTickAfterAnimationsAreDisabled()
    {
        var (sidebar, _) = AnimatedSidebar();
        var fx = (IFrameTickable)sidebar;

        sidebar.IsCollapsed = true;
        fx.OnFrameTick(120f); // half of 240ms
        Assert.NotEqual(62, sidebar.Width);

        using var scope = new MotionSettingsScope(false); // OS animations turned off mid-flight
        fx.OnFrameTick(1f); // TransitionDuration now reads 0 live — one more tick settles fully
        Assert.Equal(62, sidebar.Width);
    }

    // ── Section label typography (navigation.md Anatomy) ──

    [Fact]
    public void Section_Label_RendersAsAuthored_CaptionSubtle()
    {
        // navigation.md:33: "Section label: Caption 11px, weight 600, `ForegroundSubtle`, sentence
        // case" — the label renders the authored string verbatim; an ALL-CAPS transform forces a
        // casing §4 bans outside Kbd (the DataGrid header ruling applies here identically).
        var section = new SidebarSection("Recent projects");
        var label = FindLabel(section);

        Assert.Equal("Recent projects", label.Text);
        Assert.DoesNotContain("RECENT PROJECTS", label.Text);
        Assert.Equal(FontSize.Caption, label.FontSizeKind);
        Assert.Equal(ThemeColor.Subtle, label.TextColor);
        Assert.Equal(ThemeManager.Current.FontWeightBold, label.FontWeight); // 600 semibold
    }

    [Fact]
    public void Section_TitleSetter_KeepsAuthoredCasing()
    {
        var section = new SidebarSection("Main");
        section.Title = "Pinned files";
        Assert.Equal("Pinned files", FindLabel(section).Text);
    }

    // ── Rail chrome: icon size, the reserved scrollbar lane, and a header that survives collapse ──

    [Fact]
    public void Item_IconSize_DefaultsToSixteenAndIsSettable()
    {
        var item = new SidebarItem(IconKind.House, "Files");
        Assert.Equal(16f, item.IconSize);

        item.IconSize = 20f;
        Assert.Equal(20f, item.IconSize);
        Assert.Equal(20f, FindIcon(item).IconSize);
    }

    [Fact]
    public void Sidebar_ReservesTheScrollbarLaneByDefault()
    {
        var sidebar = new Sidebar();
        Assert.True(sidebar.ReserveScrollbarLane);

        var (strip, _) = FindCollapseToggle(sidebar);
        Assert.Equal(ThemeManager.Current.SpacingSm + ScrollbarPainter.StripWidth, strip.Padding.Right);
    }

    [Fact]
    public void Sidebar_LaneOff_CentersTheCollapsedToggleInTheFullWidth()
    {
        var sidebar = new Sidebar { ReserveScrollbarLane = false };
        sidebar.IsVisualNode = true;
        ContainerControl.PropagateVisualMode(sidebar);
        sidebar.ArrangeOverride(new Rectangle(0, 0, sidebar.Width, 600));

        sidebar.IsCollapsed = true;

        // No dead lane on the right, so the gap either side of the toggle is equal.
        var (strip, toggle) = FindCollapseToggle(sidebar);
        int left = strip.X + toggle.X;
        Assert.Equal(sidebar.Width - left - toggle.Width, left);
    }

    [Fact]
    public void Sidebar_LaneOff_CentersACollapsedFooterItemInTheFullWidth()
    {
        var sidebar = new Sidebar { ReserveScrollbarLane = false };
        sidebar.IsVisualNode = true;
        var footer = new SidebarItem(IconKind.Settings, "Settings");
        sidebar.Footer = footer;
        ContainerControl.PropagateVisualMode(sidebar);
        sidebar.IsCollapsed = true;
        sidebar.ArrangeOverride(new Rectangle(0, 0, sidebar.Width, 600));

        var host = (Panel)footer.Parent!;
        int left = host.X + footer.X;
        Assert.Equal(sidebar.Width - left - footer.Width, left);
    }

    [Fact]
    public void Sidebar_LaneOn_LeavesACollapsedFooterItemOffCentre()
    {
        // The behaviour the opt-out exists to escape: the reserved lane pushes the square left.
        var sidebar = new Sidebar();
        sidebar.IsVisualNode = true;
        var footer = new SidebarItem(IconKind.Settings, "Settings");
        sidebar.Footer = footer;
        ContainerControl.PropagateVisualMode(sidebar);
        sidebar.IsCollapsed = true;
        sidebar.ArrangeOverride(new Rectangle(0, 0, sidebar.Width, 600));

        var host = (Panel)footer.Parent!;
        int left = host.X + footer.X;
        Assert.True(sidebar.Width - left - footer.Width > left);
    }

    [Fact]
    public void Sidebar_Header_HiddenWhenCollapsed_ByDefault()
    {
        var sidebar = new Sidebar();
        var header = new Label { Text = "Hangar" };
        sidebar.Header = header;
        Assert.False(sidebar.ShowHeaderWhenCollapsed);
        Assert.True(header.Parent!.Visible);

        sidebar.IsCollapsed = true;
        Assert.False(header.Parent!.Visible);
    }

    [Fact]
    public void Sidebar_HeaderOptedIn_SurvivesCollapse()
    {
        var sidebar = new Sidebar { ShowHeaderWhenCollapsed = true };
        var header = new Label { Text = "SR" };
        sidebar.Header = header;

        sidebar.IsCollapsed = true;
        Assert.True(header.Parent!.Visible);

        sidebar.IsCollapsed = false;
        Assert.True(header.Parent!.Visible);
    }

    [Fact]
    public void Sidebar_HeaderOptedInWhileAlreadyCollapsed_AppearsImmediately()
    {
        var sidebar = new Sidebar();
        var header = new Label { Text = "SR" };
        sidebar.Header = header;
        sidebar.IsCollapsed = true;
        Assert.False(header.Parent!.Visible);

        sidebar.ShowHeaderWhenCollapsed = true;
        Assert.True(header.Parent!.Visible);
    }

    [Fact]
    public void Sidebar_HeaderOptedIn_ClearedHeader_HidesTheSlotAgain()
    {
        // The opt-in must not leave an empty slot showing once the header is taken away.
        var sidebar = new Sidebar { ShowHeaderWhenCollapsed = true };
        var header = new Label { Text = "SR" };
        sidebar.Header = header;
        sidebar.IsCollapsed = true;
        var slot = (Panel)header.Parent!;
        Assert.True(slot.Visible);

        sidebar.Header = null;
        Assert.False(slot.Visible);
    }

    [Fact]
    public void Sidebar_EdgeDivider_OnByDefault_AndOptOutIsHonoured()
    {
        var sidebar = new Sidebar();
        Assert.True(sidebar.ShowEdgeDivider);

        sidebar.ShowEdgeDivider = false;
        Assert.False(sidebar.ShowEdgeDivider);
    }

    [Fact]
    public void Sidebar_EdgeDividerOff_PaintsNoRightHairline()
    {
        var sidebar = new Sidebar { ShowEdgeDivider = false };
        var ctx = new RecordingDrawingContext();
        sidebar.OnPaintForeground(ctx, new Rectangle(0, 0, sidebar.Width, 600));

        Assert.DoesNotContain(ctx.Rects, r => r.Op == "DrawLine" && r.W == 0f);
    }

    [Fact]
    public void Sidebar_EdgeDividerOn_PaintsTheRightHairline()
    {
        var sidebar = new Sidebar();
        var ctx = new RecordingDrawingContext();
        sidebar.OnPaintForeground(ctx, new Rectangle(0, 0, sidebar.Width, 600));

        // A zero-width DrawLine down the last pixel column is the hairline.
        Assert.Contains(ctx.Rects, r => r.Op == "DrawLine" && r.W == 0f && r.X == sidebar.Width - 0.5f);
    }

    [Fact]
    public void Sidebar_FooterDivider_OnByDefault_AndOptOutIsHonoured()
    {
        var sidebar = new Sidebar();
        Assert.True(sidebar.ShowFooterDivider);

        sidebar.ShowFooterDivider = false;
        Assert.False(sidebar.ShowFooterDivider);
    }

    [Fact]
    public void Sidebar_FooterDividerOn_PaintsTheHairlineAboveTheFooter()
    {
        var sidebar = new Sidebar { Footer = new SidebarItem(IconKind.Settings, "Settings") };
        sidebar.ArrangeOverride(new Rectangle(0, 0, sidebar.Width, 600));
        var ctx = new RecordingDrawingContext();
        sidebar.OnPaintForeground(ctx, new Rectangle(0, 0, sidebar.Width, 600));

        // A zero-height DrawLine spanning the full width is the footer hairline.
        Assert.Contains(ctx.Rects, r => r.Op == "DrawLine" && r.H == 0f && r.W == sidebar.Width);
    }

    [Fact]
    public void Sidebar_FooterDividerOff_PaintsNoHairlineAboveTheFooter()
    {
        var sidebar = new Sidebar { Footer = new SidebarItem(IconKind.Settings, "Settings"), ShowFooterDivider = false };
        sidebar.ArrangeOverride(new Rectangle(0, 0, sidebar.Width, 600));
        var ctx = new RecordingDrawingContext();
        sidebar.OnPaintForeground(ctx, new Rectangle(0, 0, sidebar.Width, 600));

        Assert.DoesNotContain(ctx.Rects, r => r.Op == "DrawLine" && r.H == 0f && r.W == sidebar.Width);
    }

    [Fact]
    public void Sidebar_HeaderStrip_DefaultsToFortyEightWithSpacingSmInset()
    {
        var sidebar = new Sidebar();
        Assert.Equal(48, sidebar.HeaderStripHeight);
        Assert.Equal(new Padding(ThemeManager.Current.SpacingSm), sidebar.HeaderPadding);

        var (strip, _) = FindCollapseToggle(sidebar);
        Assert.Equal(48, strip.Height);
        Assert.Equal(ThemeManager.Current.SpacingSm, strip.Padding.Left);
    }

    [Fact]
    public void Sidebar_HeaderPadding_IsWhatTheStripInsetsBy()
    {
        var sidebar = new Sidebar { ReserveScrollbarLane = false, HeaderPadding = new Padding(4) };
        var (strip, _) = FindCollapseToggle(sidebar);

        Assert.Equal(new Padding(4), strip.Padding);
    }

    [Fact]
    public void Sidebar_HeaderPadding_KeepsTheScrollbarLaneOutsideIt()
    {
        // The lane is added to the authored right inset, never folded into it, so the two stay
        // independent: turning the lane off must restore exactly what was authored.
        var sidebar = new Sidebar { HeaderPadding = new Padding(4) };
        var (strip, _) = FindCollapseToggle(sidebar);
        Assert.Equal(4 + ScrollbarPainter.StripWidth, strip.Padding.Right);

        sidebar.ReserveScrollbarLane = false;
        Assert.Equal(4, strip.Padding.Right);
    }

    [Fact]
    public void Sidebar_HeaderStripHeight_IsHonouredInEitherOrder()
    {
        // Set before and after the lane opt-out, because both write the same strip.
        var before = new Sidebar { HeaderStripHeight = 62, ReserveScrollbarLane = false };
        var after = new Sidebar { ReserveScrollbarLane = false, HeaderStripHeight = 62 };

        Assert.Equal(62, FindCollapseToggle(before).Strip.Height);
        Assert.Equal(62, FindCollapseToggle(after).Strip.Height);
    }

    [Fact]
    public void Sidebar_HeaderStrip_LeavesTheRailLessItsPaddingForTheHeader()
    {
        var sidebar = new Sidebar
        {
            ShowCollapseToggle = false,
            ReserveScrollbarLane = false,
            HeaderStripHeight = 62,
            HeaderPadding = new Padding(4),
        };
        sidebar.Header = new Panel();
        sidebar.ShowHeaderWhenCollapsed = true;
        sidebar.IsCollapsed = true;
        sidebar.IsVisualNode = true;
        ContainerControl.PropagateVisualMode(sidebar);
        sidebar.ArrangeOverride(new Rectangle(0, 0, sidebar.Width, 600));

        // A 62px collapsed rail inset by 4 leaves a 54x54 square for a header that fills what it is
        // offered — which is the shape the rail's logo slot depends on.
        var (strip, _) = FindCollapseToggle(sidebar);
        Assert.Equal(sidebar.Width, strip.Width);
        Assert.Equal(54, strip.Width - strip.Padding.Horizontal);
        Assert.Equal(54, strip.Height - strip.Padding.Vertical);
    }

    [Fact]
    public void SidebarSection_RowGap_DefaultsToTwo()
    {
        Assert.Equal(2, new SidebarSection().RowGap);
    }

    [Fact]
    public void SidebarSection_RowGap_SpacesTheRows()
    {
        var sidebar = new Sidebar { ReserveScrollbarLane = false };
        var section = sidebar.AddSection();
        section.RowGap = 8;
        var first = section.AddItem(new SidebarItem(IconKind.House, "Home") { Height = 40 });
        var second = section.AddItem(new SidebarItem(IconKind.Search, "Search") { Height = 40 });
        sidebar.IsCollapsed = true;
        sidebar.IsVisualNode = true;
        ContainerControl.PropagateVisualMode(sidebar);
        sidebar.ArrangeOverride(new Rectangle(0, 0, sidebar.Width, 600));

        Assert.Equal(first.Y + 40 + 8, second.Y);
    }

    private static Icon FindIcon(Control root) => FindIconOrNull(root) ?? throw new Xunit.Sdk.XunitException("no Icon found");

    private static Icon? FindIconOrNull(Control root)
    {
        if (root is Icon icon)
            return icon;
        if (root is ContainerControl cc)
            foreach (var child in cc.Children)
                if (FindIconOrNull(child) is { } found)
                    return found;
        return null;
    }
}
