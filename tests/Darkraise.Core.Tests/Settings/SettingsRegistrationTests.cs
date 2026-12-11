using System.Text.Json.Serialization;
using Darkraise.DependencyInjection;
using Darkraise.Settings;

namespace Darkraise.Tests.Settings;

public sealed class SettingsRegistrationTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "drreg_" + Guid.NewGuid().ToString("N"));

    public SettingsRegistrationTests() => Directory.CreateDirectory(_dir);

    public void Dispose()
    {
        try
        {
            Directory.Delete(_dir, recursive: true);
        }
        catch { }
    }

    internal sealed class AppPrefs
    {
        public string Theme { get; set; } = "dark";
    }

    [Fact]
    public void AddSettingsSection_ResolvesTypedView()
    {
        var container = new ServiceContainer();
        container.AddSettings(o =>
        {
            o.FilePath = Path.Combine(_dir, "s.json");
            o.TypeInfoResolver = SettingsRegistrationTestsJsonContext.Default;
        });
        container.AddSettingsSection<AppPrefs>();

        var view = container.GetRequiredService<IApplicationSettings<AppPrefs>>();
        Assert.NotNull(view);
        Assert.Equal("dark", view.Settings.Theme);
    }

    [Fact]
    public void AllSections_ShareOneStoreInstance()
    {
        var container = new ServiceContainer();
        container.AddSettings(o => o.FilePath = Path.Combine(_dir, "s.json"));
        Assert.Same(container.GetRequiredService<SettingsStore>(), container.GetRequiredService<SettingsStore>());
    }

    [Fact]
    public void AddSettings_IsIdempotent_FirstConfigureWins()
    {
        var first = Path.Combine(_dir, "first.json");
        var container = new ServiceContainer();
        container.AddSettings(o => o.FilePath = first);
        container.AddSettings(o => o.FilePath = Path.Combine(_dir, "second.json"));

        Assert.Equal(first, container.GetRequiredService<SettingsOptions>().FilePath);
    }

    [Fact]
    public void Section_PersistsToConfiguredPath()
    {
        var path = Path.Combine(_dir, "s.json");
        var container = new ServiceContainer();
        container.AddSettingsSection<AppPrefs>();
        container.GetRequiredService<SettingsOptions>().FilePath = path; // before first materialization
        container.GetRequiredService<SettingsOptions>().TypeInfoResolver = SettingsRegistrationTestsJsonContext.Default;
        var view = container.GetRequiredService<IApplicationSettings<AppPrefs>>();
        view.Settings.Theme = "light";
        view.Save();

        Assert.True(File.Exists(path));
        Assert.Contains("light", File.ReadAllText(path));
    }
}

[JsonSerializable(typeof(SettingsRegistrationTests.AppPrefs))]
internal sealed partial class SettingsRegistrationTestsJsonContext : JsonSerializerContext;
