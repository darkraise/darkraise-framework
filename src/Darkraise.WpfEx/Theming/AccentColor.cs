using System.Windows.Media;

namespace Darkraise.WpfEx.Theming;

/// <summary>
/// Identifies a preset accent color by name.
/// Used in XAML to select the accent color for <see cref="DarkraiseThemeDictionary"/>.
/// </summary>
public enum AppAccent
{
    /// <summary>Use the theme default accent color (no override).</summary>
    Default,
    Red,
    Orange,
    Amber,
    Yellow,
    Lime,
    Green,
    Teal,
    Cyan,
    Sky,
    Blue,
    Indigo,
    Violet,
    Purple,
    Pink,
    Rose,
}

/// <summary>
/// Represents a named preset accent color with its recommended foreground.
/// </summary>
/// <param name="Name">Display name.</param>
/// <param name="Value">The accent background color.</param>
/// <param name="Foreground">Recommended text color on this accent background.</param>
public record AccentColor(string Name, Color Value, Color Foreground);

/// <summary>
/// Provides a curated set of accent colors covering the full hue spectrum.
/// Inspired by Tailwind CSS 500-shade palette. Foreground colors follow
/// Tailwind conventions: white text on most saturated colors, dark text
/// on bright colors (Yellow, Lime).
/// </summary>
public static class AccentColors
{
    private static readonly Color White = Colors.White;
    private static readonly Color Dark = Color.FromRgb(0x1B, 0x1B, 0x1F);

    public static AccentColor Red { get; } = new("Red", Hex("#EF4444"), White);
    public static AccentColor Orange { get; } = new("Orange", Hex("#F97316"), White);
    public static AccentColor Amber { get; } = new("Amber", Hex("#F59E0B"), Dark);
    public static AccentColor Yellow { get; } = new("Yellow", Hex("#EAB308"), Dark);
    public static AccentColor Lime { get; } = new("Lime", Hex("#84CC16"), Dark);
    public static AccentColor Green { get; } = new("Green", Hex("#22C55E"), White);
    public static AccentColor Teal { get; } = new("Teal", Hex("#14B8A6"), White);
    public static AccentColor Cyan { get; } = new("Cyan", Hex("#06B6D4"), White);
    public static AccentColor Sky { get; } = new("Sky", Hex("#0EA5E9"), White);
    public static AccentColor Blue { get; } = new("Blue", Hex("#3B82F6"), White);
    public static AccentColor Indigo { get; } = new("Indigo", Hex("#6366F1"), White);
    public static AccentColor Violet { get; } = new("Violet", Hex("#8B5CF6"), White);
    public static AccentColor Purple { get; } = new("Purple", Hex("#A855F7"), White);
    public static AccentColor Pink { get; } = new("Pink", Hex("#EC4899"), White);
    public static AccentColor Rose { get; } = new("Rose", Hex("#F43F5E"), White);

    /// <summary>
    /// All preset accent colors in hue order (red → rose, full spectrum).
    /// </summary>
    public static IReadOnlyList<AccentColor> All { get; } =
    [Red, Orange, Amber, Yellow, Lime, Green, Teal, Cyan, Sky, Blue, Indigo, Violet, Purple, Pink, Rose];

    /// <summary>
    /// Resolves an <see cref="AppAccent"/> enum value to its <see cref="AccentColor"/>.
    /// Returns null for <see cref="AppAccent.Default"/>.
    /// </summary>
    public static AccentColor? FromAppAccent(AppAccent accent) =>
        accent switch
        {
            AppAccent.Red => Red,
            AppAccent.Orange => Orange,
            AppAccent.Amber => Amber,
            AppAccent.Yellow => Yellow,
            AppAccent.Lime => Lime,
            AppAccent.Green => Green,
            AppAccent.Teal => Teal,
            AppAccent.Cyan => Cyan,
            AppAccent.Sky => Sky,
            AppAccent.Blue => Blue,
            AppAccent.Indigo => Indigo,
            AppAccent.Violet => Violet,
            AppAccent.Purple => Purple,
            AppAccent.Pink => Pink,
            AppAccent.Rose => Rose,
            _ => null,
        };

    private static Color Hex(string hex) => (Color)ColorConverter.ConvertFromString(hex);
}
