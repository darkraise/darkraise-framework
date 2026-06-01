namespace Darkraise.Win32UI.Theming;

using Darkraise.Win32UI.Graphics;

/// <summary>
/// Derives a deterministic 5-color chart palette from the active accent.
/// Mirrors the web template's <c>getChartColors()</c>
/// (generateTokens.ts:21-35): step through the accent ring at evenly-spaced
/// indices and pick shade 500 in light mode / 400 in dark so each series
/// stays distinguishable while reading as a tonal family.
/// </summary>
internal static class ChartColors
{
    private static readonly AccentPreset[] _ring =
    [
        AccentPreset.Red,
        AccentPreset.Orange,
        AccentPreset.Amber,
        AccentPreset.Yellow,
        AccentPreset.Lime,
        AccentPreset.Green,
        AccentPreset.Emerald,
        AccentPreset.Teal,
        AccentPreset.Cyan,
        AccentPreset.Sky,
        AccentPreset.Blue,
        AccentPreset.Indigo,
        AccentPreset.Violet,
        AccentPreset.Purple,
        AccentPreset.Fuchsia,
        AccentPreset.Pink,
        AccentPreset.Rose,
    ];

    public static Color[] Get(AccentPreset accent, AppTheme mode)
    {
        int startIndex = System.Array.IndexOf(_ring, accent);
        if (startIndex < 0)
            startIndex = 0;
        int step = _ring.Length / 5; // 3 for the 17-entry ring

        int shade = mode == AppTheme.Dark ? 400 : 500;

        var result = new Color[5];
        for (int i = 0; i < 5; i++)
        {
            int idx = (startIndex + i * step) % _ring.Length;
            result[i] = AccentPalette.Shade(_ring[idx], shade);
        }
        return result;
    }
}
