using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

namespace Darkraise.Win32UI.Tests;

[Collection("ThemeManager")]
public class CollapsibleSummaryTests
{
    private const int ChevronSize = 16;

    public CollapsibleSummaryTests() => ThemeManager.Initialize();

    private static int Header => ThemeManager.Current.Cell;

    private sealed class Probe(int width, int height) : Control
    {
        public Rectangle ArrangedBounds { get; private set; }

        public override Size MeasureOverride(Size available) => new(width, height);

        public override void ArrangeOverride(Rectangle bounds) => ArrangedBounds = bounds;
    }

    private sealed class RelayoutSpyHost : Panel
    {
        public int LayoutCount { get; private set; }

        public override void PerformLayout() => LayoutCount++;
    }

    private static RecordingDrawingContext PaintHeader(Collapsible pane)
    {
        var ctx = new RecordingDrawingContext();
        pane.OnPaintContent(ctx, new Rectangle(0, Header, 300, 0));
        return ctx;
    }

    [Fact]
    public void TheTextSummaryShowsOnlyWhileCollapsed_RightAlignedInForegroundSubtle()
    {
        var pane = new Collapsible
        {
            IsVisualNode = true,
            Title = "Layers",
            HeaderSummary = "3 layers · Sky",
            IsOpen = false,
        };

        var summary = Assert.Single(PaintHeader(pane).Texts, t => t.Text == "3 layers · Sky");
        Assert.Equal(ThemeManager.Current.ForegroundSubtle, summary.Color);
        Assert.Equal(2, summary.HAlign);

        pane.IsOpen = true;
        Assert.DoesNotContain(PaintHeader(pane).Texts, t => t.Text == "3 layers · Sky");
    }

    [Fact]
    public void TheTitleStopsBeforeTheSummary_AndTheSummaryStopsBeforeTheChevron()
    {
        var pane = new Collapsible
        {
            IsVisualNode = true,
            Title = "A long panel title that runs on and on",
            HeaderSummary = "Adds a layer",
            IsOpen = false,
        };

        var ctx = PaintHeader(pane);

        var summary = Assert.Single(ctx.Texts, t => t.Text == "Adds a layer");
        var title = Assert.Single(ctx.Texts, t => t.Text == pane.Title);
        Assert.True(title.X + title.W <= summary.X - ThemeManager.Current.SpacingSm + 0.01f);
        Assert.True(summary.X + summary.W <= 300 - ChevronSize);
    }

    [Fact]
    public void ALongSummaryTakesAtMostHalfTheRoomAfterTheTitleStart()
    {
        var pane = new Collapsible
        {
            IsVisualNode = true,
            Title = "Layers",
            HeaderSummary = new string('x', 200),
            IsOpen = false,
        };

        var summary = Assert.Single(PaintHeader(pane).Texts, t => t.Text.Length == 200);

        Assert.True(summary.W <= 150f);
    }

    [Fact]
    public void CapsDrawsTheTitleUpperCaseAndSpacedAtTheSmallStepInForegroundMuted()
    {
        var tokens = ThemeManager.Current;
        var pane = new Collapsible
        {
            IsVisualNode = true,
            Title = "Layers",
            HeaderStyle = CollapsibleHeaderStyle.Caps,
        };

        var title = Assert.Single(PaintHeader(pane).Texts);

        Assert.Equal("L A Y E R S", title.Text);
        Assert.Equal(tokens.FontSizeSmall, title.FontSize);
        Assert.Equal(tokens.ForegroundMuted, title.Color);
    }

    [Fact]
    public void StandardIsTheDefault_AndDrawsTheTitleAsBefore()
    {
        var tokens = ThemeManager.Current;
        var pane = new Collapsible { IsVisualNode = true, Title = "Layers" };

        var title = Assert.Single(PaintHeader(pane).Texts);

        Assert.Equal(CollapsibleHeaderStyle.Standard, pane.HeaderStyle);
        Assert.Equal("Layers", title.Text);
        Assert.Equal(tokens.FontSizeMd, title.FontSize);
        Assert.Equal(tokens.Foreground, title.Color);
    }

    [Fact]
    public void SettingHeaderStyleOnALivePane_RepaintsItAsCaps_AndTheSameValueDoesNot()
    {
        var pane = new Collapsible { IsVisualNode = true, Title = "Layers" };
        int before = pane.InvalidateCountForTest;

        pane.HeaderStyle = CollapsibleHeaderStyle.Caps;

        Assert.True(pane.InvalidateCountForTest > before, "a new header style must repaint the header");
        Assert.Equal("L A Y E R S", Assert.Single(PaintHeader(pane).Texts).Text);

        int settled = pane.InvalidateCountForTest;
        pane.HeaderStyle = CollapsibleHeaderStyle.Caps;
        Assert.Equal(settled, pane.InvalidateCountForTest);
    }

    [Fact]
    public void SettingHeaderSummaryOnALivePane_RepaintsItAndShowsIt_AndClearingItHidesIt()
    {
        var pane = new Collapsible
        {
            IsVisualNode = true,
            Title = "Layers",
            IsOpen = false,
        };
        int before = pane.InvalidateCountForTest;

        pane.HeaderSummary = "3 layers";

        Assert.True(pane.InvalidateCountForTest > before, "a new summary must repaint the header");
        Assert.Contains(PaintHeader(pane).Texts, t => t.Text == "3 layers");

        int beforeClear = pane.InvalidateCountForTest;
        pane.HeaderSummary = null;

        Assert.True(pane.InvalidateCountForTest > beforeClear, "clearing the summary must repaint the header");
        Assert.DoesNotContain(PaintHeader(pane).Texts, t => t.Text == "3 layers");
    }

