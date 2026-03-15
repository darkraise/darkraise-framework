using System.Windows;
using System.Windows.Markup;

namespace Darkraise.WpfEx.Theming;

/// <summary>
/// A resource dictionary that activates the Darkraise theme framework.
/// Use in App.xaml MergedDictionaries to apply theming with a single line.
/// </summary>
/// <example>
/// <code>
/// &lt;theming:DarkraiseThemeDictionary Theme="Dark" Accent="Blue" /&gt;
/// </code>
/// </example>
[Localizability(LocalizationCategory.Ignore)]
[Ambient]
[UsableDuringInitialization(true)]
public class DarkraiseThemeDictionary : ResourceDictionary
{
    private AppTheme _theme = AppTheme.Dark;
    private AppAccent _accent = AppAccent.Default;

    /// <summary>
    /// Gets or sets the initial theme. Defaults to <see cref="AppTheme.Dark"/>.
    /// </summary>
    public AppTheme Theme
    {
        get => _theme;
        set
        {
            if (_theme == value && MergedDictionaries.Count > 0)
                return;

            _theme = value;
            ApplyTheme();
        }
    }

    /// <summary>
    /// Gets or sets the accent (primary) color from the preset palette.
    /// Defaults to <see cref="AppAccent.Default"/> (uses the theme's built-in primary color).
    /// </summary>
    /// <example>
    /// <code>
    /// &lt;theming:DarkraiseThemeDictionary Theme="Dark" Accent="Blue" /&gt;
    /// &lt;theming:DarkraiseThemeDictionary Theme="Light" Accent="Rose" /&gt;
    /// </code>
    /// </example>
    public AppAccent Accent
    {
        get => _accent;
        set
        {
            _accent = value;
            ApplyAccent();
        }
    }

    public DarkraiseThemeDictionary()
    {
        ApplyTheme();
    }

    private void ApplyTheme()
    {
        MergedDictionaries.Clear();
        MergedDictionaries.Add(new ResourceDictionary { Source = ThemeManager.GetColorsUri(_theme) });
        MergedDictionaries.Add(new ResourceDictionary { Source = ThemeManager.ThemeResourceUri });
        ThemeManager.Attach(this, _theme);
        ApplyAccent();
    }

    private void ApplyAccent()
    {
        var preset = AccentColors.FromAppAccent(_accent);
        if (preset is not null)
            DarkraiseTheme.SetPrimaryColor(preset.Value, preset.Foreground);
        else
            DarkraiseTheme.ResetPrimaryColor();
    }
}
