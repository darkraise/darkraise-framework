namespace Darkraise.Win32UI.Tests.Showcase;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Theming;
using Darkraise.Win32UIShowcase.Settings;
using Darkraise.Win32UIShowcase.Settings.ViewModels;

/// <summary>
/// Stage 1 (Settings showcase): the SettingsViewModel's dirty tracking, snapshot commands, and
/// live ThemeManager coupling — all HWND-free. The VM mutates the process-global ThemeManager,
/// so the class rides the ThemeManager collection and every test starts from a reset Dark/Teal
/// baseline.
/// </summary>
[Collection("ThemeManager")]
public class ShowcaseSettingsViewModelTests
{
    public ShowcaseSettingsViewModelTests()
    {
        ThemeManager.Initialize();
        // Initialize does not reset Mode/fire TokensChanged — pin the full mode+accent baseline.
        ThemeManager.SetMode(ThemeMode.Dark);
        ThemeManager.SetAccent(AccentPreset.Default);
    }

    [Fact]
    public void BootsDirty_WithTheFourSeededChanges()
    {
        var vm = new SettingsViewModel();

        Assert.True(vm.IsDirty);
        Assert.Equal(4, vm.DirtyCount);
        Assert.Contains("4 settings changed", vm.BannerText);
        Assert.True(vm.LaunchAtStartup);
        Assert.Equal(125, vm.InterfaceScale);
        Assert.True(vm.NotifyMentions);
        Assert.True(vm.NotifyJobFailures);
    }

    [Fact]
    public void ThemeMode_SeedsFromTheLiveManager_NotDirty()
    {
        ThemeManager.SetMode(ThemeMode.Light);
        var vm = new SettingsViewModel();

        Assert.Equal(ThemeMode.Light, vm.ThemeMode);
        Assert.Equal(4, vm.DirtyCount); // the seeded four — theme is not among them
    }

    [Fact]
    public void Discard_RestoresTheSnapshot_AndCleans()
    {
        var vm = new SettingsViewModel();

        vm.DiscardCommand.Execute(null);

        Assert.False(vm.IsDirty);
        Assert.Equal(0, vm.DirtyCount);
        Assert.False(vm.LaunchAtStartup);
        Assert.Equal(100, vm.InterfaceScale);
        Assert.False(vm.NotifyMentions);
        Assert.False(vm.NotifyJobFailures);
    }

    [Fact]
    public void Save_CommitsSnapshot_UpdatesLastSaved_AndToasts()
    {
        var vm = new SettingsViewModel();
        (string Message, SemanticVariant Variant)? toast = null;
        vm.ToastPresenter = (message, variant) => toast = (message, variant);
        Assert.Equal(SettingsModel.InitialLastSavedText, vm.LastSavedText);

        vm.SaveCommand.Execute(null);

        Assert.False(vm.IsDirty);
        Assert.Equal("Last saved just now", vm.LastSavedText);
        Assert.Equal(("Settings saved", SemanticVariant.Success), toast);
        // The seeded deltas are now the snapshot — the values themselves survived the save.
        Assert.True(vm.LaunchAtStartup);
        Assert.Equal(125, vm.InterfaceScale);
    }

    [Fact]
    public void BannerText_UsesSingularForOneChange()
    {
        var vm = new SettingsViewModel();
        vm.DiscardCommand.Execute(null);

        vm.NotifyComments = true;

        Assert.Equal(1, vm.DirtyCount);
        Assert.Contains("1 setting changed", vm.BannerText);
    }

    [Fact]
    public void ThemeMode_Setter_DrivesTheLiveThemeManager_AndCountsDirty()
    {
        var vm = new SettingsViewModel();
        int before = vm.DirtyCount;

        vm.ThemeMode = ThemeMode.Light;

        Assert.Equal(ThemeMode.Light, ThemeManager.Mode);
        Assert.Equal(AppTheme.Light, ThemeManager.Theme);
        Assert.Equal(before + 1, vm.DirtyCount);
    }

    [Fact]
    public void Accent_Setter_DrivesTheLiveAccent()
    {
        var vm = new SettingsViewModel();

        vm.Accent = AccentChoice.Blue;

        Assert.Equal(AccentPreset.Blue, ThemeManager.Accent);
    }

    [Fact]
    public void ApplyCustomAccent_SelectsCustom_AndRetintsPrimary()
    {
        var vm = new SettingsViewModel();
        var custom = new Color(225, 29, 72);

        vm.ApplyCustomAccent(custom);

        Assert.Equal(AccentChoice.Custom, vm.Accent);
        Assert.Equal(custom, vm.CustomAccent);
        Assert.Equal(custom, ThemeManager.Current.Primary.Base);
    }

