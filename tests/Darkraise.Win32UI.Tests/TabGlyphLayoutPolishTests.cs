using Darkraise.Win32UI.Controls.Tabs;
using Darkraise.Win32UI.Controls.Tabs.Rendering;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;
using Xunit;

namespace Darkraise.Win32UI.Tests;

[Collection("ThemeManager")]
public class TabGlyphLayoutPolishTests
{
    public TabGlyphLayoutPolishTests() => ThemeManager.Initialize();

    private static RecordingDrawingContext Paint(TabItem item, int width = 200)
    {
        var ctx = new RecordingDrawingContext();
        var t = ThemeManager.Current;
        TabGlyphLayout.PaintHeaderContent(
            ctx,
            item,
            new Rectangle(0, 0, width, 32),
            horizontalPadding: 12,
            t,
            ThemeRenderer.Instance,
            t.Foreground,
            t.Foreground,
            t.ForegroundMuted,
            t.Primary.Base,
            t.Primary.Foreground,
            t.FontWeightNormal
        );
        return ctx;
    }

    [Fact]
    public void TheTitleIsTrimmedWithAnEllipsis()
    {
        var ctx = Paint(new TabItem("a-very-long-file-name-that-will-not-fit-in-the-tab.dfp"), width: 120);
        var title = Assert.Single(ctx.Texts, t => t.Text.StartsWith("a-very-long", StringComparison.Ordinal));
        Assert.True(title.Trim);
    }

    [Fact]
    public void ADotBadgeReservesOnlyTheDot()
    {
        var item = new TabItem("A") { Badge = "●", BadgeStyle = TabBadgeStyle.Dot };
        var parts = TabGlyphLayout.Compute(new Rectangle(0, 0, 200, 32), item, horizontalPadding: 12, measuredBadgeTextWidth: 30);
        Assert.Equal(TabGlyphLayout.BadgeDotSize, parts.BadgeRect.Width);
        Assert.Equal(TabGlyphLayout.BadgeDotSize, parts.BadgeRect.Height);
    }

    [Fact]
    public void ADotBadgePaintsACircleAndNoText()
    {
        var ctx = Paint(new TabItem("A") { Badge = "●", BadgeStyle = TabBadgeStyle.Dot });
        Assert.DoesNotContain(ctx.Texts, t => t.Text == "●");
        Assert.Contains(ctx.Rects, r => r.Op == "FillEllipse" && r.W == TabGlyphLayout.BadgeDotSize);
    }

    [Fact]
    public void APillBadgeIsUnchanged()
    {
        var item = new TabItem("A") { Badge = "12" };
        var parts = TabGlyphLayout.Compute(new Rectangle(0, 0, 200, 32), item, horizontalPadding: 12, measuredBadgeTextWidth: 30);
        Assert.Equal(30 + TabGlyphLayout.BadgeTextPadding, parts.BadgeRect.Width);
    }
}
