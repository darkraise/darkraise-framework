namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Controls.Tabs;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public class TabItemTests
{
    public TabItemTests() => ThemeManager.Initialize();

    [Fact]
    public void DefaultConstructor_EmptyHeader_EnabledNotClosable()
    {
        var tab = new TabItem();
        Assert.Equal("", tab.Header);
        Assert.True(tab.IsEnabled);
        Assert.False(tab.IsClosable);
        Assert.Null(tab.Icon);
        Assert.Null(tab.Badge);
        Assert.Null(tab.Tooltip);
        Assert.Null(tab.Content);
        Assert.Null(tab.ContentFactory);
        Assert.Null(tab.HeaderTemplate);
    }

    [Fact]
    public void HeaderCtor_SetsHeader()
    {
        var tab = new TabItem("Overview");
        Assert.Equal("Overview", tab.Header);
    }

    [Fact]
    public void HeaderContentCtor_SetsBoth()
    {
        var content = new Label();
        var tab = new TabItem("Details", content);
        Assert.Equal("Details", tab.Header);
        Assert.Same(content, tab.Content);
    }

    [Fact]
    public void HeaderFactoryCtor_SetsFactory()
    {
        Func<Control> factory = () => new Label();
        var tab = new TabItem("Lazy", factory);
        Assert.Equal("Lazy", tab.Header);
        Assert.Same(factory, tab.ContentFactory);
    }
}
