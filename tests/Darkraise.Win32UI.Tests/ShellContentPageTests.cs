namespace Darkraise.Win32UI.Tests;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Mvvm;

public class ShellContentPageTests
{
    [Fact]
    public void View_ReturnsTheHostedControl()
    {
        var body = new Panel();
        var vm = new ShellContentPage(body, "Home");
        var view = new ShellContentPageView();
        typeof(ShellContentPageView)
            .GetMethod("Initialize", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!
            .Invoke(view, [vm]);
        Assert.Same(body, view.Root);
        Assert.Equal("Home", vm.DisplayName);
    }
}
