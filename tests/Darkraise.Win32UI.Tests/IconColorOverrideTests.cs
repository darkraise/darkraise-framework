using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Theming;

namespace Darkraise.Win32UI.Tests;

[Collection("ThemeManager")]
public class IconColorOverrideTests
{
    public IconColorOverrideTests() => ThemeManager.Initialize();

    [Fact]
    public void ColorOverride_WhenSet_WinsOverThemeColor()
    {
        var icon = new Icon
        {
            Kind = IconKind.Info,
            IconSize = 18,
            Color = ThemeColor.Primary,
            ColorOverride = new Color(10, 20, 30),
        };
        Assert.Equal(new Color(10, 20, 30), icon.ResolveIconColor());
    }

    [Fact]
    public void NoColorOverride_FallsBackToThemeColor()
    {
        var icon = new Icon
        {
            Kind = IconKind.Info,
            IconSize = 18,
            Color = ThemeColor.Primary,
        };
        Assert.Equal(ThemeManager.Current.Primary.Base, icon.ResolveIconColor());
    }
}
