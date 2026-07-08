namespace Darkraise.Win32UI.Controls;

using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Theming;

/// <summary>
/// Customizes every visible piece of a <see cref="Window"/>'s chrome — body
/// background, border, shadow, title bar colors, system button styles, corner
/// radius, resize-grip thickness. Each property is nullable so the window
/// falls back to a theme-derived default when an override is not specified.
/// </summary>
/// <remarks>
/// A single <see cref="WindowChrome"/> is mutable and reusable: assign one to
/// <see cref="Window.Chrome"/>, mutate fields at any time, and call
/// <see cref="Window.RefreshChrome"/> (or change a theme axis) to repaint.
/// </remarks>
public sealed class WindowChrome
{
    // ── Geometry ──

    /// <summary>Title-bar strip height in DIPs. Default 36.</summary>
    public int TitleBarHeight { get; set; } = 36;

    /// <summary>
    /// Width of each system caption button (min/max/close). Default 46 — the
    /// Windows 11-native caption-button cell width.
    /// </summary>
    public int SystemButtonWidth { get; set; } = 46;

    /// <summary>
    /// Thickness of the invisible resize grip along each edge of the window
    /// (used for HTLEFT/HTRIGHT/HTTOP/HTBOTTOM hit-test bands). Default 6.
    /// </summary>
    public int ResizeBorderThickness { get; set; } = 6;

    /// <summary>
    /// Corner radius applied to the painted body (the border + body fill).
    /// Independent of the DWM corner preference, which rounds the outer
    /// window frame. Default <see cref="CornerRadius.Zero"/>.
    /// </summary>
    public CornerRadius CornerRadius { get; set; } = CornerRadius.Zero;

    /// <summary>
    /// Thickness of an optional painted border drawn just inside the client area.
    /// Set to 0 (default) for no painted border — the window's edge border is the
    /// DWM frame line (see <see cref="Window"/>). Note: this paints at the client
    /// edge, which the non-client frame insets from the true window edge, so it
    /// reads as an inner border; it exists only for windows that want that.
    /// </summary>
    public float BorderThickness { get; set; }

    // ── Colors (null = inherit from theme tokens) ──

    /// <summary>Window body background. Defaults to <see cref="ThemeTokens.SurfaceBase"/>.</summary>
    public Color? Background { get; set; }

    /// <summary>Painted border color. Defaults to <see cref="ThemeTokens.WindowBorderColor"/>.</summary>
    public Color? BorderColor { get; set; }

    /// <summary>Title-bar background when the window is active.</summary>
    public Color? CaptionBackground { get; set; }

    /// <summary>Title-bar foreground (icon + text) when the window is active.</summary>
    public Color? CaptionForeground { get; set; }

    /// <summary>Title-bar background when the window is inactive.</summary>
    public Color? CaptionInactiveBackground { get; set; }

    /// <summary>Title-bar foreground when the window is inactive.</summary>
    public Color? CaptionInactiveForeground { get; set; }

    // ── System buttons ──

    /// <summary>Glyph color for min/max/restore (and close at rest).</summary>
    public Color? SystemButtonForeground { get; set; }

    /// <summary>Inactive glyph color (when the window is unfocused).</summary>
    public Color? SystemButtonInactiveForeground { get; set; }

    /// <summary>Background fill on hover for min/max/restore.</summary>
    public Color? SystemButtonHoverBackground { get; set; }

    /// <summary>Background fill on press for min/max/restore.</summary>
    public Color? SystemButtonPressedBackground { get; set; }

    /// <summary>Background fill on hover for the close button.</summary>
    public Color? CloseButtonHoverBackground { get; set; }

    /// <summary>Glyph color on hover for the close button.</summary>
    public Color? CloseButtonHoverForeground { get; set; }

    /// <summary>Background fill on press for the close button.</summary>
    public Color? CloseButtonPressedBackground { get; set; }

    // ── Shadow ──

    /// <summary>
    /// Painted (client-area) shadow ramp. Defaults to empty — the window
    /// relies on DWM's outer-frame drop shadow instead. Override to paint a
    /// custom shadow on top of the body (e.g. for borderless tool windows).
    /// </summary>
    public ReadOnlyMemory<BoxShadow> Shadow { get; set; }

    // ── DWM caption tint (used when no custom TitleBar is set) ──

