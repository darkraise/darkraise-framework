namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Theming;

/// <summary>
/// A screen-corner banner outlives a UI-scale change — it is not a short-lived popup — so it
/// re-measures, resizes and re-places itself at the new scale.
/// </summary>
[Collection("ThemeManager")]
public class NotificationBannerScaleTests
{
    public NotificationBannerScaleTests() => ThemeManager.Initialize(AppTheme.Dark, AccentPreset.Blue, SurfacePalette.Neutral);

    [Fact]
    public void Place_ScalesTheCornerInsetWithTheUiScale()
    {
        var atOne = NotificationBanner.PlaceForTest(
            NotificationPosition.BottomRight,
            workWidth: 1920,
            workHeight: 1080,
            bannerWidth: 360,
            bannerHeight: 120,
            scale: 1f
        );
        var atZoom = NotificationBanner.PlaceForTest(
            NotificationPosition.BottomRight,
            workWidth: 1920,
            workHeight: 1080,
            bannerWidth: 360,
            bannerHeight: 120,
            scale: 1.5f
        );

        // A bigger scale means a bigger physical banner and a bigger physical inset, so its top-left
        // corner sits further from the bottom-right of the work area.
        Assert.True(atZoom.X < atOne.X, $"expected the zoomed banner further left, {atZoom.X} vs {atOne.X}");
        Assert.True(atZoom.Y < atOne.Y, $"expected the zoomed banner further up, {atZoom.Y} vs {atOne.Y}");
    }

    [Fact]
    public void RefreshScale_ReMeasuresAHandlelessBanner()
    {
        var banner = NotificationBanner.NewForTest();
        banner.SetLogicalSizeForTest(10, 10);

        ((IScaleVolatileSurface)banner).RefreshScale();

        // The card's own measured size, not the 10x10 the test forced.
        Assert.True(banner.Width > 10, $"expected the card's width, saw {banner.Width}");
        Assert.True(banner.Height > 10, $"expected the card's height, saw {banner.Height}");
    }

    [Fact]
    public void SetLogicalSize_DoesNotMoveTheControl()
    {
        var banner = NotificationBanner.NewForTest();
        banner.SetLogicalSizeForTest(200, 80);

        Assert.Equal(200, banner.Width);
        Assert.Equal(80, banner.Height);
        Assert.Equal(0, banner.X);
        Assert.Equal(0, banner.Y);
    }
}
