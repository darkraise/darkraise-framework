namespace Darkraise.Win32UI.Theming;

using Darkraise.Win32UI.Graphics;

/// <summary>
/// Built-in <see cref="ThemePreset"/> definitions. Each preset reuses the
/// shared surface recipe and expresses its identity through cross-cutting
/// overrides plus a token post-processor — so adding a preset never requires
/// touching individual controls.
/// </summary>
public static class Presets
{
    public static PresetDefinition For(ThemePreset preset) =>
        preset switch
        {
            ThemePreset.Glass => GlassDef,
            ThemePreset.SciFi => SciFiDef,
            _ => DefaultDef,
        };

    // ── Default ────────────────────────────────────────────────────────────
    private static readonly PresetDefinition DefaultDef = new()
    {
        Preset = ThemePreset.Default,
        Name = "Default",
        Surface = SurfaceStyles.Default,
    };

    // ── Glass ──────────────────────────────────────────────────────────────
    // Frosted translucent surfaces over a tinted gradient canvas. The surface
    // ROLE colors get their alpha lowered so the gradient page reads through;
    // inputs/buttons (which read Background/Primary directly) stay solid.
    private static readonly PresetDefinition GlassDef = new()
    {
        Preset = ThemePreset.Glass,
        Name = "Glass",
        Surface = SurfaceStyles.Default,
        BackgroundOverride = BackgroundStyle.Gradient,
        PostProcess = (t, mode) =>
        {
            bool dark = mode == AppTheme.Dark;
            // Alpha tiers — dark glass is very transparent (frosted edge),
            // light glass stays mostly opaque white frost. Overlays keep a
            // higher floor so menus/popovers remain legible over busy content.
            byte aRaised = dark ? (byte)150 : (byte)205;
            byte aOverlay = dark ? (byte)225 : (byte)238;
            byte aChrome = dark ? (byte)170 : (byte)210;
            byte aSunken = dark ? (byte)140 : (byte)200;

            var border = dark ? new Color(255, 255, 255, 38) : new Color(15, 23, 42, 28);
            var borderSubtle = dark ? new Color(255, 255, 255, 22) : new Color(15, 23, 42, 16);

            return t with
            {
                SurfaceRaised = t.SurfaceRaised.WithAlpha(aRaised),
                SurfaceOverlay = t.SurfaceOverlay.WithAlpha(aOverlay),
                SurfaceSidebar = t.SurfaceSidebar.WithAlpha(aChrome),
                SurfaceHeader = t.SurfaceHeader.WithAlpha(aChrome),
                SurfaceSunken = t.SurfaceSunken.WithAlpha(aSunken),
                Border = border,
                BorderDefault = border,
                BorderSubtle = borderSubtle,
            };
        },
    };

    // ── Sci-fi ─────────────────────────────────────────────────────────────
    // Dark HUD: sharp corners, mono type, deepened surfaces, primary-color edge
    // glow in place of neutral drop shadows, primary-tinted borders.
    private static readonly PresetDefinition SciFiDef = new()
    {
        Preset = ThemePreset.SciFi,
        Name = "Sci-fi",
        Surface = SurfaceStyles.Default,
        FontFamily = "Consolas",
        RadiusOverride = Radius.Sharp,
        PostProcess = (t, mode) =>
        {
            bool dark = mode == AppTheme.Dark;
            var p = t.Primary.Base;

            // Deepen surfaces in dark mode so the glow reads as emission.
            Color Deepen(Color c, float amt) => dark ? Color.Lerp(c, Color.Black, amt) : c;

            var bg = Deepen(t.Background, 0.45f);
            var raised = Deepen(t.SurfaceRaised, 0.30f);
            var overlay = Deepen(t.SurfaceOverlay, 0.20f);
            var sunken = Deepen(t.SurfaceSunken, 0.35f);
            var sidebar = Deepen(t.SurfaceSidebar, 0.45f);
            var header = Deepen(t.SurfaceHeader, 0.35f);

            // Edge glow ramps — colored box-shadows (offset 0) form the HUD halo.
            static BoxShadow Glow(float blur, float spread, Color c) => new(0, 0, blur, spread, c);
            ReadOnlyMemory<BoxShadow> low = new BoxShadow[] { Glow(8, 0, p.WithAlpha(70)) };
            ReadOnlyMemory<BoxShadow> medium = new BoxShadow[] { Glow(6, 0, p.WithAlpha(150)), Glow(20, 0, p.WithAlpha(90)) };
            ReadOnlyMemory<BoxShadow> high = new BoxShadow[]
            {
                Glow(8, 0, p.WithAlpha(180)),
                Glow(28, 0, p.WithAlpha(110)),
                Glow(60, 1, p.WithAlpha(55)),
            };
            ReadOnlyMemory<BoxShadow> button = new BoxShadow[] { Glow(6, 0, p.WithAlpha(110)) };

            return t with
            {
                Background = bg,
                SurfaceBase = bg,
                SurfaceRaised = raised,
                SurfaceOverlay = overlay,
                SurfaceSunken = sunken,
                SurfaceSidebar = sidebar,
                SurfaceHeader = header,

                Border = p.WithAlpha(120),
                BorderDefault = p.WithAlpha(120),
                BorderSubtle = p.WithAlpha(55),
                BorderHover = p.WithAlpha(200),
                BorderFocus = p,

                ElevationLow = low,
                ElevationMedium = medium,
                ElevationHigh = high,
                CardElevationLow = low,
                CardElevationMedium = medium,
                CardElevationHigh = high,
                ShadowButton = button,

                FontFamily = "Consolas",
            };
        },
    };
}
