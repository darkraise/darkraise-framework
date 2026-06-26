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
            ThemePreset.Fluent => FluentDef,
            _ => DefaultDef,
        };

    // ── Default ────────────────────────────────────────────────────────────
    private static readonly PresetDefinition DefaultDef = new()
    {
        Preset = ThemePreset.Default,
        Name = "Default",
        Surface = SurfaceStyles.Default,
    };

    // ── Fluent (Windows 11 Mica) ─────────────────────────────────────────────
    // A native-feeling desktop material: solid low-chroma canvas, soft low-contrast
    // borders (separation comes from surface tints, not hard lines), and a faintly
    // translucent overlay so flyouts read as Acrylic. Real Mica is applied to the
    // window frame at the HWND level (see WindowsBackdrop / Window.ApplyWindowTheme)
    // on supported Windows builds; the material below carries the look everywhere else.
    private static readonly PresetDefinition FluentDef = new()
    {
        Preset = ThemePreset.Fluent,
        Name = "Fluent",
        Surface = SurfaceStyles.Default,
        PostProcess = (t, mode) =>
        {
            bool dark = mode == AppTheme.Dark;

            // Soft, low-contrast borders — Fluent leans on surface elevation, not lines.
            var border = dark ? new Color(255, 255, 255, 20) : new Color(15, 23, 42, 18);
            var borderSubtle = dark ? new Color(255, 255, 255, 12) : new Color(15, 23, 42, 10);

            return t with
            {
                Border = border,
                BorderDefault = border,
                BorderSubtle = borderSubtle,
                // Flyouts (menus, popovers) read as Acrylic: a faint translucency over the
                // blurred backdrop, with a legible floor so content stays readable.
                SurfaceOverlay = t.SurfaceOverlay.WithAlpha(dark ? (byte)238 : (byte)242),
            };
        },
    };
}