    /// <summary>
    /// When <see cref="Window.TitleBar"/> is null, the native caption is kept
    /// and its color is set via DWM. This is the accent-tint ratio applied
    /// against the theme surface (0 = pure surface, 1 = pure accent). Default 0.30.
    /// </summary>
    public float DwmCaptionAccentRatio { get; set; } = 0.30f;

    // ── Resolved getters ──

    internal Color ResolveBackground(ThemeTokens t) => Background ?? t.SurfaceBase;

    internal Color ResolveBorderColor(ThemeTokens t) => BorderColor ?? t.WindowBorderColor;

    // The caption uses the elevation ramp (Surface2 active, Surface1 inactive) rather than the
    // header/sidebar surfaces, which collapse to SurfaceBase in some theme/state combinations
    // (e.g. inactive in dark, active in light) and make the title bar blend into the window body.
    // Surface1/2 stay distinct from SurfaceBase in both themes, so the title bar reads as chrome.
    internal Color ResolveCaptionBackground(ThemeTokens t, bool active)
    {
        if (active)
            return CaptionBackground ?? (t.AccentTitleBar ? t.Primary.Base : t.Surface2);
        return CaptionInactiveBackground
            ?? CaptionBackground
            ?? (t.AccentTitleBar ? Color.Lerp(t.Primary.Base, t.Surface1, 0.5f) : t.Surface1);
    }

    internal Color ResolveCaptionForeground(ThemeTokens t, bool active)
    {
        if (active)
            return CaptionForeground ?? (t.AccentTitleBar ? t.Primary.Foreground : t.Foreground);
        return CaptionInactiveForeground
            ?? CaptionForeground
            ?? (t.AccentTitleBar ? InactiveAccentForeground(t) : t.ForegroundMuted);
    }

    internal Color ResolveSystemButtonForeground(ThemeTokens t, bool active)
    {
        if (active)
            return SystemButtonForeground ?? (t.AccentTitleBar ? t.Primary.Foreground : t.Foreground);
        return SystemButtonInactiveForeground
            ?? SystemButtonForeground
            ?? (t.AccentTitleBar ? InactiveAccentForeground(t) : t.ForegroundMuted);
    }

    // The inactive accent caption fill lerps halfway toward Surface1, which is LIGHT in light
    // mode — a dimmed near-white Primary.Foreground lands at ~1.05:1 contrast there (invisible).
    // Derive the ink from the actual fill's luminance instead: dark ink dimmed toward the fill
    // on a light caption (~6.3:1), the original dimmed white on a dark one (~3.8:1).
    private static Color InactiveAccentForeground(ThemeTokens t)
    {
        var fill = Color.Lerp(t.Primary.Base, t.Surface1, 0.5f);
        bool lightFill = ColorHelper.GetLuminance(fill) > 0.40;
        return ColorHelper.ShiftLightness(ColorHelper.GetContrastForeground(fill), lightFill ? 0.18f : -0.25f);
    }

    internal Color ResolveSystemButtonHoverBackground(ThemeTokens t) =>
        SystemButtonHoverBackground ?? CaptionButtonOverlay(t, 0.10f);

    internal Color ResolveSystemButtonPressedBackground(ThemeTokens t) =>
        SystemButtonPressedBackground ?? CaptionButtonOverlay(t, 0.18f);

    // Translucent overlay of the caption foreground (near-white on a dark/accent
    // caption, near-black on a light caption) used for min/max hover & press.
    // A solid Surface2 hover was invisible because the active caption is itself
    // Surface2; an alpha overlay always reads against the caption background.
    private static Color CaptionButtonOverlay(ThemeTokens t, float alpha)
    {
        var fg = t.AccentTitleBar ? t.Primary.Foreground : t.Foreground;
        return fg.WithAlpha((byte)(alpha * 255f));
    }

    internal Color ResolveCloseHoverBackground(ThemeTokens t) => CloseButtonHoverBackground ?? t.Destructive.Base;

    internal Color ResolveCloseHoverForeground(ThemeTokens t) => CloseButtonHoverForeground ?? t.Destructive.Foreground;

    internal Color ResolveClosePressedBackground(ThemeTokens t) =>
        CloseButtonPressedBackground ?? Darken(ResolveCloseHoverBackground(t), 0.18f);

    private static Color Darken(Color c, float amount)
    {
        var t = 1f - amount;
        return new Color((byte)(c.R * t), (byte)(c.G * t), (byte)(c.B * t), c.A);
    }
}
