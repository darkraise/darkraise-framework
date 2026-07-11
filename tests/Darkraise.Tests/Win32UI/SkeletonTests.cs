namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public class SkeletonTests
{
    public SkeletonTests() => ThemeManager.Initialize();

    [Fact]
    public void BoxRadius_TracksTheThemeRadiusAxis()
    {
        // A hardcoded literal wouldn't move with the axis — assert against non-default
        // settings so the test only passes when the radius genuinely tracks the token.
        var initial = ThemeManager.RadiusAxis;
        try
        {
            ThemeManager.SetRadius(Radius.Sharp);
            Assert.Equal(0, (int)new Skeleton().CurrentBoxStyle.Radius.TopLeft); // square corners

            ThemeManager.SetRadius(Radius.Pill);
            Assert.Equal(ThemeManager.Current.RadiusSm, (int)new Skeleton().CurrentBoxStyle.Radius.TopLeft);
        }
        finally
        {
            ThemeManager.SetRadius(initial);
        }
    }
}
