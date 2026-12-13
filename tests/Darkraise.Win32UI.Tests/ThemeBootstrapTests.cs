using Darkraise.Settings;
using Darkraise.Win32UI.Application;
using Darkraise.Win32UI.Theming;

namespace Darkraise.Win32UI.Tests;

[Collection("ThemeManager")]
public sealed class ThemeBootstrapTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "drboot_" + Guid.NewGuid().ToString("N"));

    public ThemeBootstrapTests()
    {
        Directory.CreateDirectory(_dir);
        ThemeManager.Initialize();
    }

    public void Dispose()
    {
        ThemeManager.Initialize();
        try
        {
            Directory.Delete(_dir, recursive: true);
        }
        catch { }
    }

    [Fact]
    public void BothBootstrapsStaySilentAndSavedSystemWins()
    {
        var config = new ApplicationConfiguration { Theme = AppTheme.Light };
        var options = new SettingsOptions
        {
            FilePath = Path.Combine(_dir, "startup.json"),
            TypeInfoResolver = ThemeStateJsonContext.Default,
        };
        var store = new SettingsStore(options);
        var section = store.Section<ThemeState>("theme");
        int events = 0;
        void Count() => events++;
        ThemeManager.TokensChanged += Count;
        try
        {
            ThemeBootstrap.InitializeFromConfiguration(config);
            Assert.Equal(ThemeMode.Light, ThemeManager.CaptureState().Mode);
            ThemeManager.Initialize();
            ThemeBootstrap.ApplyStartupTheme(store, section, config);
            Assert.Equal(ThemeMode.Light, ThemeManager.CaptureState().Mode);
            section.Settings.Mode = ThemeMode.System;
            section.Save();
            var reopened = new SettingsStore(options);
            ThemeBootstrap.ApplyStartupTheme(reopened, reopened.Section<ThemeState>("theme"), config);
            Assert.Equal(ThemeMode.System, ThemeManager.CaptureState().Mode);
            Assert.Equal(0, events);
        }
        finally
        {
            ThemeManager.TokensChanged -= Count;
        }
    }

    [Fact]
    public void ResolveStartupTheme_NoSavedFile_UsesConfiguration()
    {
        var store = new SettingsStore(new SettingsOptions { FilePath = Path.Combine(_dir, "settings.json") });
        var section = store.Section<ThemeState>("theme");
        var config = new ApplicationConfiguration { Theme = AppTheme.Light, Accent = AccentPreset.Rose };

        var resolved = ThemeBootstrap.ResolveStartupTheme(store, section, config);

        Assert.Equal(ThemeMode.Light, resolved.Mode); // from config.Theme
        Assert.Equal(AccentPreset.Rose, resolved.Accent);
    }

    [Fact]
    public void ResolveStartupTheme_WithSavedTheme_UsesPersistedSection()
    {
        var path = Path.Combine(_dir, "settings.json");
        File.WriteAllText(path, """{"theme":{"mode":"Dark","accent":"Emerald"}}""");
        var store = new SettingsStore(new SettingsOptions { FilePath = path });
        var section = store.Section<ThemeState>("theme");
        var config = new ApplicationConfiguration { Theme = AppTheme.Light, Accent = AccentPreset.Rose };

        var resolved = ThemeBootstrap.ResolveStartupTheme(store, section, config);

        Assert.Equal(AccentPreset.Emerald, resolved.Accent); // persisted wins over config
    }

    [Fact]
    public void CaptureInto_CopiesCurrentThemeIntoSection_InPlace()
    {
        var store = new SettingsStore(new SettingsOptions { FilePath = Path.Combine(_dir, "settings.json") });
        var section = store.Section<ThemeState>("theme");
        var before = section.Settings; // identity must be preserved (get-only)

        ThemeManager.Apply(new ThemeState { Mode = ThemeMode.Light, Accent = AccentPreset.Teal });
        ThemeBootstrap.CaptureInto(section);

        Assert.Same(before, section.Settings); // mutated in place, not reassigned
        Assert.Equal(AccentPreset.Teal, section.Settings.Accent);
        Assert.Equal(ThemeMode.Light, section.Settings.Mode);
    }

    [Fact]
    public void ThemeState_RoundTrips_ThroughSourceGenContext()
    {
        // The framework's source-generated context is what keeps theme persistence working under
        // NativeAOT (reflection-disabled). This guards that the context covers ThemeState, the store
        // honors a supplied resolver, and enums persist as strings.
        var path = Path.Combine(_dir, "settings.json");
        var options = new SettingsOptions { FilePath = path, TypeInfoResolver = ThemeStateJsonContext.Default };

        var section = new SettingsStore(options).Section<ThemeState>("theme");
        section.Settings.Accent = AccentPreset.Emerald;
        section.Settings.Mode = ThemeMode.Light;
        section.Save();

        Assert.Contains("\"Emerald\"", File.ReadAllText(path)); // string enum via the context

        var reloaded = new SettingsStore(options).Section<ThemeState>("theme").Settings;
        Assert.Equal(AccentPreset.Emerald, reloaded.Accent);
        Assert.Equal(ThemeMode.Light, reloaded.Mode);
    }
}
