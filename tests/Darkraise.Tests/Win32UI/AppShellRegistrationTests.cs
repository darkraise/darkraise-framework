namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Mvvm;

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
