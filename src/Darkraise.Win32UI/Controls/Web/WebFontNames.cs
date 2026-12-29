using Darkraise.Win32UI.Theming;

namespace Darkraise.Win32UI.Controls.Web;

// The font a family name leads to: an installed family, the weight its name asks for whatever the page's font-weight is,
// or null, and a stretch as WebTextFont has it.
internal readonly record struct WebFontFace(string Family, int? Weight = null, int Stretch = 0)
{
    // The weight to ask the family for. Bold text stands out from "Segoe UI Light" too, as Chrome emboldens a face that is
    // not bold itself.
    internal int WeightFor(int asked) => Weight is { } own && !(asked >= 600 && own < 600) ? own : asked;
}

// Finds a family name's font as Chromium does on Windows (alternate_font_family.h, win/font_cache_skia_win.cc). A font
// collection holds "Arial Black" and "Arial Narrow" as faces of Arial, and no bitmap fonts such as Courier.
[ThemeExempt("The names, weights and widths of Windows fonts, as a browser matches them, whatever the app theme.")]
internal static class WebFontNames
{
    private static readonly (string Suffix, int? Weight, int Stretch)[] Faces =
    [
        (" Thin", 100, 0),
        (" ExtraLight", 200, 0),
        (" UltraLight", 200, 0),
        (" Light", 300, 0),
        (" Regular", 400, 0),
        (" Medium", 500, 0),
        (" DemiBold", 600, 0),
        (" SemiBold", 600, 0),
        (" ExtraBold", 800, 0),
        (" UltraBold", 800, 0),
        (" Black", 900, 0),
        (" Heavy", 900, 0),
        (" UltraCondensed", null, 1),
        (" ExtraCondensed", null, 2),
        (" Condensed", null, 3),
        (" Narrow", null, 3),
        (" SemiCondensed", null, 4),
        (" SemiExpanded", null, 6),
        (" Expanded", null, 7),
        (" ExtraExpanded", null, 8),
        (" UltraExpanded", null, 9),
    ];

    // The font for a name, or null when nothing installed answers to it. A font the application registered under the name
    // goes before any other.
    internal static WebFontFace? Find(string name, Func<string, bool> isInstalled, Func<string, bool>? isRegistered = null)
    {
        if (isRegistered is not null && isRegistered(name))
            return new WebFontFace(name);
        if (Replacement(name) is { } replacement && isInstalled(replacement))
            return new WebFontFace(replacement);
        if (isInstalled(name))
            return new WebFontFace(name);
        if (Alias(name) is { } alias && isInstalled(alias))
            return new WebFontFace(alias);
        foreach ((string suffix, int? weight, int stretch) in Faces)
        {
            if (!name.EndsWith(suffix, StringComparison.OrdinalIgnoreCase))
                continue;
            string family = name[..^suffix.Length];
            return isInstalled(family) ? new WebFontFace(family, weight, stretch) : null;
        }
        return null;
    }

    // Bitmap fonts, whose names lead to the scalable fonts that took their place even where a font has such a name.
    private static string? Replacement(string name) =>
        name.ToLowerInvariant() switch
        {
            "courier" => "Courier New",
            "ms sans serif" => "Microsoft Sans Serif",
            "ms serif" or "times" => "Times New Roman",
            _ => null,
        };

    // Another name for a font that is not installed under its own.
    private static string? Alias(string name) =>
        name.ToLowerInvariant() switch
        {
            "times new roman" => "Times",
            "arial" => "Helvetica",
            "helvetica" => "Arial",
            _ => null,
        };
}
