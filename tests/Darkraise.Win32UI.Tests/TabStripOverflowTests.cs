namespace Darkraise.Win32UI.Tests;

using Darkraise.Win32UI.Controls.Tabs;
using Darkraise.Win32UI.Controls.Tabs.Input;
using Darkraise.Win32UI.Controls.Tabs.Rendering;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public class TabStripOverflowTests
{
    public TabStripOverflowTests() => ThemeManager.Initialize(AppTheme.Dark, AccentPreset.Blue, SurfacePalette.Neutral);

    static TabStripLayoutResult Layout(
        int tabs,
        int stripWidth,
        int scrollOffset,
        TabOverflowMode overflow = TabOverflowMode.Scroll
    ) =>
        TabStripLayout.ComputeBounds(
            tabs: Enumerable
                .Range(0, tabs)
                .Select(i => new TabItem($"Flow name that is long {i}") { IsClosable = true })
                .ToArray(),
            sizing: TabSizing.Auto,
            overflow: overflow,
            stripBounds: new Rectangle(0, 0, stripWidth, 32),
            scrollOffset: scrollOffset,
            position: TabPosition.Top,
            measureWidth: _ => 160,
            variant: TabVariant.Elevated,
            fixedWidth: 160,
            minTabWidth: 80,
            maxTabWidth: 240,
            dragState: null
        );

    [Theory]
    [InlineData(8, 1200, 0)]
    [InlineData(9, 1200, 0)]
    [InlineData(9, 1200, 70)]
    public void AnOverflowingStrip_ShowsOnlyWholeTabs(int tabs, int width, int scrollOffset)
    {
        var result = Layout(tabs, width, scrollOffset);

        Assert.True(result.OverflowAmount > 0);
        for (var i = result.FirstVisibleIndex; i <= result.LastVisibleIndex; i++)
            Assert.InRange(result.TabBounds[i].X, 0, width - result.TabBounds[i].Width);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(70)]
    public void AnOverflowingMenuStrip_ShowsOnlyWholeTabsClearOfTheMenuChevron(int scrollOffset)
    {
        var result = Layout(9, 1200, scrollOffset, TabOverflowMode.Menu);

        Assert.True(result.OverflowAmount > 0);
        Assert.True(result.LastVisibleIndex >= result.FirstVisibleIndex);
        for (var i = result.FirstVisibleIndex; i <= result.LastVisibleIndex; i++)
            Assert.InRange(result.TabBounds[i].X, 0, 1200 - TabOverflowController.ChevronSize - result.TabBounds[i].Width);
    }

    static TabControl MenuStrip(int tabs)
    {
        var strip = new TabControl
        {
            Width = 1200,
            Height = 200,
            Variant = TabVariant.Underline,
            Sizing = TabSizing.Fixed,
            FixedTabWidth = 160,
            OverflowMode = TabOverflowMode.Menu,
        };
        strip.IsVisualNode = true;
        for (var i = 0; i < tabs; i++)
            strip.AddTab(new TabItem($"Tab {i}") { IsClosable = true });
        return strip;
    }

    [Fact]
    public void TheMenu_ListsATabTheStripCutAtItsEdge()
    {
        var strip = MenuStrip(9);
        strip.PaintContentForTest(new RecordingDrawingContext(), new Rectangle(0, 0, 1200, 200));
        IReadOnlyList<int>? listed = null;
        strip.OverflowMenuInvokedForTests = hidden => listed = hidden;

        strip.SimulateMenuChevronClickForTests(new Rectangle(0, 0, 1200, strip.GetStripHeightForTests()));

        // Tabs 0-6 end at 1120; tab 7 (1120-1280) is cut by the strip's edge and the chevron.
        Assert.Equal([7, 8], listed);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ATabActivatedBeforeItHasBounds_IsBroughtIntoTheStrip(bool paintedBefore)
    {
        var strip = MenuStrip(8);
        if (paintedBefore)
            strip.PaintContentForTest(new RecordingDrawingContext(), new Rectangle(0, 0, 1200, 200));
        strip.AddTab(new TabItem("Tab 8") { IsClosable = true });
        strip.ActiveTabIndex = 8;
        var ctx = new RecordingDrawingContext();

        strip.PaintContentForTest(ctx, new Rectangle(0, 0, 1200, 200));

        Assert.Contains(ctx.Texts, text => text.Text == "Tab 8");
        Assert.DoesNotContain(ctx.Texts, text => text.Text == "Tab 0");
    }

    [Fact]
    public void AMenuStrip_KeepsItsActiveTabInView_FromATabsStart_WhenItNarrows()
    {
        var strip = MenuStrip(9);
        strip.ActiveTabIndex = 8;
        strip.PaintContentForTest(new RecordingDrawingContext(), new Rectangle(0, 0, 1200, 200));
        strip.Width = 700;
        strip.PerformLayout();
        var ctx = new RecordingDrawingContext();

        strip.PaintContentForTest(ctx, new Rectangle(0, 0, 700, 200));

        // 676 px left of the chevron hold four 160 px tabs; the first starts at the strip's edge, with no blank lead.
        Assert.Equal(
            ["Tab 5", "Tab 6", "Tab 7", "Tab 8"],
            ctx.Texts.Select(text => text.Text).Where(text => text.StartsWith("Tab ", StringComparison.Ordinal))
        );
        var first = ctx.Texts.First(text => text.Text == "Tab 5");
        Assert.InRange(first.X, 0, 60);
    }

    [Fact]
    public void AShortClosableLabel_KeepsItsWholeWidth_BesideLongOnes()
    {
        static float RoomOf(int longTabs)
        {
            var strip = new TabControl
            {
                Width = 1200,
                Height = 200,
                Variant = TabVariant.Underline,
                OverflowMode = TabOverflowMode.Menu,
            };
            strip.IsVisualNode = true;
            for (var i = 0; i < longTabs; i++)
                strip.AddTab(new TabItem($"a-long-flow-name-number-{i}") { IsClosable = true });
            strip.AddTab(new TabItem("code-001") { IsClosable = true });
            strip.ActiveTabIndex = longTabs;
            var ctx = new RecordingDrawingContext();
            strip.PaintContentForTest(ctx, new Rectangle(0, 0, 1200, 200));
            return ctx.Texts.Single(text => text.Text == "code-001").W;
        }

        Assert.True(RoomOf(9) >= RoomOf(0) - 0.5f, $"{RoomOf(9)} px beside nine long tabs, {RoomOf(0)} px alone");
    }

    [Fact]
    public void AClosableTabsLabel_KeepsEightCharacters()
    {
        var tab = new TabItem("Quarterly invoice export") { IsClosable = true };

        var (text, trimmed) = TabControl.FitHeader(tab, room: 10f, measure: s => s.Length * 7f);

        Assert.Equal("Quarterl…", text);
        Assert.True(trimmed);
    }

    [Fact]
    public void ATrimmedTabWithoutATooltip_ShowsItsHeaderAsTheTooltip()
    {
        var tabs = new TabControl();
        tabs.AddTab(new TabItem("Quarterly invoice export"));
        tabs.AddTab(new TabItem("Two"));
        tabs.ForceStripLayoutForTest();
        tabs.SetTrimmedForTest(0, true);
        var bounds = tabs.TabBoundsForTest[0];

        tabs.OnMouseMoveForTest(bounds.X + bounds.Width / 2, bounds.Y + bounds.Height / 2);

        Assert.True(tabs.IsHeaderTrimmed(0));
        Assert.Equal("Quarterly invoice export", tabs.TooltipForTest?.Text);
    }
}
