namespace Darkraise.Win32UI.Tests;

using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public sealed class PresetFitTests : IDisposable
{
    // Segoe UI's line box, (usWinAscent 2210 + usWinDescent 514) / 2048 em: the recording contexts measure a line
    // as exactly its font size, so the fit check uses the real face's ratio.
    private const float SegoeUiLineHeight = 2724f / 2048f;

    // One pixel above and below the line, the least a focus or selection border takes.
    private const int Border = 2;

    private static readonly (string Host, Func<ThemeTokens, int> Height, Func<ThemeTokens, float> Size)[] Hosts =
    [
        ("Button Sm", t => t.CellSm, t => t.FontSizeSmall),
        ("Button Md", t => t.Cell, t => t.FontSizeBody),
        ("Button Lg", t => t.CellLg, t => t.FontSizeEmphasis),
        ("TextBox", t => t.ControlHeight, t => t.FontSizeMd),
        ("ListBox row", t => t.ControlHeight, t => t.FontSizeMd),
        ("TreeView row", t => t.ControlHeight, t => t.FontSizeMd),
        ("Menu row", t => t.ControlHeight, t => t.FontSizeMd),
        ("Tab header", t => t.Cell, t => t.FontSizeMd),
        ("Status bar", t => t.CellSm, t => t.FontSizeSm),
        ("List row", t => t.ListRowHeight, t => t.FontSizeSmall),
    ];

    public void Dispose() => ThemeManager.Initialize();

    public static TheoryData<ThemePreset, Density> Cases()
    {
        var data = new TheoryData<ThemePreset, Density>();
        foreach (var preset in Enum.GetValues<ThemePreset>())
        foreach (var density in Enum.GetValues<Density>())
            data.Add(preset, density);
        return data;
    }

    [Theory]
    [MemberData(nameof(Cases))]
    public void Every_type_step_fits_the_controls_that_host_it(ThemePreset preset, Density density)
    {
        ThemeManager.Initialize(preset: preset, density: density);
        var t = ThemeManager.Current;

        var misfits = Hosts
            .Select(h => (h.Host, Line: (int)MathF.Ceiling(h.Size(t) * SegoeUiLineHeight) + Border, Height: h.Height(t)))
            .Where(h => h.Line > h.Height)
            .Select(h => $"{h.Host}: line {h.Line} > {h.Height}")
            .ToArray();

        Assert.True(misfits.Length == 0, string.Join("; ", misfits));
    }
}
