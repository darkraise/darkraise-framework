namespace Darkraise.Tests.Win32UI;

using Darkraise.Settings;
using Darkraise.Win32UI.Application;
using Darkraise.Win32UI.Core;

[Collection("UiZoom")]
public sealed class ZoomBootstrapTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "drzoom_" + Guid.NewGuid().ToString("N"));

    public ZoomBootstrapTests()
    {
        Directory.CreateDirectory(_dir);
        AppZoom.ResetForTest();
    }

    public void Dispose()
    {
        AppZoom.ResetForTest();
        try
        {
            Directory.Delete(_dir, recursive: true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    private IApplicationSettings<ZoomState> Section(string? json)
    {
        string path = Path.Combine(_dir, "settings.json");
        if (json is not null)
            File.WriteAllText(path, json);
        return new SettingsStore(new SettingsOptions { FilePath = path }).Section<ZoomState>("zoom");
    }

    [Fact]
    public void ResolveStartupLevel_StartupLevelBeatsTheSavedOne()
    {
        var config = new ApplicationConfiguration { StartupZoomLevel = 2 };

        Assert.Equal(2, ZoomBootstrap.ResolveStartupLevel(config, Section("""{"zoom":{"level":3}}""")));
    }

    [Fact]
    public void ResolveStartupLevel_SavedLevelWhenNoStartupLevel()
    {
        Assert.Equal(3, ZoomBootstrap.ResolveStartupLevel(new ApplicationConfiguration(), Section("""{"zoom":{"level":3}}""")));
    }

    [Fact]
    public void ResolveStartupLevel_NoSectionIsZero()
    {
        Assert.Equal(0, ZoomBootstrap.ResolveStartupLevel(new ApplicationConfiguration(), null));
    }

    [Fact]
    public void ResolveStartupLevel_Clamps()
    {
        Assert.Equal(8, ZoomBootstrap.ResolveStartupLevel(new ApplicationConfiguration { StartupZoomLevel = 40 }, null));
        Assert.Equal(
            -8,
            ZoomBootstrap.ResolveStartupLevel(new ApplicationConfiguration(), Section("""{"zoom":{"level":-40}}"""))
        );
    }

    [Fact]
    public void AttachPersistence_CopiesTheLevelAndRequestsASave_OnRealChangesOnly()
    {
        var section = Section(null);
        int saves = 0;
        var detach = ZoomBootstrap.AttachPersistence(section, () => saves++);

        AppZoom.SetLevel(3);
        AppZoom.SetLevel(3);

        Assert.Equal(3, section.Settings.Level);
        Assert.Equal(1, saves);

        detach();
        AppZoom.SetLevel(4);

        Assert.Equal(3, section.Settings.Level);
        Assert.Equal(1, saves);
    }

    [Fact]
    public void ApplyStartup_StartupLevelIsNeverWrittenToTheSection()
    {
        var section = Section("""{"zoom":{"level":3}}""");
        var config = new ApplicationConfiguration
        {
            EnableZoom = true,
            PersistZoom = true,
            StartupZoomLevel = 2,
        };
        int saves = 0;

        var detach = ZoomBootstrap.ApplyStartup(config, section, () => saves++);

        Assert.True(AppZoom.Enabled);
        Assert.Equal(2, AppZoom.Level);
        Assert.Equal(3, section.Settings.Level);
        Assert.Equal(0, saves);

        AppZoom.SetLevel(4);

        Assert.Equal(4, section.Settings.Level);
        Assert.Equal(1, saves);
        Assert.NotNull(detach);
        detach();
    }

    [Fact]
    public void ApplyStartup_LoadsTheSavedLevelWithoutSaving()
    {
        var section = Section("""{"zoom":{"level":3}}""");
        var config = new ApplicationConfiguration { EnableZoom = true, PersistZoom = true };
        int saves = 0;

        var detach = ZoomBootstrap.ApplyStartup(config, section, () => saves++);

        Assert.Equal(3, AppZoom.Level);
        Assert.Equal(0, saves);
        detach?.Invoke();
    }

    [Fact]
    public void ApplyStartup_WithoutPersistZoom_IgnoresTheSavedLevelAndAttachesNothing()
    {
        var section = Section("""{"zoom":{"level":3}}""");
        var config = new ApplicationConfiguration { EnableZoom = true };

        var detach = ZoomBootstrap.ApplyStartup(config, section, () => { });

        Assert.True(AppZoom.Enabled);
        Assert.Equal(0, AppZoom.Level);
        Assert.Null(detach);
    }

    [Fact]
    public void ApplyStartup_NotEnabled_LeavesZoomOffAndUntouched()
    {
        var config = new ApplicationConfiguration { PersistZoom = true, StartupZoomLevel = 2 };

        var detach = ZoomBootstrap.ApplyStartup(config, Section("""{"zoom":{"level":3}}"""), () => { });

        Assert.False(AppZoom.Enabled);
        Assert.Equal(0, AppZoom.Level);
        Assert.Null(detach);
    }
}
