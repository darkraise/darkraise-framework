namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Application;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Mvvm;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public class AppShellViewTests
{
    public AppShellViewTests() => ThemeManager.Initialize();

    private sealed class MyShell : AppShellViewModel
    {
        public MyShell() => AddControlPage("home", "Home", IconKind.House, () => new Panel());
    }

    [Fact]
    public void BuildView_ReturnsAppShell_BoundToVm_AndProvidesTitleBar()
    {
        var vm = new MyShell();
        var view = new AppShellView();
        typeof(AppShellView)
            .GetMethod("Initialize", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!
            .Invoke(view, [vm]);

        Assert.IsType<AppShell>(view.Root);
        Assert.NotNull(vm.Navigator); // wired to the shell
        Assert.IsAssignableFrom<ITitleBarProvider>(view);
        Assert.NotNull(((ITitleBarProvider)view).CreateTitleBar());
    }
}
