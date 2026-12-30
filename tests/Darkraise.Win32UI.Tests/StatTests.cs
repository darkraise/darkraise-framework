namespace Darkraise.Win32UI.Tests;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public class StatTests
{
    public StatTests() => ThemeManager.Initialize();

    private static RecordingDrawingContext Render(Stat stat, int w = 200, int h = 140)
    {
        stat.IsVisualNode = true;
        stat.ArrangeOverride(new Rectangle(0, 0, w, h));
        var ctx = new RecordingDrawingContext();
        VisualTreeRenderer.Render(stat, ctx, w, h);
        return ctx;
    }

    [Fact]
    public void NoIcon_StrokesNoIconPath()
    {
        var ctx = Render(new Stat { Label = "Revenue", Value = "$48,290" });
        Assert.DoesNotContain(ctx.Rects, r => r.Op == "StrokePath");
    }

    [Fact]
    public void Icon_WhenSet_StrokesAnIconPath()
    {
        var ctx = Render(
            new Stat
            {
                Label = "Revenue",
                Value = "$48,290",
                Icon = IconKind.DollarSign,
            }
        );
        Assert.Contains(ctx.Rects, r => r.Op == "StrokePath");
    }

    [Fact]
    public void Icon_ShiftsValueTextRight()
    {
        float withoutIcon = ValueText(new Stat { Label = "Revenue", Value = "$48,290" }).X;
        float withIcon = ValueText(
            new Stat
            {
                Label = "Revenue",
                Value = "$48,290",
                Icon = IconKind.DollarSign,
            }
        ).X;
        Assert.True(withIcon > withoutIcon, $"expected the icon to push the value right ({withIcon} > {withoutIcon})");
    }

    [Fact]
    public void Icon_DoesNotChangeMeasuredHeight()
    {
        var stat = new Stat { Label = "Revenue", Value = "$48,290" };
        int withoutIcon = stat.MeasureOverride(new Size(200, 200)).Height;
        stat.Icon = IconKind.DollarSign;
        int withIcon = stat.MeasureOverride(new Size(200, 200)).Height;
        Assert.Equal(withoutIcon, withIcon);
    }

    [Fact]
    public void Caption_WhenSet_IsDrawn()
    {
        var ctx = Render(
            new Stat
            {
                Label = "Revenue",
                Value = "$48,290",
                Caption = "vs last month",
            }
        );
        Assert.Contains(ctx.Texts, t => t.Text == "vs last month");
    }

    [Fact]
    public void Caption_CoexistsWithTrend()
    {
        var ctx = Render(
            new Stat
            {
                Label = "Revenue",
                Value = "$48,290",
                Trend = "+12.5%",
                TrendIsPositive = true,
                Caption = "vs last month",
            }
        );
        Assert.Contains(ctx.Texts, t => t.Text == "+12.5%");
        Assert.Contains(ctx.Texts, t => t.Text == "vs last month");
    }

    [Fact]
    public void Caption_GrowsMeasuredHeight()
    {
        var stat = new Stat { Label = "Revenue", Value = "$48,290" };
        int withoutCaption = stat.MeasureOverride(new Size(200, 200)).Height;
        stat.Caption = "vs last month";
        int withCaption = stat.MeasureOverride(new Size(200, 200)).Height;
        Assert.Equal(withoutCaption + 18, withCaption);
    }

    [Fact]
    public void Caption_UsesMutedColour_NotTrendColour()
    {
        var ctx = Render(
            new Stat
            {
                Label = "Revenue",
                Value = "$48,290",
                Trend = "+12.5%",
                TrendIsPositive = true,
                Caption = "vs last month",
            }
        );
        var captionColor = ctx.Texts.Single(t => t.Text == "vs last month").Color;
        var trendColor = ctx.Texts.Single(t => t.Text == "+12.5%").Color;
        Assert.Equal(ThemeManager.Current.ForegroundMuted, captionColor);
        Assert.NotEqual(trendColor, captionColor);
    }

    [Fact]
    public void Caption_StacksExactlyBelowTrend()
    {
        // Guards the row-advance fix: the Trend row must push y down so the caption sits
        // on its own line below it. Without the advance the two overlap and read as garbage.
        var ctx = Render(
            new Stat
            {
                Label = "Revenue",
                Value = "$48,290",
                Trend = "+12.5%",
                Caption = "vs last month",
            }
        );
        var trend = ctx.Texts.Single(t => t.Text == "+12.5%");
        var caption = ctx.Texts.Single(t => t.Text == "vs last month");
        Assert.Equal(trend.Y + 18, caption.Y);
    }

    [Fact]
    public void Caption_WithoutTrend_SitsDirectlyBelowValue()
    {
        // With no trend row between them the caption must move up by the trend's 18px,
        // not stay pinned to a stale trend-present offset.
        var value = ValueText(new Stat { Value = "$48,290", Caption = "vs last month" });
        var caption = Render(new Stat { Value = "$48,290", Caption = "vs last month" })
            .Texts.Single(t => t.Text == "vs last month");
        Assert.Equal(value.Y + 34, caption.Y);
    }

    [Fact]
    public void EmptyLabel_LeavesNoRowGap()
    {
        // An absent label must not reserve its 20px row — the value moves up to fill it.
        float withLabel = ValueText(new Stat { Label = "Revenue", Value = "$48,290" }).Y;
        float withoutLabel = ValueText(new Stat { Value = "$48,290" }).Y;
        Assert.Equal(20, withLabel - withoutLabel);
    }

    [Fact]
    public void Icon_ReducesValueTextWidth()
    {
        // The icon must shrink the value's available width, not just shift its X — otherwise a
        // long value overruns the icon-narrowed space and clips at the right edge.
        float withoutIcon = ValueText(new Stat { Value = "$48,290" }).W;
        float withIcon = ValueText(new Stat { Value = "$48,290", Icon = IconKind.DollarSign }).W;
        Assert.True(withIcon < withoutIcon, $"expected the icon to narrow the value width ({withIcon} < {withoutIcon})");
    }

    [Fact]
    public void Caption_UsesNormalWeight_TrendIsBold()
    {
        var ctx = Render(
            new Stat
            {
                Value = "$48,290",
                Trend = "+12.5%",
                Caption = "vs last month",
            }
        );
        Assert.Equal(0, ctx.Texts.Single(t => t.Text == "vs last month").FontStyle);
        Assert.Equal(1, ctx.Texts.Single(t => t.Text == "+12.5%").FontStyle);
    }

    private static RecordingDrawingContext.RecordedText ValueText(Stat stat) =>
        Render(stat).Texts.Single(t => t.Text == stat.Value);

    // ── Hug honesty (§13.1, Task 6.6): unbounded measure reports real content width ──

    [Fact]
    public void Unbounded_ReportsContentWidth_NotTheOfferedConstraint()
    {
        var stat = new Stat
        {
            Label = "Revenue",
            Value = "$48,290",
            Trend = "+12.5%",
            Caption = "vs last month",
        };
        var size = stat.MeasureOverride(new Size(int.MaxValue, 200));
        Assert.True(size.Width < int.MaxValue / 2, $"width must be finite, was {size.Width}");

        var tokens = ThemeManager.Current;
        int Line(string text, float fontSize, int weight) =>
            (int)Math.Ceiling(ThemeRenderer.MeasureText(text, fontSize, weight, 10000f).Width) + 2;
        int expected = new[]
        {
            Line("Revenue", tokens.FontSizeSm, tokens.FontWeightNormal),
            Line("$48,290", tokens.FontSizeXl, tokens.FontWeightBold),
            Line("+12.5%", tokens.FontSizeSm, tokens.FontWeightBold),
            Line("vs last month", tokens.FontSizeSm, tokens.FontWeightNormal),
        }.Max();

        Assert.Equal(expected, size.Width);
    }

    [Fact]
    public void Unbounded_WithIcon_AddsIconLeadToValueWidth()
    {
        // IconGlyph (24) + IconTextGap (SpacingMd, 12) — Stat's own private layout constants
        // (mirrored here with a citing comment, matching this file's existing convention).
        int iconLead = 24 + ThemeManager.Current.SpacingMd;
        int withoutIcon = new Stat { Value = "$1" }
            .MeasureOverride(new Size(int.MaxValue, 200))
            .Width;
        int withIcon = new Stat { Value = "$1", Icon = IconKind.DollarSign }
            .MeasureOverride(new Size(int.MaxValue, 200))
            .Width;
        Assert.Equal(withoutIcon + iconLead, withIcon);
    }

    [Fact]
    public void Bounded_StillReportsAvailableWidth_Unaffected()
    {
        var stat = new Stat { Label = "Revenue", Value = "$48,290" };
        Assert.Equal(500, stat.MeasureOverride(new Size(500, 200)).Width);
    }

    // ── KPI-row regression (§13.1 acceptance): three Stats, no explicit widths, in a horizontal Stack ──

    [Fact]
    public void KpiRow_ThreeStatsInHorizontalStack_MeasureContentSized_NoOverlap()
    {
        var host = new Panel
        {
            Layout = new StackLayout(Orientation.Horizontal, 16),
            Width = 900,
            Height = 100,
        };
        var s1 = new Stat { Label = "Revenue", Value = "$48,290" };
        var s2 = new Stat { Label = "Active Users", Value = "1,204" };
        var s3 = new Stat { Label = "Conversion", Value = "3.4%" };
        host.Add(s1);
        host.Add(s2);
        host.Add(s3);
        host.IsVisualNode = true;
        ContainerControl.PropagateVisualMode(host);
        host.ArrangeOverride(new Rectangle(0, 0, 900, 100));

        // Each tile is content-sized, not the huge main-axis constraint StackLayout offers each child.
        foreach (var tile in new[] { s1, s2, s3 })
            Assert.True(tile.Width > 0 && tile.Width < 900, $"tile width {tile.Width} should be content-sized");

        // Non-overlapping, left-to-right slots.
        Assert.True(s2.X >= s1.X + s1.Width, "second tile must start at/after the first tile's trailing edge");
        Assert.True(s3.X >= s2.X + s2.Width, "third tile must start at/after the second tile's trailing edge");
    }

    [Fact]
    public void Activatable_TakesFocusAndClicksOnEnterAndSpace()
    {
        var plain = new Stat { Label = "Books", Value = "12" };
        Assert.False(plain.Focusable);
        Assert.False(plain.OnKeyDown(0x0D));

        var stat = new Stat
        {
            Label = "Books",
            Value = "12",
            IsActivatable = true,
        };
        int clicks = 0;
        stat.Click += () => clicks++;
        Assert.True(stat.Focusable);
        Assert.Equal(CursorType.Hand, stat.Cursor);

        Assert.True(stat.OnKeyDown(0x0D));
        Assert.True(stat.OnKeyDown(0x20));
        stat.OnKeyUp(0x20);
        Assert.Equal(2, clicks);

        Assert.Null(stat.CurrentBoxStyle.FocusRing);
        stat.IsFocusVisible = true;
        Assert.NotNull(stat.CurrentBoxStyle.FocusRing);
    }
}
