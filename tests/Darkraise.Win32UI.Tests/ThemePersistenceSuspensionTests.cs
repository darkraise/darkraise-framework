namespace Darkraise.Win32UI.Tests;

using Darkraise.DependencyInjection;
using Darkraise.Settings;
using Darkraise.Win32UI.Application;
using Darkraise.Win32UI.Theming;

/// <summary>
/// ER-FR-02: a run that changes the theme for its own purposes (the demo's capture harness) holds
/// <see cref="DarkraiseApplication.SuspendThemePersistence"/> for its whole run, so its changes never reach the saved
/// theme, even when the run is killed before it could put them back.
/// </summary>
[Collection("ThemeManager")]
public sealed class ThemePersistenceSuspensionTests
{
    public ThemePersistenceSuspensionTests() => ThemeManager.Initialize(AppTheme.Dark, AccentPreset.Blue, SurfacePalette.Neutral);

    private sealed class App : DarkraiseApplication
    {
        protected override void ConfigureServices(IServiceRegistry services) { }
    }

    private sealed class Section : IApplicationSettings<ThemeState>
    {
        public ThemeState Settings { get; } = new();

        public void Save() { }

        public Task SaveAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
    }

    [Fact]
    public void AThemeChangeWhileSuspended_LeavesTheSavedThemeAsItWas()
    {
        using var app = new App();
        var section = new Section();
        app.UseThemeSectionForTest(section);

        using (app.SuspendThemePersistence())
        {
            ThemeManager.SetSurface(SurfacePalette.Ocean);
            ThemeManager.SetTheme(AppTheme.Light);
            app.ThemeChangedForTest();
        }

        Assert.Equal(SurfacePalette.Neutral, section.Settings.Surface);
        Assert.Equal(ThemeMode.Dark, section.Settings.Mode);
    }

    [Fact]
    public void ScopesNest_ADoubleDisposeIsHarmless_AndTheNextChangeAfterTheLastScopeIsSaved()
    {
        using var app = new App();
        var section = new Section();
        app.UseThemeSectionForTest(section);
        var outer = app.SuspendThemePersistence();
        var inner = app.SuspendThemePersistence();

        inner.Dispose();
        inner.Dispose(); // must not release the outer scope as well
        ThemeManager.SetSurface(SurfacePalette.Ocean);
        app.ThemeChangedForTest();
        Assert.Equal(SurfacePalette.Neutral, section.Settings.Surface);

        outer.Dispose();
        ThemeManager.SetSurface(SurfacePalette.Slate);
        app.ThemeChangedForTest();
        Assert.Equal(SurfacePalette.Slate, section.Settings.Surface);
    }
}
