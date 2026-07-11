namespace Darkraise.Win32UI.Controls;

using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Theming;

/// <summary>
/// Shared semantic colour variant for status / feedback components — Banner,
/// Alert, ModalDialog, AlertDialog, Toast, Sonner. <see cref="Default"/> is neutral,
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

    /// <summary>
    /// Caller-supplied colour. Only meaningful for components that expose a custom-colour
    /// slot (Card / Box border); status components (Banner, Alert, Toast, …) treat it as
    /// <see cref="Default"/>.
    /// </summary>
    Custom,
}

internal static class SemanticVariantExtensions
{
    /// <summary>
    /// The token colour set backing this variant, or <c>null</c> for the neutral
    /// <see cref="SemanticVariant.Default"/>. Used by token-driven components
    /// (Alert, ModalDialog, Toast) for border / accent / icon colours.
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

    /// <summary>
    /// The border colour for a Card/Box variant, or <c>null</c> to keep the control's existing
    /// border (neutral <see cref="SemanticVariant.Default"/>). <see cref="SemanticVariant.Custom"/>
    /// uses <paramref name="custom"/>, falling back to the active accent when it is unset
    /// (alpha 0); the semantic variants use their token set's base colour.
    /// </summary>
    public static Color? ResolveBorder(this SemanticVariant variant, ThemeTokens tokens, Color custom) =>
        variant switch
        {
            SemanticVariant.Default => null,
            SemanticVariant.Custom => custom.A == 0 ? tokens.Primary.Base : custom,
            _ => variant.Colors(tokens)?.Base ?? tokens.Border,
        };

    /// <summary>
    /// The mandatory leading glyph for Alert/Banner's §3.4 subtle recipe — <c>null</c> for
    /// <see cref="SemanticVariant.Default"/> and <see cref="SemanticVariant.Accent"/>, which carry no
    /// fixed icon (feedback.md's Alert variants table: both are "optional", left to the caller).
    /// </summary>
    public static IconKind? FixedGlyph(this SemanticVariant variant) =>
        variant switch
        {
            SemanticVariant.Info => IconKind.Info,
            SemanticVariant.Success => IconKind.CircleCheck,
            SemanticVariant.Warning => IconKind.TriangleAlert,
            SemanticVariant.Destructive => IconKind.CircleX,
            _ => null,
        };
}
