namespace Darkraise.Win32UIShowcase.Settings;

using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Theming;

/// <summary>The Appearance card's accent selection: five fixed presets plus a custom color.</summary>
public enum AccentChoice
{
    Teal,
    Blue,
    Violet,
    Indigo,
    Cyan,
    Custom,
}

/// <summary>One row of the Keyboard-shortcuts card (spec §4: the list is fixed and read-only).</summary>
public sealed record ShortcutDefinition(string Group, string Name, string[] Keys);

/// <summary>
/// The Halcyon settings value set (spec §4). The ViewModel keeps two of these: the saved
/// snapshot and the current values; dirty tracking is the field-by-field difference.
/// </summary>
public sealed class SettingsModel
{
    public bool LaunchAtStartup { get; set; }
    public bool ReopenLastWorkspace { get; set; }
    public string Language { get; set; } = "";
    public string DefaultProjectFolder { get; set; } = "";
    public ThemeMode ThemeMode { get; set; }
    public AccentChoice Accent { get; set; }
    public Color CustomAccent { get; set; }
    public double InterfaceScale { get; set; }
    public bool DesktopNotifications { get; set; }
    public bool NotifyMentions { get; set; }
    public bool NotifyJobFailures { get; set; }
    public bool NotifyComments { get; set; }
    public bool NotifyWeeklyDigest { get; set; }
    public string QuietHours { get; set; } = "";

    public SettingsModel Clone() => (SettingsModel)MemberwiseClone();

    /// <summary>
    /// Factory defaults — the spec's "saved" column. <paramref name="themeMode"/> lets the app
    /// seed the snapshot from the live <see cref="ThemeManager.Mode"/> at open so the window
    /// never boots theme-dirty; "Reset all settings" uses the parameterless default (Dark, the
    /// showcase boot theme).
    /// </summary>
    public static SettingsModel CreateDefaults(ThemeMode themeMode = ThemeMode.Dark) =>
        new()
        {
            LaunchAtStartup = false,
            ReopenLastWorkspace = false,
            Language = "English (United States)",
            DefaultProjectFolder = @"D:\Projects\Halcyon",
            ThemeMode = themeMode,
            Accent = AccentChoice.Teal,
            CustomAccent = new Color(225, 29, 72),
            InterfaceScale = 100,
            DesktopNotifications = true,
            NotifyMentions = false,
            NotifyJobFailures = false,
            NotifyComments = false,
            NotifyWeeklyDigest = false,
            QuietHours = "10:00 PM – 7:00 AM",
        };

    /// <summary>
    /// The seeded current values: the saved snapshot plus the four spec-mandated deltas, so the
    /// app opens matching the mockup ("4 settings changed") with Discard and Save demonstrable
    /// from first launch.
    /// </summary>
    public static SettingsModel SeedCurrent(SettingsModel saved)
    {
        var current = saved.Clone();
        current.LaunchAtStartup = true;
        current.InterfaceScale = 125;
        current.NotifyMentions = true;
        current.NotifyJobFailures = true;
        return current;
    }

    public static readonly IReadOnlyList<string> LanguageOptions =
    [
        "English (United States)",
        "German",
        "French",
        "Russian",
        "Vietnamese",
        "Chinese (Simplified)",
        "Japanese",
        "Korean",
    ];

    public static readonly IReadOnlyList<string> QuietHoursOptions =
    [
        "Off",
        "9:00 PM – 6:00 AM",
        "10:00 PM – 7:00 AM",
        "11:00 PM – 8:00 AM",
    ];

    public static readonly IReadOnlyList<ShortcutDefinition> Shortcuts =
    [
        new("Global", "Quick search", ["Ctrl", "K"]),
        new("Global", "Command palette", ["Ctrl", "Shift", "P"]),
        new("Global", "Toggle sidebar", ["Ctrl", "B"]),
        new("Editor", "Rename symbol", ["F2"]),
        new("Editor", "Format document", ["Alt", "Shift", "F"]),
        new("Editor", "Toggle full screen", ["F11"]),
    ];

    public const string VersionText = "Halcyon 2.4.1 (64-bit)";
    public const string IdentityText = "Signed in as quang@halcyon.app";
    public const string InitialLastSavedText = "Last saved 2 min ago";
    public const string CacheSizeText = "1.2 GB";
}
