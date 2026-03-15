using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Media;
using Darkraise.WpfEx.Theming;

namespace Darkraise.WpfEx;

/// <summary>
/// Provides runtime access to theme properties.
/// Changes propagate immediately to all controls using DynamicResource bindings.
/// </summary>
public static class DarkraiseTheme
{
    private const string FontFamilyKey = "Darkraise.FontFamily";
    private const string MonoFontFamilyKey = "Darkraise.FontFamily.Mono";

    private static Color? _customPrimaryColor;
    private static Color? _customPrimaryForeground;
    private static bool _themeChangedSubscribed;

    // All resource keys affected by SetPrimaryColor
    private static readonly string[] PrimaryColorKeys =
    [
        "Darkraise.Color.Primary",
        "Darkraise.Brush.Primary",
        "Darkraise.Color.Primary.Foreground",
        "Darkraise.Brush.Primary.Foreground",
        "Darkraise.Color.Primary.Hover",
        "Darkraise.Brush.Primary.Hover",
        "Darkraise.Color.Primary.Pressed",
        "Darkraise.Brush.Primary.Pressed",
        "Darkraise.Color.Primary.Subtle",
        "Darkraise.Brush.Primary.Subtle",
        "Darkraise.Color.Border.Focus",
        "Darkraise.Brush.Border.Focus",
        "Darkraise.Color.Selection",
        "Darkraise.Brush.Selection",
        "Darkraise.Color.Highlight",
        "Darkraise.Brush.Highlight",
    ];

    /// <summary>
    /// Gets or sets the primary font family used by all themed controls.
    /// </summary>
    public static FontFamily FontFamily
    {
        get => Application.Current.Resources[FontFamilyKey] as FontFamily
               ?? new FontFamily("Segoe UI");
        set => Application.Current.Resources[FontFamilyKey] = value;
    }

    /// <summary>
    /// Gets or sets the monospace font family used for code/mono content.
    /// </summary>
    public static FontFamily MonoFontFamily
    {
        get => Application.Current.Resources[MonoFontFamilyKey] as FontFamily
               ?? new FontFamily("Consolas");
        set => Application.Current.Resources[MonoFontFamilyKey] = value;
    }

    /// <summary>
    /// Gets the current primary accent color, or null if using theme default.
    /// </summary>
    public static Color? PrimaryColor => _customPrimaryColor;

    /// <summary>
    /// Sets the primary accent color and updates all derived color tokens.
    /// Hover, pressed, subtle, selection, and highlight variants are computed automatically.
    /// The custom color persists across theme toggles.
    /// </summary>
    /// <param name="color">The primary accent color.</param>
    /// <param name="foreground">
    /// Optional explicit foreground (text) color for use on the primary background.
    /// When null, the foreground is computed automatically using a perceptual luminance threshold.
    /// Preset <see cref="Theming.AccentColor"/> values include a hand-tuned foreground
    /// that matches Tailwind CSS conventions.
    /// </param>
    public static void SetPrimaryColor(Color color, Color? foreground = null)
    {
        _customPrimaryColor = color;
        _customPrimaryForeground = foreground;
        EnsureThemeChangedSubscription();
        ApplyPrimaryColor(color, foreground);
    }

    /// <summary>
    /// Removes the custom primary color and restores theme defaults.
    /// </summary>
    public static void ResetPrimaryColor()
    {
        _customPrimaryColor = null;
        _customPrimaryForeground = null;
        var resources = Application.Current.Resources;
        foreach (var key in PrimaryColorKeys)
            resources.Remove(key);
    }

    /// <summary>
    /// Loads a font from a file (.ttf/.otf) and sets it as the primary theme font.
    /// </summary>
    public static void SetFontFromFile(string filePath)
    {
        FontFamily = LoadFontFromFile(filePath);
    }

    /// <summary>
    /// Loads a font from a file (.ttf/.otf) and sets it as the monospace theme font.
    /// </summary>
    public static void SetMonoFontFromFile(string filePath)
    {
        MonoFontFamily = LoadFontFromFile(filePath);
    }

    /// <summary>
    /// Creates a <see cref="FontFamily"/> from a font file path (.ttf/.otf).
    /// </summary>
    public static FontFamily LoadFontFromFile(string filePath)
    {
        var fullPath = Path.GetFullPath(filePath);
        var glyphTypeface = new GlyphTypeface(new Uri(fullPath));
        var familyName = glyphTypeface.FamilyNames.TryGetValue(
            CultureInfo.CurrentCulture, out var localized)
            ? localized
            : glyphTypeface.FamilyNames.Values.First();
        var directory = Path.GetDirectoryName(fullPath)!.Replace('\\', '/');
        return new FontFamily(new Uri($"file:///{directory}/"), $"./#{familyName}");
    }

    private static void ApplyPrimaryColor(Color color, Color? explicitForeground = null)
    {
        var resources = Application.Current.Resources;
        bool isDark = ThemeManager.CurrentTheme == AppTheme.Dark;

        var foreground = explicitForeground ?? ColorHelper.ContrastForeground(color);
        var hover = isDark ? ColorHelper.Lighten(color, 0.08) : ColorHelper.Darken(color, 0.08);
        var pressed = isDark ? ColorHelper.Lighten(color, 0.15) : ColorHelper.Darken(color, 0.15);
        var subtle = ColorHelper.WithAlpha(color, 0x14);
        var selection = ColorHelper.WithAlpha(color, 0x33);
        var highlight = ColorHelper.WithAlpha(color, 0x1A);

        // Color resources
        resources["Darkraise.Color.Primary"] = color;
        resources["Darkraise.Color.Primary.Foreground"] = foreground;
        resources["Darkraise.Color.Primary.Hover"] = hover;
        resources["Darkraise.Color.Primary.Pressed"] = pressed;
        resources["Darkraise.Color.Primary.Subtle"] = subtle;
        resources["Darkraise.Color.Border.Focus"] = color;
        resources["Darkraise.Color.Selection"] = selection;
        resources["Darkraise.Color.Highlight"] = highlight;

        // Brush resources
        resources["Darkraise.Brush.Primary"] = FreezeBrush(new SolidColorBrush(color));
        resources["Darkraise.Brush.Primary.Foreground"] = FreezeBrush(new SolidColorBrush(foreground));
        resources["Darkraise.Brush.Primary.Hover"] = FreezeBrush(new SolidColorBrush(hover));
        resources["Darkraise.Brush.Primary.Pressed"] = FreezeBrush(new SolidColorBrush(pressed));
        resources["Darkraise.Brush.Primary.Subtle"] = FreezeBrush(new SolidColorBrush(subtle));
        resources["Darkraise.Brush.Border.Focus"] = FreezeBrush(new SolidColorBrush(color));
        resources["Darkraise.Brush.Selection"] = FreezeBrush(new SolidColorBrush(selection));
        resources["Darkraise.Brush.Highlight"] = FreezeBrush(new SolidColorBrush(highlight));
    }

    private static SolidColorBrush FreezeBrush(SolidColorBrush brush)
    {
        brush.Freeze();
        return brush;
    }

    private static void EnsureThemeChangedSubscription()
    {
        if (_themeChangedSubscribed) return;
        _themeChangedSubscribed = true;
        ThemeManager.ThemeChanged += OnThemeChanged;
    }

    private static void OnThemeChanged(object? sender, AppTheme e)
    {
        if (_customPrimaryColor is { } color)
            ApplyPrimaryColor(color, _customPrimaryForeground);
    }
}
