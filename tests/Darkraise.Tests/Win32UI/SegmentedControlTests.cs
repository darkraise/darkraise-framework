namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Builder;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public class SegmentedControlTests
{
    public SegmentedControlTests() => ThemeManager.Initialize();

    private static SegmentedControl Elevated()
    {
        var seg = new SegmentedControl { Width = 300, Variant = SegmentedVariant.Elevated };
        seg.AddItem("Day");
        seg.AddItem("Week");
        seg.AddItem("Month");
        seg.SelectedIndex = 1;
        return seg;
    }

    private static RecordingDrawingContext Render(SegmentedControl seg, int w = 300, int h = 36)
    {
        seg.IsVisualNode = true;
        seg.ArrangeOverride(new Rectangle(0, 0, w, h));
        var ctx = new RecordingDrawingContext();
        VisualTreeRenderer.Render(seg, ctx, w, h);
        return ctx;
    }

    [Fact]
    public void Elevated_Track_UsesSurface1Background()
    {
        var ctx = Render(Elevated());
        Assert.Contains(ctx.Rects, r => r.Op == "FillRoundedRect" && r.Color == ThemeManager.Current.Surface1);
    }

    [Fact]
    public void Elevated_SelectedChip_FillsPrimaryBase()
    {
        var ctx = Render(Elevated());
        Assert.Contains(ctx.Rects, r => r.Op == "FillRoundedRect" && r.Color == ThemeManager.Current.Primary.Base);
    }

    [Fact]
    public void Elevated_SelectedChip_FloatsInsetWithinItsCell()
    {
        // The defining trait of the design: the accent chip floats with a small gap on every side
        // rather than filling the segment flush. 3 items across 300px → 100px cells; a 2px inset.
        var ctx = Render(Elevated(), 300, 36);
        var chip = ctx.Rects.First(r => r.Op == "FillRoundedRect" && r.Color == ThemeManager.Current.Primary.Base);
        Assert.True(chip.Y >= 2, $"chip should have a top gap (Y={chip.Y})");
        Assert.True(chip.Y + chip.H <= 36 - 2, $"chip should have a bottom gap (bottom={chip.Y + chip.H})");
        Assert.True(chip.X >= 100 + 2, $"chip should be inset from the cell's left edge (X={chip.X})");
        Assert.True(chip.X + chip.W <= 200 - 2, $"chip should be inset from the cell's right edge (right={chip.X + chip.W})");
    }

    [Fact]
    public void Elevated_SelectedText_UsesPrimaryForeground()
    {
        var ctx = Render(Elevated());
        Assert.Equal(ThemeManager.Current.Primary.Foreground, ctx.Texts.Single(t => t.Text == "Week").Color);
    }

    [Fact]
    public void Elevated_UnselectedText_UsesMutedForeground()
    {
        var ctx = Render(Elevated());
        Assert.Equal(ThemeManager.Current.ForegroundMuted, ctx.Texts.First(t => t.Text == "Day").Color);
    }

    [Fact]
    public void Elevated_DrawsNoSeparators()
    {
        // Four items with the first selected would draw separators in the other variants; Elevated
        // must draw none (its selection is a floating chip, not an inline fill needing dividers).
        var seg = new SegmentedControl { Width = 400, Variant = SegmentedVariant.Elevated };
        seg.AddItem("A");
        seg.AddItem("B");
        seg.AddItem("C");
        seg.AddItem("D");
        seg.SelectedIndex = 0;
        var ctx = Render(seg, 400, 36);
        Assert.DoesNotContain(ctx.Rects, r => r.Op == "FillRectangle" && r.Color == ThemeManager.Current.Border);
    }

    [Fact]
    public void Filled_DrawsSeparators()
    {
        // Guards that Elevated_DrawsNoSeparators is a real difference: Filled still draws dividers
        // between non-selected segments (here, between B|C and C|D with A selected).
        var seg = new SegmentedControl { Width = 400, Variant = SegmentedVariant.Filled };
        seg.AddItem("A");
        seg.AddItem("B");
        seg.AddItem("C");
        seg.AddItem("D");
        seg.SelectedIndex = 0;
        var ctx = Render(seg, 400, 36);
        Assert.Contains(ctx.Rects, r => r.Op == "FillRectangle" && r.Color == ThemeManager.Current.Border);
    }

    [Fact]
    public void Filled_UnselectedText_StaysFullForeground()
    {
        // Guards that Elevated's muted labels are variant-specific and don't leak into Filled.
        var seg = new SegmentedControl { Width = 300, Variant = SegmentedVariant.Filled };
        seg.AddItem("Day");
        seg.AddItem("Week");
        seg.AddItem("Month");
        seg.SelectedIndex = 1;
        var ctx = Render(seg);
        Assert.Equal(ThemeManager.Current.Foreground, ctx.Texts.First(t => t.Text == "Day").Color);
    }

    [Fact]
    public void Outlined_RingColors_Unchanged()
    {
        // Guards that the elevated rework left Outlined's accent border + Surface2 inner fill intact
        // (a middle selection uses the FillRectangle ring path).
        var seg = new SegmentedControl { Width = 300, Variant = SegmentedVariant.Outlined };
        seg.AddItem("Day");
        seg.AddItem("Week");
        seg.AddItem("Month");
        seg.SelectedIndex = 1;
        var ctx = Render(seg);
        Assert.Contains(ctx.Rects, r => r.Op == "FillRectangle" && r.Color == ThemeManager.Current.Primary.Base);
        Assert.Contains(ctx.Rects, r => r.Op == "FillRectangle" && r.Color == ThemeManager.Current.Surface2);
    }

    [Fact]
    public void Builder_Elevated_SetsVariant()
    {
        var seg = new SegmentedControlBuilder().Items("A", "B").Elevated().Build();
        Assert.Equal(SegmentedVariant.Elevated, seg.Variant);
    }
}
