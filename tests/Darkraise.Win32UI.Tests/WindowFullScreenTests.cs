using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Theming;

namespace Darkraise.Win32UI.Tests;

// What full screen does without a real window; covering the monitor needs one.
[Collection("ThemeManager")]
public sealed class WindowFullScreenTests
{
    public WindowFullScreenTests() => ThemeManager.Initialize();

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void TheTitleBarLeavesAndComesBackAsItWas(bool isShown)
    {
        var bar = new WindowTitleBar { Visible = isShown };
        var window = new Window { TitleBar = bar };

        window.IsFullScreen = true;
        Assert.False(bar.Visible);
        Assert.Equal(0, window.TitleStripHeight);
        window.IsFullScreen = true;
        window.IsFullScreen = false;
        Assert.Equal(isShown, bar.Visible);
    }
}
