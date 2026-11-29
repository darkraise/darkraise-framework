using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Theming;

namespace Darkraise.Win32UI.Tests;

[Collection("ThemeManager")]
public class PanelBackgroundTests
{
    public PanelBackgroundTests() => ThemeManager.Initialize();

    [Fact]
    public void ParentlessPanelWithoutFill_AnswersTheThemeBackground()
    {
        var panel = new Panel();

        Assert.Equal(ThemeManager.Current.Background, panel.GetPaintedBackground());
    }

    [Fact]
    public void ParentlessScrollViewer_AnswersTheThemeBackground()
    {
        var viewer = new ScrollViewer();

        Assert.Equal(ThemeManager.Current.Background, viewer.GetPaintedBackground());
    }

    [Fact]
    public void PanelWithoutFill_StillAnswersItsParentsFill()
    {
        var parent = new Panel { Surface = SurfaceLevel.Raised };
        var child = new Panel();
        parent.Add(child);

        Assert.Equal(parent.GetPaintedBackground(), child.GetPaintedBackground());
        Assert.NotEqual(ThemeManager.Current.Background, child.GetPaintedBackground());
    }
}
