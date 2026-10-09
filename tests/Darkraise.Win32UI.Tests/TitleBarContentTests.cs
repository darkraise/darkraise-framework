namespace Darkraise.Win32UI.Tests;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;
using Xunit;

[Collection("ThemeManager")]
public class TitleBarContentTests
{
    public TitleBarContentTests() => ThemeManager.Initialize();

    [Fact]
    public void AccentContentForeground_NullOnSurfaceCaption_CaptionFgWhenAccent()
    {
        var titleBar = new WindowTitleBar();
        Assert.Null(titleBar.AccentContentForeground());

        // Fix round 3: the active caption ink no longer branches on AccentTitleBar (WindowChrome.
        // ResolveCaptionForeground) — it's the same plain Foreground neutral non-accent captions get,
        // not the on-color Primary.Foreground tuned for a solid fill that no longer exists.
        ThemeManager.SetAccentTitleBar(true);
        Assert.Equal(ThemeManager.Current.Foreground, titleBar.AccentContentForeground());

        ThemeManager.Initialize();
    }

    [Fact]
    public void ThemeSwitcher_DefaultSizeIs32()
    {
        var sw = new ThemeSwitcher();
        var size = sw.MeasureOverride(new Size(200, 200));
        Assert.Equal(32, size.Width);
        Assert.Equal(32, size.Height);
    }

    [Fact]
    public void ThemeSwitcher_CentersVerticallyInTallerHost()
    {
        var sw = new ThemeSwitcher();
        sw.ArrangeOverride(new Rectangle(0, 0, 80, 40));
        Assert.Equal(32, sw.Width);
        Assert.Equal(32, sw.Height);
        Assert.Equal((40 - 32) / 2, sw.Y);
    }
}
