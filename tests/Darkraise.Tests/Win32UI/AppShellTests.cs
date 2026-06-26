namespace Darkraise.Tests.Win32UI;

using System.Linq;
using System.Threading.Tasks;
using Darkraise.Mvvm;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Mvvm;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public class AppShellTests
{
    public AppShellTests()
    {
        ThemeManager.Initialize();
        // ForControl pages are wrapped in ShellContentPage; its view is registered by the bootstrapper at
        // runtime (Task 8), so register it here too — without it CreateViewWithInstance can't resolve a view
        // for the Control page (the name doesn't fit the *ViewModel convention). Register is idempotent.
        DataTemplateBinder.Register<ShellContentPage, ShellContentPageView>();
    }

    private sealed class Conductor : OneActiveConductor<Darkraise.Mvvm.DarkraiseScreen> { }

    private static (AppShell shell, Conductor c) Build()
    {
        var pages = new[]
        {
            ShellPage.ForControl("home", "Home", IconKind.House, () => new Panel(), "Main"),
            ShellPage.ForControl("about", "About", IconKind.Info, () => new Label(), "Main"),
        };
        var c = new Conductor();
        var shell = new AppShell();
        shell.Bind(c, pages);
        return (shell, c);
    }

    [Fact]
    public async Task NavigateAsync_SetsCurrentKey_RaisesNavigated_AndChangesActiveItem()
    {
        var (shell, c) = Build();
        string? raised = null;
        shell.Navigated += k => raised = k;

        await shell.NavigateAsync("about");

        Assert.Equal("about", shell.CurrentPageKey);
        Assert.Equal("about", raised);
        Assert.IsType<ShellContentPage>(c.ActiveItem);
    }

    [Fact]
    public async Task NavigateAsync_UnknownKey_IsNoOp()
    {
        var (shell, _) = Build();
        await shell.NavigateAsync("home");
        await shell.NavigateAsync("does-not-exist");
        Assert.Equal("home", shell.CurrentPageKey);
    }

    [Fact]
    public async Task Sidebar_ReflectsExactlyOneActiveItem()
    {
        var (shell, _) = Build();
        await shell.NavigateAsync("home");
        await shell.NavigateAsync("about");
        Assert.Single(shell.Sidebar.AllItems.Where(i => i.IsActive));
    }

    [Fact]
    public async Task FirstPage_SeededWhenConductorActivates()
    {
        var (shell, c) = Build();
        await c.ActivateAsync(); // bootstrapper equivalent
        Assert.Equal("home", shell.CurrentPageKey);
    }
}
