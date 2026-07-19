namespace Darkraise.Win32UIShowcase.Settings.ViewModels;

using Darkraise.DependencyInjection;
using Darkraise.Mvvm;
using Darkraise.Mvvm.Attributes;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Theming;

/// <summary>
/// The Halcyon settings screen (spec §6). Holds a saved snapshot plus the current values;
/// every bound property recomputes the dirty state, and the appearance properties drive the
/// live <see cref="ThemeManager"/> directly. Singleton so re-opening the window after a close
/// keeps the user's in-progress edits.
/// </summary>
[ViewModel(ServiceLifetime.Singleton)]
public sealed class SettingsViewModel : DarkraiseScreen
{
    private SettingsModel _saved;

    private bool _launchAtStartup;
    private bool _reopenLastWorkspace;
    private string _language;
    private string _defaultProjectFolder;
    private ThemeMode _themeMode;
    private AccentChoice _accent;
    private Color _customAccent;
    private double _interfaceScale;
    private bool _desktopNotifications;
    private bool _notifyMentions;
    private bool _notifyJobFailures;
    private bool _notifyComments;
    private bool _notifyWeeklyDigest;
    private string _quietHours;

    private int _dirtyCount;
    private bool _isDirty;
    private string _bannerText = "";
    private string _lastSavedText = SettingsModel.InitialLastSavedText;

    public SettingsViewModel()
    {
        _saved = SettingsModel.CreateDefaults(ThemeManager.Mode);
        var current = SettingsModel.SeedCurrent(_saved);

        // Seed the fields directly: the theme/accent already match the live ThemeManager at
        // open, so the property setters' SetMode/SetAccent side effects must not run here.
        _launchAtStartup = current.LaunchAtStartup;
        _reopenLastWorkspace = current.ReopenLastWorkspace;
        _language = current.Language;
        _defaultProjectFolder = current.DefaultProjectFolder;
        _themeMode = current.ThemeMode;
        _accent = current.Accent;
        _customAccent = current.CustomAccent;
        _interfaceScale = current.InterfaceScale;
        _desktopNotifications = current.DesktopNotifications;
        _notifyMentions = current.NotifyMentions;
        _notifyJobFailures = current.NotifyJobFailures;
        _notifyComments = current.NotifyComments;
        _notifyWeeklyDigest = current.NotifyWeeklyDigest;
        _quietHours = current.QuietHours;
        Recompute();

        SaveCommand = new RelayCommand(Save);
        DiscardCommand = new RelayCommand(Discard);
        ClearCacheCommand = new RelayCommand(ClearCache);
        ResetAllCommand = new RelayCommand(ResetAll);
        ChooseFolderCommand = new RelayCommand(() => _ = ChooseFolderAsync());
        RestoreShortcutDefaultsCommand = new RelayCommand(RestoreShortcutDefaults);
    }

    // The theme is process-global: another showcase window (the launcher's toggle) can change
    // the mode while this screen is open — observed live desyncing the tiles and dirty count.
    // Resync from the manager; our own SetMode round-trip no-ops on equality. The hook lives
    // only while the screen is active (the view's teardown deactivates it on window close),
    // and reactivation first resyncs whatever changed while the window was closed.
    protected override Task OnActivatedAsync(CancellationToken cancellationToken)
    {
        SyncThemeModeFromManager();
        ThemeManager.TokensChanged += SyncThemeModeFromManager;
        return Task.CompletedTask;
    }

    protected override Task OnDeactivatedAsync(bool close, CancellationToken cancellationToken)
    {
        ThemeManager.TokensChanged -= SyncThemeModeFromManager;
        return Task.CompletedTask;
    }

    private void SyncThemeModeFromManager()
    {
        if (ThemeManager.Mode == _themeMode)
            return;
        _themeMode = ThemeManager.Mode;
        OnPropertyChanged(nameof(ThemeMode));
        Recompute();
    }

    // ── Bound settings ──

    public bool LaunchAtStartup
    {
        get => _launchAtStartup;
        set => Set(ref _launchAtStartup, value, nameof(LaunchAtStartup), Recompute);
    }

    public bool ReopenLastWorkspace
    {
        get => _reopenLastWorkspace;
        set => Set(ref _reopenLastWorkspace, value, nameof(ReopenLastWorkspace), Recompute);
    }

