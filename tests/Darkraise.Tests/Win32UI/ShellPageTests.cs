namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Controls;

public class ShellPageTests
{
    [Fact]
    public void ForControl_SetsControlFactoryOnly()
    {
        var page = ShellPage.ForControl("home", "Home", IconKind.House, () => new Panel(), "Main");
        Assert.Equal("home", page.Key);
        Assert.Equal("Home", page.Label);
        Assert.Equal(IconKind.House, page.Icon);
        Assert.Equal("Main", page.Category);
        Assert.NotNull(page.ControlFactory);
        Assert.Null(page.ScreenFactory);
    }

    [Fact]
    public void ForScreen_SetsScreenFactoryOnly()
    {
        var page = ShellPage.ForScreen("a", "A", IconKind.Bell, () => new ProbeScreen());
        Assert.NotNull(page.ScreenFactory);
        Assert.Null(page.ControlFactory);
        Assert.Null(page.Category);
    }

    [Fact]
    public void Factories_RejectNullArgs()
    {
        Assert.Throws<ArgumentNullException>(() => ShellPage.ForControl("k", "L", IconKind.House, null!));
        Assert.Throws<ArgumentNullException>(() => ShellPage.ForScreen("k", "L", IconKind.House, null!));
    }

    private sealed class ProbeScreen : Darkraise.Mvvm.DarkraiseScreen { }
}
