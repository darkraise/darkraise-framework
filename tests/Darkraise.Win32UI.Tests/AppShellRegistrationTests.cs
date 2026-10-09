namespace Darkraise.Win32UI.Tests;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Mvvm;

// Shares the ThemeManager collection so this class is serialized with the other tests that write the
// static DataTemplateBinder._bindings dictionary (AppShellTests, NavigationHostTests) — preventing a
// parallel-class race on that shared registry.
[Collection("ThemeManager")]
public class AppShellRegistrationTests
{
    private sealed class MyShell : AppShellViewModel
    {
        public MyShell() => AddControlPage("home", "Home", IconKind.House, () => new Panel());
    }

    private sealed class UnrelatedVm : Darkraise.Mvvm.DarkraiseScreen { }

    [Fact]
    public void RegisterFrameworkShellViews_ResolvesSubclassesAndContentPage_NotUnrelated()
    {
        AppShellRegistration.RegisterFrameworkShellViews(typeof(MyShell).Assembly);

        Assert.Equal(typeof(AppShellView), DataTemplateBinder.GetViewType(typeof(MyShell)));
        Assert.Equal(typeof(ShellContentPageView), DataTemplateBinder.GetViewType(typeof(ShellContentPage)));
        Assert.Null(DataTemplateBinder.GetViewType(typeof(UnrelatedVm)));
    }
}
