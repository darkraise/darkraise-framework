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
