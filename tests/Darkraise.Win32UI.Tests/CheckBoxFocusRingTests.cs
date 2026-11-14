namespace Darkraise.Win32UI.Tests;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;
using Xunit;

/// <summary>
/// selection.md CheckBox Focus-visible row: "1px BorderFocus + 3px accent halo at 25% alpha around the indicator
/// only, not the label". A ring around the whole control ran its flush stroke over the box's left edge and its halo
/// into the next control.
/// </summary>
[Collection("ThemeManager")]
public class CheckBoxFocusRingTests
{
    public CheckBoxFocusRingTests() => ThemeManager.Initialize();

    private static List<RecordingDrawingContext.RecordedRect> Render(CheckBox cb)
    {
        var host = new Panel();
        host.Add(cb);
        host.IsVisualNode = true;
        ContainerControl.PropagateVisualMode(host);
        host.ArrangeOverride(new Rectangle(0, 0, 200, 60));
        var ctx = new RecordingDrawingContext();
        VisualTreeRenderer.Render(host, ctx, 200, 60);
        return ctx.Rects;
    }

    [Theory]
    [InlineData(ControlSize.Sm)]
    [InlineData(ControlSize.Md)]
    [InlineData(ControlSize.Lg)]
    public void FocusVisible_RingsTheIndicator_NotTheLabel(ControlSize size)
    {
        var cb = new CheckBox { Text = "Ignore case", Size = size };
        cb.IsFocusVisible = true;
        var rects = Render(cb);
        var t = ThemeManager.Current;

        var box = Assert.Single(rects, r => r.Op == "FillRoundedRectWithBorder");
        var inner = Assert.Single(rects, r => r.Color.Equals(t.BorderFocus));
        Assert.Equal("DrawRoundedRect", inner.Op);
        Assert.Equal((box.X, box.Y, box.W, box.H), (inner.X, inner.Y, inner.W, inner.H));

        // The halo sits outside the box, 2 px a side, so it neither covers the box nor reaches the label.
        var haloColor = t.Primary.Base.WithAlpha((byte)(255 * ThemeTokens.FocusHaloAlpha));
        var halo = Assert.Single(rects, r => r.Color.Equals(haloColor));
        Assert.Equal(ThemeTokens.FocusHaloWidth, halo.Thickness, 0.01f);
        Assert.Equal((box.X - 2, box.Y - 2, box.W + 4, box.H + 4), (halo.X, halo.Y, halo.W, halo.H));
        Assert.True(halo.X + halo.W < box.X + cb.IndicatorSize + cb.IndicatorGap);
    }

    // On a checked box the BorderFocus stroke is the colour of the Primary fill under it, so only the 25% halo showed
    // focus: 1.33:1 (light) and 1.53:1 (dark) against the background. The ring takes the on-colour of the glyph, one
    // pixel inside the box edge, so the fill frames it on both sides and the frame meets the background.
    [Theory]
    [InlineData(AppTheme.Light, false)]
    [InlineData(AppTheme.Light, true)]
    [InlineData(AppTheme.Dark, false)]
    [InlineData(AppTheme.Dark, true)]
    public void FocusVisible_OnAFilledBox_RingsInTheOnColor_ClearingThreeToOne(AppTheme mode, bool indeterminate)
    {
        ThemeManager.Initialize(mode);
        var t = ThemeManager.Current;
        var cb = new CheckBox { Text = "Ignore case" };
        if (indeterminate)
            cb.IsIndeterminate = true;
        else
            cb.IsChecked = true;
        cb.IsFocusVisible = true;
        var rects = Render(cb);

        var fill = Assert.Single(rects, r => r.Op == "FillRoundedRect" && r.W == cb.IndicatorSize);
        var haloColor = t.Primary.Base.WithAlpha((byte)(255 * ThemeTokens.FocusHaloAlpha));
        var halo = Assert.Single(rects, r => r.Color.Equals(haloColor));
        Assert.Equal((fill.X - 2, fill.Y - 2, fill.W + 4, fill.H + 4), (halo.X, halo.Y, halo.W, halo.H));
        var ring = Assert.Single(rects, r => r.Op == "DrawRoundedRect" && !r.Color.Equals(haloColor));
        Assert.Equal((fill.X + 1, fill.Y + 1, fill.W - 2, fill.H - 2), (ring.X, ring.Y, ring.W, ring.H));
        Assert.True(ring.Sequence > halo.Sequence, "the halo would tint the ring");

        AssertContrastAtLeast(ring.Color, fill.Color, $"{mode} ring vs fill");
        AssertContrastAtLeast(fill.Color, t.SurfaceBase, $"{mode} the fill framing the ring vs SurfaceBase");
        AssertContrastAtLeast(fill.Color, t.SurfaceRaised, $"{mode} the fill framing the ring vs SurfaceRaised");
    }

    private static void AssertContrastAtLeast(Color a, Color b, string what)
    {
        double ratio = ColorHelper.GetContrastRatio(ColorHelper.GetLuminance(a), ColorHelper.GetLuminance(b));
        Assert.True(ratio >= 3.0, $"{what}: {ratio:F2}:1 < 3:1");
    }

    [Fact]
    public void FocusVisible_WhileBusy_RingsTheSpinnersFootprint()
    {
        var cb = new CheckBox { Text = "Ignore case", IsBusy = true };
        cb.IsFocusVisible = true;
        var rects = Render(cb);

        var inner = Assert.Single(rects, r => r.Color.Equals(ThemeManager.Current.BorderFocus));
        Assert.Equal((float)cb.IndicatorSize, inner.W);
        Assert.Equal((float)cb.IndicatorSize, inner.H);
    }

    [Fact]
    public void NotFocusVisible_PaintsNoRing()
    {
        var rects = Render(new CheckBox { Text = "Ignore case" });

        Assert.DoesNotContain(rects, r => r.Color.Equals(ThemeManager.Current.BorderFocus));
    }
}
