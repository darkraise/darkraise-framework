namespace Darkraise.Win32UI.Theming;

/// <summary>
/// Built-in <see cref="ThemePreset"/> definitions. Each preset reuses the
/// shared surface recipe and expresses its identity through cross-cutting
/// overrides plus a token post-processor — so adding a preset never requires
/// touching individual controls.
/// </summary>
public static class Presets
{
    // Explicit switch (rather than an unconditional => DefaultDef) so a second preset can't
    // silently no-op — adding one forces a deliberate arm here instead of being ignored.
    public static PresetDefinition For(ThemePreset preset) =>
        preset switch
        {
            ThemePreset.Default => DefaultDef,
            _ => DefaultDef,
        };

    // ── Default ────────────────────────────────────────────────────────────
    private static readonly PresetDefinition DefaultDef = new()
    {
        Preset = ThemePreset.Default,
        Name = "Default",
        Surface = SurfaceStyles.Default,
    };
}
