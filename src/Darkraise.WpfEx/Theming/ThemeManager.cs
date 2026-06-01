using System.Windows;

namespace Darkraise.WpfEx.Theming;

/// <summary>
/// Manages application theme switching at runtime.
/// </summary>
public static class ThemeManager
{
    private static DarkraiseThemeDictionary? _themeDictionary;

    private static readonly Uri LightColorsUri = new(
        "pack://application:,,,/Darkraise.WpfEx;component/Themes/Colors/Colors.Light.xaml",
        UriKind.Absolute
    );

    private static readonly Uri DarkColorsUri = new(
        "pack://application:,,,/Darkraise.WpfEx;component/Themes/Colors/Colors.Dark.xaml",
        UriKind.Absolute
    );

    internal static readonly Uri ThemeResourceUri = new(
        "pack://application:,,,/Darkraise.WpfEx;component/Themes/Theme.xaml",
        UriKind.Absolute
    );

    /// <summary>
    /// Raised after the theme has been changed.
    /// </summary>
    public static event EventHandler<AppTheme>? ThemeChanged;

    /// <summary>
    /// Gets the currently active theme.
    /// </summary>
    public static AppTheme CurrentTheme { get; private set; }

    /// <summary>
    /// Gets whether the theme manager has been initialized.
    /// </summary>
    public static bool IsInitialized => _themeDictionary != null;

    /// <summary>
    /// Called by <see cref="DarkraiseThemeDictionary"/> to register itself.
    /// </summary>
    internal static void Attach(DarkraiseThemeDictionary dictionary, AppTheme theme)
    {
        _themeDictionary = dictionary;
        CurrentTheme = theme;
    }

    /// <summary>
    /// Initializes the theme manager programmatically and applies the specified theme.
    /// Use this when not using <see cref="DarkraiseThemeDictionary"/> in XAML.
    /// </summary>
    public static void Initialize(Application app, AppTheme theme = AppTheme.Dark)
    {
        ArgumentNullException.ThrowIfNull(app);

        if (_themeDictionary != null)
            return;

        var dict = new DarkraiseThemeDictionary { Theme = theme };
        app.Resources.MergedDictionaries.Add(dict);
    }

    /// <summary>
    /// Switches to the specified theme at runtime.
    /// </summary>
    public static void SetTheme(AppTheme theme)
    {
        if (_themeDictionary == null)
            throw new InvalidOperationException(
                "ThemeManager has not been initialized. Use DarkraiseThemeDictionary in App.xaml or call Initialize() first."
            );

        if (CurrentTheme == theme)
            return;

        var newColors = new ResourceDictionary { Source = GetColorsUri(theme) };
        var dictionaries = _themeDictionary.MergedDictionaries;

        if (dictionaries.Count > 0)
            dictionaries[0] = newColors;
        else
            dictionaries.Insert(0, newColors);

        CurrentTheme = theme;
        ThemeChanged?.Invoke(null, theme);
    }

    /// <summary>
    /// Toggles between Light and Dark themes.
    /// </summary>
    public static void ToggleTheme()
    {
        SetTheme(CurrentTheme == AppTheme.Light ? AppTheme.Dark : AppTheme.Light);
    }

    internal static Uri GetColorsUri(AppTheme theme) =>
        theme switch
        {
            AppTheme.Light => LightColorsUri,
            AppTheme.Dark => DarkColorsUri,
            _ => DarkColorsUri,
        };
}
