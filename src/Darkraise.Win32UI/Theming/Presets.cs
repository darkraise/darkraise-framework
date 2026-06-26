namespace Darkraise.Win32UI.Theming;

/// <summary>
/// Built-in <see cref="ThemePreset"/> definitions. Each preset reuses the
/// shared surface recipe and expresses its identity through cross-cutting
/// overrides plus a token post-processor — so adding a preset never requires
/// touching individual controls.
/// </summary>
public static class Presets
{
    public static PresetDefinition For(ThemePreset preset) => DefaultDef;

    // ── Default ────────────────────────────────────────────────────────────
    private static readonly PresetDefinition DefaultDef = new()
    {
        Preset = ThemePreset.Default,
        Name = "Default",
        Surface = SurfaceStyles.Default,
    };
}