    public string Language
    {
        get => _language;
        set => Set(ref _language, value, nameof(Language), Recompute);
    }

    public string DefaultProjectFolder
    {
        get => _defaultProjectFolder;
        set => Set(ref _defaultProjectFolder, value, nameof(DefaultProjectFolder), Recompute);
    }

    /// <summary>Applies to the live theme immediately — the app's hero interaction (spec §5).</summary>
    public ThemeMode ThemeMode
    {
        get => _themeMode;
        set =>
            Set(
                ref _themeMode,
                value,
                nameof(ThemeMode),
                () =>
                {
                    ThemeManager.SetMode(value);
                    Recompute();
                }
            );
    }

    public AccentChoice Accent
    {
        get => _accent;
        set =>
            Set(
                ref _accent,
                value,
                nameof(Accent),
                () =>
                {
                    ApplyAccentToTheme();
                    Recompute();
                }
            );
    }

    public Color CustomAccent
    {
        get => _customAccent;
        set =>
            Set(
                ref _customAccent,
                value,
                nameof(CustomAccent),
                () =>
                {
                    if (_accent == AccentChoice.Custom)
                        ApplyAccentToTheme();
                    Recompute();
                }
            );
    }

    /// <summary>Model-only by design — the framework has no UI-scale capability (spec §8.5).</summary>
    public double InterfaceScale
    {
        get => _interfaceScale;
        set =>
            Set(
                ref _interfaceScale,
                value,
                nameof(InterfaceScale),
                () =>
                {
                    OnPropertyChanged(nameof(InterfaceScaleText));
                    Recompute();
                }
            );
    }

    public string InterfaceScaleText => $"{(int)_interfaceScale}%";

    public bool DesktopNotifications
    {
        get => _desktopNotifications;
        set => Set(ref _desktopNotifications, value, nameof(DesktopNotifications), Recompute);
    }

    public bool NotifyMentions
    {
        get => _notifyMentions;
        set => Set(ref _notifyMentions, value, nameof(NotifyMentions), Recompute);
    }

    public bool NotifyJobFailures
    {
        get => _notifyJobFailures;
        set => Set(ref _notifyJobFailures, value, nameof(NotifyJobFailures), Recompute);
    }

    public bool NotifyComments
    {
        get => _notifyComments;
        set => Set(ref _notifyComments, value, nameof(NotifyComments), Recompute);
    }

    public bool NotifyWeeklyDigest
    {
        get => _notifyWeeklyDigest;
        set => Set(ref _notifyWeeklyDigest, value, nameof(NotifyWeeklyDigest), Recompute);
    }

    public string QuietHours
    {
        get => _quietHours;
        set => Set(ref _quietHours, value, nameof(QuietHours), Recompute);
    }

    // ── Derived state ──

    public int DirtyCount
    {
        get => _dirtyCount;
        private set => Set(ref _dirtyCount, value);
    }

    public bool IsDirty
    {
        get => _isDirty;
        private set => Set(ref _isDirty, value);
    }

    public string BannerText
    {
        get => _bannerText;
        private set => Set(ref _bannerText, value);
    }

    public string LastSavedText
    {
        get => _lastSavedText;
        private set => Set(ref _lastSavedText, value);
    }

    public IReadOnlyList<ShortcutDefinition> Shortcuts => SettingsModel.Shortcuts;

    // ── View-supplied seams (assigned, not subscribed, so a rebuilt view replaces them) ──

    /// <summary>Opens the folder picker for the given initial path; null result means cancelled.</summary>
    public Func<string, Task<string?>>? FolderPicker { get; set; }

    /// <summary>Presents a toast in the hosting window.</summary>
    public Action<string, SemanticVariant>? ToastPresenter { get; set; }

    // ── Commands ──

    public RelayCommand SaveCommand { get; }
    public RelayCommand DiscardCommand { get; }
    public RelayCommand ClearCacheCommand { get; }
    public RelayCommand ResetAllCommand { get; }
    public RelayCommand ChooseFolderCommand { get; }
    public RelayCommand RestoreShortcutDefaultsCommand { get; }

    public void Save()
    {
        _saved = Capture();
        Recompute();
        LastSavedText = "Last saved just now";
        ToastPresenter?.Invoke("Settings saved", SemanticVariant.Success);
    }

    public void Discard() => ApplyModel(_saved);

    public void ClearCache() => ToastPresenter?.Invoke("Cache cleared", SemanticVariant.Success);

