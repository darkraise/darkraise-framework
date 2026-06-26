namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Mvvm;

public class AppShellViewModelTests
{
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
