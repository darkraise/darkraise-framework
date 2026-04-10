namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Controls.Tabs;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public class TabControlSelectionTests
{
    public TabControlSelectionTests()
    {
        ThemeManager.Initialize(AppTheme.Dark, AccentPreset.Blue, SurfacePalette.Neutral);
    }

    [Fact]
    public void NewControl_HasNoActiveTab()
    {
        var tc = new TabControl();
        Assert.Equal(-1, tc.ActiveTabIndex);
        Assert.Null(tc.ActiveTab);
    }

    [Fact]
    public void ActiveTabIndex_NoOp_WhenSameValue()
    {
        var tc = new TabControl();
        tc.AddTab(new TabItem("A"));
        int fires = 0;
        tc.ActiveTabChanged += _ => fires++;

        tc.ActiveTabIndex = 0;

        Assert.Equal(0, fires);
    }

    [Fact]
    public void ActiveTabIndex_OutOfRange_Throws()
    {
        var tc = new TabControl();
        tc.AddTab(new TabItem("A"));
        Assert.Throws<ArgumentOutOfRangeException>(() => tc.ActiveTabIndex = 5);
        Assert.Throws<ArgumentOutOfRangeException>(() => tc.ActiveTabIndex = -2);
    }

    [Fact]
    public void ActiveTabIndex_MinusOne_OnlyAllowedWhenEmpty()
    {
        var tc = new TabControl();
        tc.AddTab(new TabItem("A"));
        Assert.Throws<ArgumentOutOfRangeException>(() => tc.ActiveTabIndex = -1);
    }
}