    [Fact]
    public void SummaryContent_IsAHitTestTransparentChild_ShownOnlyWhileCollapsed()
    {
        var swatch = new Probe(40, 12);
        var pane = new Collapsible
        {
            IsVisualNode = true,
            Title = "Color",
            IsOpen = false,
            HeaderSummaryContent = swatch,
        };

        Assert.Contains(swatch, pane.Children);
        Assert.False(swatch.IsHitTestVisible);
        Assert.True(swatch.Visible);

        pane.IsOpen = true;
        Assert.False(swatch.Visible);

        pane.IsOpen = false;
        Assert.True(swatch.Visible);
    }

    [Fact]
    public void APressOnAChildOfTheSummaryContent_ReachesTheHeader_AndReplacingTheContentClearsTheFlag()
    {
        var host = new Panel();
        var pane = new Collapsible { Title = "Color", IsOpen = false };
        var summary = new Panel();
        var swatch = new Panel();
        summary.Add(swatch);
        pane.HeaderSummaryContent = summary;
        host.Add(pane);
        host.IsVisualNode = true;
        ContainerControl.PropagateVisualMode(host);

        host.Width = pane.Width = 300;
        host.Height = pane.Height = Header;
        summary.X = 200;
        summary.Y = 4;
        summary.Width = summary.Height = 20;
        swatch.Width = swatch.Height = 20;

        Assert.Same(pane, HitTestEngine.HitTest(host, 210, 10));

        pane.HeaderSummaryContent = new Probe(10, 10);

        Assert.False(summary.IsHitTestTransparent);
    }

    [Fact]
    public void ReplacingTheSummaryContent_HandsTheOldControlBackAsItWasGiven()
    {
        var pane = new Collapsible { Title = "Color" }; // open, so the summary content is hidden
        var first = new Probe(10, 10);
        var keptOff = new Probe(10, 10) { IsHitTestVisible = false, Visible = false };

        pane.HeaderSummaryContent = first;
        Assert.False(first.Visible);
        Assert.False(first.IsHitTestVisible);

        pane.HeaderSummaryContent = keptOff;
        Assert.False(first.IsDisposed);
        Assert.Null(first.Parent);
        Assert.True(first.Visible);
        Assert.True(first.IsHitTestVisible);
        Assert.False(first.IsHitTestTransparent);

        pane.IsOpen = false;
        Assert.True(keptOff.Visible); // shown while collapsed

        pane.HeaderSummaryContent = null;
        Assert.False(keptOff.IsDisposed);
        Assert.False(keptOff.Visible);
        Assert.False(keptOff.IsHitTestVisible);
        Assert.False(keptOff.IsHitTestTransparent);
    }

    [Fact]
    public void ClearingTheSummaryContent_RestoresAHitTestTransparentFlagItCameWith()
    {
        var pane = new Collapsible { Title = "Color" };
        var transparent = new Probe(10, 10) { IsHitTestTransparent = true };

        pane.HeaderSummaryContent = transparent;
        pane.HeaderSummaryContent = null;

        Assert.True(transparent.IsHitTestTransparent);
    }

    [Fact]
    public void SummaryContent_IsSeatedInTheHeaderStrip_InboardOfTheChevron_AndBoundsTheTitle()
    {
        var swatch = new Probe(40, 12);
        var pane = new Collapsible
        {
            IsVisualNode = true,
            Width = 300,
            Height = Header,
            Title = "Color",
            HeaderSummary = "ignored while content is set",
            IsOpen = false,
            HeaderSummaryContent = swatch,
        };

        pane.PerformLayout();

        var seat = swatch.ArrangedBounds;
        Assert.Equal(40, seat.Width);
        Assert.True(seat.Y >= 0 && seat.Y + seat.Height <= Header);
        Assert.True(seat.X + seat.Width <= 300 - ChevronSize - ThemeManager.Current.SpacingSm);
        var ctx = PaintHeader(pane);
        var title = Assert.Single(ctx.Texts);
        Assert.Equal("Color", title.Text);
        Assert.True(title.X + title.W <= seat.X - ThemeManager.Current.SpacingSm + 0.01f);
    }

    [Fact]
    public void SummaryContent_SitsInboardOfTheHeaderActions()
    {
        var actions = new Probe(48, 16);
        var swatch = new Probe(40, 12);
        var pane = new Collapsible
        {
            IsVisualNode = true,
            Width = 300,
            Height = Header,
            Title = "Color",
            IsOpen = false,
            HeaderActions = actions,
            HeaderSummaryContent = swatch,
        };

        pane.PerformLayout();

        Assert.True(swatch.ArrangedBounds.X + swatch.ArrangedBounds.Width <= actions.ArrangedBounds.X);
    }

    [Fact]
    public void SettingSummaryContent_RelayoutsTheRenderHost_AndReplacingItRemovesTheOld()
    {
        var spy = new RelayoutSpyHost();
        var pane = new Collapsible { Title = "Color", IsOpen = false };
        spy.Add(pane);
        pane.IsVisualNode = true;
        int before = spy.LayoutCount;

        var first = new Probe(40, 12);
        pane.HeaderSummaryContent = first;
        Assert.True(spy.LayoutCount > before, "a new summary child changes the header's arrangement");

        var second = new Probe(20, 12);
        pane.HeaderSummaryContent = second;
        Assert.DoesNotContain(first, pane.Children);
        Assert.Contains(second, pane.Children);
    }
}
