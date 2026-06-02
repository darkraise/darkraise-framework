namespace Darkraise.Win32UI.Controls;

using Darkraise.Win32UI.Theming;

/// <summary>
/// Shared semantic colour variant for status / feedback components — Banner,
/// Alert, Dialog, AlertDialog, Toast, Sonner. <see cref="Default"/> is neutral,
/// <see cref="Accent"/> tracks the active accent, and the rest map to the matching
/// <see cref="ThemeTokens"/> colour set.
/// </summary>
public enum SemanticVariant
{
    Default,
    Accent,
    Destructive,
    Warning,
    Success,
    Info,
}

internal static class SemanticVariantExtensions
{
    /// <summary>
    /// The token colour set backing this variant, or <c>null</c> for the neutral
    /// <see cref="SemanticVariant.Default"/>. Used by token-driven components
    /// (Alert, Dialog, Toast) for border / accent / icon colours.
    /// </summary>
    public static ColorSet? Colors(this SemanticVariant variant, ThemeTokens tokens) =>
        variant switch
        {
            SemanticVariant.Accent => tokens.Primary,
            SemanticVariant.Destructive => tokens.Destructive,
            SemanticVariant.Warning => tokens.Warning,
            SemanticVariant.Success => tokens.Success,
            SemanticVariant.Info => tokens.Info,
            _ => null,
        };

    /// <summary>
    /// The accent palette preset backing this variant's tints, or <c>null</c> for
    /// the neutral <see cref="SemanticVariant.Default"/>. <see cref="SemanticVariant.Accent"/>
    /// resolves to the active accent. Used by tinted-surface components (Banner).
    /// </summary>
    public static AccentPreset? Preset(this SemanticVariant variant) =>
        variant switch
        {
            SemanticVariant.Accent => ThemeManager.Accent,
            SemanticVariant.Destructive => AccentPreset.Red,
            SemanticVariant.Warning => AccentPreset.Amber,
            SemanticVariant.Success => AccentPreset.Emerald,
            SemanticVariant.Info => AccentPreset.Blue,
            _ => null,
        };
}
