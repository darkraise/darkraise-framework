namespace Darkraise.Win32UI.Tests;

using System.Text.Json;
using System.Text.Json.Serialization;
using Darkraise.DependencyInjection;
using Darkraise.Settings;
using Darkraise.Win32UI.Application;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Theming;

internal sealed class ProbeSection
{
    public int Value { get; set; }
}

[JsonSerializable(typeof(ProbeSection))]
internal sealed partial class ProbeSectionJsonContext : JsonSerializerContext;

public sealed class SettingsBootstrapTests
{
    private static readonly JsonSerializerOptions Options = new();

    private static string TempPath() =>
        Path.Combine(Path.GetTempPath(), "drsettings_" + Guid.NewGuid().ToString("N"), "settings.json");

    [Fact]
    public void EnsureStore_CreatesAStoreWhenNoneIsRegistered()
    {
        var container = new ServiceContainer();
        string path = TempPath();
        var config = new ApplicationConfiguration { SettingsFilePath = path };

        var store = SettingsBootstrap.EnsureStore(container, config, ZoomStateJsonContext.Default);

        var options = container.GetRequiredService<SettingsOptions>();
        Assert.Same(store, container.GetRequiredService<SettingsStore>());
        Assert.Equal(path, options.FilePath);
        Assert.NotNull(options.Marshal);
        Assert.NotNull(options.TypeInfoResolver!.GetTypeInfo(typeof(ZoomState), Options));
        Assert.Null(options.TypeInfoResolver.GetTypeInfo(typeof(ThemeState), Options));
    }

    [Fact]
    public void EnsureStore_ReusesARegisteredStoreAndCombinesResolvers()
    {
        var container = new ServiceContainer();
        string path = TempPath();
        container.AddSettings(o =>
        {
            o.FilePath = path;
            o.TypeInfoResolver = ProbeSectionJsonContext.Default;
        });

        SettingsBootstrap.EnsureStore(
            container,
            new ApplicationConfiguration(),
            ThemeStateJsonContext.Default,
            ZoomStateJsonContext.Default
        );

        var options = container.GetRequiredService<SettingsOptions>();
        Assert.Equal(path, options.FilePath);
        Assert.NotNull(options.Marshal);
        Assert.NotNull(options.TypeInfoResolver!.GetTypeInfo(typeof(ProbeSection), Options));
        Assert.NotNull(options.TypeInfoResolver.GetTypeInfo(typeof(ThemeState), Options));
        Assert.NotNull(options.TypeInfoResolver.GetTypeInfo(typeof(ZoomState), Options));
    }

    [Fact]
    public void EnsureStore_ConfigPathOverridesARegisteredPath()
    {
        var container = new ServiceContainer();
        container.AddSettings(o => o.FilePath = TempPath());
        string path = TempPath();

        SettingsBootstrap.EnsureStore(
            container,
            new ApplicationConfiguration { SettingsFilePath = path },
            ZoomStateJsonContext.Default
        );

        Assert.Equal(path, container.GetRequiredService<SettingsOptions>().FilePath);
    }

    [Fact]
    public void EnsureStore_PassesTheUserFolderNameToANewStore()
    {
        var container = new ServiceContainer();

        SettingsBootstrap.EnsureStore(
            container,
            new ApplicationConfiguration { SettingsUserFolderName = "DrSettingsProbe" },
            ZoomStateJsonContext.Default
        );

        Assert.Equal("DrSettingsProbe", container.GetRequiredService<SettingsOptions>().UserFolderName);
    }

    [Fact]
    public void EnsureStore_PassesTheUserFolderNameToARegisteredStore()
    {
        var container = new ServiceContainer();
        container.AddSettings();

        SettingsBootstrap.EnsureStore(
            container,
            new ApplicationConfiguration { SettingsUserFolderName = "DrSettingsProbe" },
            ZoomStateJsonContext.Default
        );

        Assert.Equal("DrSettingsProbe", container.GetRequiredService<SettingsOptions>().UserFolderName);
    }
}
