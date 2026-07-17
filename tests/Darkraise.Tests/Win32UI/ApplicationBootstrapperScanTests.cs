namespace Darkraise.Tests.Win32UI;

using System.Reflection;
using Darkraise.DependencyInjection;
using Darkraise.Mvvm;
using Darkraise.Mvvm.Attributes;
using Darkraise.Win32UI.Application;

public class ApplicationBootstrapperScanTests
{
    [Fact]
    public void Scan_does_not_overwrite_an_app_supplied_registration()
    {
        // An app that publishes with NativeAOT registers its [RootViewModel] through a factory
        // delegate (reflection-free). The bootstrapper's scan runs AFTER ConfigureServices and the
        // container's registration map is last-wins, so a scan-side type registration would
        // silently replace the factory and force reflective construction — which trimming breaks
        // for internal view models whose constructor metadata was never rooted.
        using var container = new ServiceContainer();
        var sentinel = new ScanGuardRootViewModel();
        container.Register(typeof(ScanGuardRootViewModel), _ => sentinel, ServiceLifetime.Singleton);

        var bootstrapper = new ApplicationBootstrapper();
        var config = new ApplicationConfiguration { Assemblies = [typeof(ApplicationBootstrapperScanTests).Assembly] };
        bootstrapper.Configure(config, container);

        var resolved = container.GetRequiredService(typeof(ScanGuardRootViewModel));

        Assert.Same(sentinel, resolved);
    }

    [Fact]
    public void Scan_still_registers_unregistered_view_models()
    {
        using var container = new ServiceContainer();

        var bootstrapper = new ApplicationBootstrapper();
        var config = new ApplicationConfiguration { Assemblies = [typeof(ApplicationBootstrapperScanTests).Assembly] };
        bootstrapper.Configure(config, container);

        Assert.True(container.IsRegistered(typeof(ScanGuardPlainViewModel)));
    }
}

[RootViewModel]
internal sealed class ScanGuardRootViewModel : DarkraiseScreen;

[ViewModel(ServiceLifetime.Singleton)]
internal sealed class ScanGuardPlainViewModel : DarkraiseScreen;