    public void ResetAll()
    {
        _saved = SettingsModel.CreateDefaults();
        ApplyModel(_saved);
    }

    public void RestoreShortcutDefaults() =>
        ToastPresenter?.Invoke("Keyboard shortcuts restored to their defaults", SemanticVariant.Info);

    /// <summary>Sets the custom accent and selects the custom swatch in one step (spec §5).</summary>
    public void ApplyCustomAccent(Color color)
    {
        CustomAccent = color;
        Accent = AccentChoice.Custom;
    }

    private async Task ChooseFolderAsync()
    {
        if (FolderPicker is null)
            return;
        var picked = await FolderPicker(_defaultProjectFolder);
        if (!string.IsNullOrEmpty(picked))
            DefaultProjectFolder = picked;
    }

    private void ApplyAccentToTheme()
    {
        if (_accent == AccentChoice.Custom)
            ThemeManager.SetAccent(_customAccent);
        else
            ThemeManager.SetAccent(ToPreset(_accent));
    }

    private static AccentPreset ToPreset(AccentChoice choice) =>
        choice switch
        {
            AccentChoice.Blue => AccentPreset.Blue,
            AccentChoice.Violet => AccentPreset.Violet,
            AccentChoice.Indigo => AccentPreset.Indigo,
            AccentChoice.Cyan => AccentPreset.Cyan,
            _ => AccentPreset.Teal,
        };

    private SettingsModel Capture() =>
        new()
        {
            LaunchAtStartup = _launchAtStartup,
            ReopenLastWorkspace = _reopenLastWorkspace,
            Language = _language,
            DefaultProjectFolder = _defaultProjectFolder,
            ThemeMode = _themeMode,
            Accent = _accent,
            CustomAccent = _customAccent,
            InterfaceScale = _interfaceScale,
            DesktopNotifications = _desktopNotifications,
            NotifyMentions = _notifyMentions,
            NotifyJobFailures = _notifyJobFailures,
            NotifyComments = _notifyComments,
            NotifyWeeklyDigest = _notifyWeeklyDigest,
            QuietHours = _quietHours,
        };

    // Routes every value through the public setters so theme/accent re-apply and every
    // binding refreshes — this is the Discard/Reset path.
    private void ApplyModel(SettingsModel model)
    {
        LaunchAtStartup = model.LaunchAtStartup;
        ReopenLastWorkspace = model.ReopenLastWorkspace;
        Language = model.Language;
        DefaultProjectFolder = model.DefaultProjectFolder;
        ThemeMode = model.ThemeMode;
        CustomAccent = model.CustomAccent;
        Accent = model.Accent;
        InterfaceScale = model.InterfaceScale;
        DesktopNotifications = model.DesktopNotifications;
        NotifyMentions = model.NotifyMentions;
        NotifyJobFailures = model.NotifyJobFailures;
        NotifyComments = model.NotifyComments;
        NotifyWeeklyDigest = model.NotifyWeeklyDigest;
        QuietHours = model.QuietHours;
    }

    private void Recompute()
    {
        int count = 0;
        if (_launchAtStartup != _saved.LaunchAtStartup)
            count++;
        if (_reopenLastWorkspace != _saved.ReopenLastWorkspace)
            count++;
        if (_language != _saved.Language)
            count++;
        if (_defaultProjectFolder != _saved.DefaultProjectFolder)
            count++;
        if (_themeMode != _saved.ThemeMode)
            count++;
        if (_accent != _saved.Accent || (_accent == AccentChoice.Custom && _customAccent != _saved.CustomAccent))
            count++;
        if (_interfaceScale != _saved.InterfaceScale)
            count++;
        if (_desktopNotifications != _saved.DesktopNotifications)
            count++;
        if (_notifyMentions != _saved.NotifyMentions)
            count++;
        if (_notifyJobFailures != _saved.NotifyJobFailures)
            count++;
        if (_notifyComments != _saved.NotifyComments)
            count++;
        if (_notifyWeeklyDigest != _saved.NotifyWeeklyDigest)
            count++;
        if (_quietHours != _saved.QuietHours)
            count++;

        DirtyCount = count;
        IsDirty = count > 0;
        BannerText =
            count == 1
                ? "You have unsaved changes — 1 setting changed on this page."
                : $"You have unsaved changes — {count} settings changed on this page.";
    }
}
