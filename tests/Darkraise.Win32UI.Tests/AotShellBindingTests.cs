namespace Darkraise.Win32UI.Tests;

using Darkraise.DependencyInjection;
using Darkraise.Mvvm;
using Darkraise.Win32UI.Application;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Mvvm;
using Darkraise.Win32UI.Theming;

// Shares the ThemeManager collection with the other tests that write DataTemplateBinder's static registries.
[Collection("ThemeManager")]
public class AotShellBindingTests
{
    public AotShellBindingTests() => ThemeManager.Initialize();

    private sealed class RootShell : AppShellViewModel
    {
        public RootShell() => AddControlPage("home", "Home", IconKind.House, () => new Panel());
    }

    private sealed class SecondShell : AppShellViewModel
    {
        public SecondShell() => AddControlPage("home", "Home", IconKind.House, () => new Panel());
    }

    private sealed class OwnViewShell : AppShellViewModel { }

    private sealed class OwnShellView : ViewBase<OwnViewShell>
    {
        protected override Control BuildView(OwnViewShell vm) => new Panel();
    }

    private sealed class UnmappedPageViewModel : DarkraiseScreen { }

    private sealed class ReboundPageViewModel : DarkraiseScreen { }

    private sealed class ReboundAotView : ViewBase<ReboundPageViewModel>
    {
        protected override Control BuildView(ReboundPageViewModel vm) => new Panel();
    }

    private sealed class ReboundLaterView : ViewBase<ReboundPageViewModel>
    {
        protected override Control BuildView(ReboundPageViewModel vm) => new Panel();
    }

    [Fact]
    public void BindAotShell_BindsARootShellToAppShellView()
    {
        var shell = new RootShell();

        ApplicationBootstrapper.BindAotShell(shell);

        Assert.IsType<AppShellView>(DataTemplateBinder.CreateRegisteredViewWithInstance(shell).View);
    }

    [Fact]
    public void BindAotShell_KeepsAViewTheApplicationRegistered()
    {
        DataTemplateBinder.RegisterAot<OwnViewShell, OwnShellView>();
        var shell = new OwnViewShell();

        ApplicationBootstrapper.BindAotShell(shell);

        Assert.IsType<OwnShellView>(DataTemplateBinder.CreateRegisteredViewWithInstance(shell).View);
    }

    [Fact]
    public void RegisterAppShellAot_BindsANonRootShell()
    {
        DataTemplateBinder.RegisterAppShellAot<SecondShell>();

        Assert.IsType<AppShellView>(DataTemplateBinder.CreateRegisteredViewWithInstance(new SecondShell()).View);
    }

    [Fact]
    public void ConfigureAot_RegistersTheShellContentPageFactory()
    {
        var config = new ApplicationConfiguration { UseReflectionBootstrap = false, RootViewModelFactory = _ => new RootShell() };
        using var container = new ServiceContainer();

        new ApplicationBootstrapper().ConfigureAot(config, container);

        Assert.True(DataTemplateBinder.HasAotFactory(typeof(ShellContentPage)));
    }

    [Fact]
    public void CreateViewWithInstance_UsesARegisteredAotFactory()
    {
        var root = new Panel();
        var view = new object();
        DataTemplateBinder.SetAotFactoryForTest(typeof(UnmappedPageViewModel), _ => (root, view));

        var created = DataTemplateBinder.CreateViewWithInstance(new UnmappedPageViewModel());

        Assert.Same(root, created.Root);
        Assert.Same(view, created.View);
    }

    [Fact]
    public void Register_AfterRegisterAot_MakesTheLaterViewWin()
    {
        DataTemplateBinder.RegisterAot<ReboundPageViewModel, ReboundAotView>();
        DataTemplateBinder.Register<ReboundPageViewModel, ReboundLaterView>();

        var created = DataTemplateBinder.CreateViewWithInstance(new ReboundPageViewModel());

        Assert.Equal(DataTemplateBinder.GetViewType(typeof(ReboundPageViewModel)), created.View?.GetType());
        Assert.IsType<ReboundLaterView>(created.View);
    }
}
