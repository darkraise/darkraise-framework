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
    // Explicit switch with a throwing discard — so a second preset can't silently resolve to
    // Default; adding one forces a deliberate arm here instead of being ignored.
    public static PresetDefinition For(ThemePreset preset) =>
        preset switch
        {
            ThemePreset.Default => DefaultDef,
            ThemePreset.Flat => FlatDef,
            ThemePreset.Windows => WindowsAppearance.Definition,
            _ => throw new ArgumentOutOfRangeException(nameof(preset)),
        };

    // ── Default ────────────────────────────────────────────────────────────
    private static readonly PresetDefinition DefaultDef = new()
    {
        Preset = ThemePreset.Default,
        Name = "Default",
        Surface = SurfaceStyles.Default,
    };

    // ── Flat ───────────────────────────────────────────────────────────────
    // Colour tokens are untouched: Flat changes only elevation, corners, type size and list rows.
    private static readonly PresetDefinition FlatDef = new()
    {
        Preset = ThemePreset.Flat,
        Name = "Flat",
        Surface = SurfaceStyles.Default,
        RadiusOverride = Radius.Subtle,
        PostProcess = (tokens, _) =>
            tokens with
            {
                Raise1 = ReadOnlyMemory<BoxShadow>.Empty,
                Raise2 = ReadOnlyMemory<BoxShadow>.Empty,
                Raise3 = ReadOnlyMemory<BoxShadow>.Empty,
                FontSizeCaption = tokens.FontSizeCaption + 2f,
                FontSizeSmall = tokens.FontSizeSmall + 2f,
                FontSizeBody = tokens.FontSizeBody + 2f,
                FontSizeEmphasis = tokens.FontSizeEmphasis + 2f,
                FontSizeTitle = tokens.FontSizeTitle + 2f,
                FontSizeHeading = tokens.FontSizeHeading + 2f,
                FontSizeDisplay = tokens.FontSizeDisplay + 2f,
                FontSizeSm = tokens.FontSizeSm + 2f,
                FontSizeMd = tokens.FontSizeMd + 2f,
                FontSizeLg = tokens.FontSizeLg + 2f,
                FontSizeXl = tokens.FontSizeXl + 2f,
                ListRowHeight = tokens.Cell - 3,
            },
    };
}