    [Fact]
    public void ResetAll_RestoresDefaults_IncludingThemeAndAccent()
    {
        var vm = new SettingsViewModel();
        vm.ThemeMode = ThemeMode.Light;
        vm.Accent = AccentChoice.Blue;
        vm.InterfaceScale = 175;

        vm.ResetAllCommand.Execute(null);

        Assert.Equal(ThemeMode.Dark, vm.ThemeMode);
        Assert.Equal(ThemeMode.Dark, ThemeManager.Mode);
        Assert.Equal(AccentChoice.Teal, vm.Accent);
        Assert.Equal(AccentPreset.Teal, ThemeManager.Accent);
        Assert.Equal(100, vm.InterfaceScale);
        Assert.False(vm.LaunchAtStartup);
        Assert.False(vm.IsDirty);
    }

    [Fact]
    public async Task ExternalThemeChange_ResyncsTheMode_AndCountsDirty()
    {
        var vm = new SettingsViewModel();
        await vm.ActivateAsync();

        // Another window (the launcher's toggle) mutates the manager directly.
        ThemeManager.SetMode(ThemeMode.Light);

        Assert.Equal(ThemeMode.Light, vm.ThemeMode);
        Assert.Equal(5, vm.DirtyCount); // seeded four + the external theme change
        await vm.DeactivateAsync(close: true);
    }

    [Fact]
    public async Task Deactivate_DetachesTheThemeHook_SoExternalChangesNoLongerReachIt()
    {
        var vm = new SettingsViewModel();
        await vm.ActivateAsync();

        await vm.DeactivateAsync(close: true);
        ThemeManager.SetMode(ThemeMode.Light);

        Assert.Equal(ThemeMode.Dark, vm.ThemeMode);
        Assert.Equal(4, vm.DirtyCount); // still just the seeded four
    }

    [Fact]
    public async Task Reactivation_ResyncsAModeChangeMissedWhileDeactivated()
    {
        var vm = new SettingsViewModel();
        await vm.ActivateAsync();
        await vm.DeactivateAsync(close: true);
        ThemeManager.SetMode(ThemeMode.Light); // changed while the window was closed

        await vm.ActivateAsync();

        Assert.Equal(ThemeMode.Light, vm.ThemeMode);
        Assert.Equal(5, vm.DirtyCount);
        await vm.DeactivateAsync(close: true);
    }

    [Fact]
    public void InterfaceScaleText_FormatsAsPercent()
    {
        var vm = new SettingsViewModel();
        Assert.Equal("125%", vm.InterfaceScaleText);

        vm.InterfaceScale = 150;

        Assert.Equal("150%", vm.InterfaceScaleText);
    }

    [Fact]
    public async Task ChooseFolder_WritesThePickedPath()
    {
        var vm = new SettingsViewModel();
        string? requestedInitial = null;
        vm.FolderPicker = initial =>
        {
            requestedInitial = initial;
            return Task.FromResult<string?>(@"D:\Elsewhere");
        };

        vm.ChooseFolderCommand.Execute(null);
        await Task.Yield();

        Assert.Equal(@"D:\Projects\Halcyon", requestedInitial);
        Assert.Equal(@"D:\Elsewhere", vm.DefaultProjectFolder);
    }

    [Fact]
    public async Task ChooseFolder_Cancelled_KeepsThePath()
    {
        var vm = new SettingsViewModel();
        vm.FolderPicker = _ => Task.FromResult<string?>(null);

        vm.ChooseFolderCommand.Execute(null);
        await Task.Yield();

        Assert.Equal(@"D:\Projects\Halcyon", vm.DefaultProjectFolder);
    }

    [Fact]
    public void ClearCache_And_RestoreShortcuts_Toast()
    {
        var vm = new SettingsViewModel();
        var toasts = new List<(string Message, SemanticVariant Variant)>();
        vm.ToastPresenter = (message, variant) => toasts.Add((message, variant));

        vm.ClearCacheCommand.Execute(null);
        vm.RestoreShortcutDefaultsCommand.Execute(null);

        Assert.Equal(("Cache cleared", SemanticVariant.Success), toasts[0]);
        Assert.Equal(SemanticVariant.Info, toasts[1].Variant);
    }

    [Fact]
    public void Shortcuts_AreTheFixedSpecList()
    {
        var vm = new SettingsViewModel();

        Assert.Equal(6, vm.Shortcuts.Count);
        Assert.Equal(3, vm.Shortcuts.Count(s => s.Group == "Global"));
        Assert.Equal(3, vm.Shortcuts.Count(s => s.Group == "Editor"));
        Assert.Contains(vm.Shortcuts, s => s.Keys.SequenceEqual(new[] { "Ctrl", "Shift", "P" }));
    }
}
