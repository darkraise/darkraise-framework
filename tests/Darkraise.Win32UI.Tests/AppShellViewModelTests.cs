namespace Darkraise.Win32UI.Tests;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Mvvm;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public class AppShellViewModelTests
{
    public AppShellViewModelTests() => ThemeManager.Initialize();

    private sealed class MyShell : AppShellViewModel
    {
        public MyShell()
        {
            AddControlPage("home", "Home", IconKind.House, () => new Panel(), "Main");
            AddScreenPage("a", "A", IconKind.Bell, () => new ShellContentPage(new Label(), "A"));
        }
    }

    [Fact]
    public void AddPage_PopulatesPagesInOrder()
    {
        var vm = new MyShell();
        Assert.Equal(2, vm.Pages.Count);
        Assert.Equal("home", vm.Pages[0].Key);
        Assert.Equal("Main", vm.Pages[0].Category);
        Assert.Equal("a", vm.Pages[1].Key);
        Assert.Null(vm.Pages[1].Category);
    }
}
