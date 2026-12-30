using Darkraise.Text.Unicode;

namespace Darkraise.Text.FontCollections;

// The families that stand in for others, best first.
internal static class FamilyNames
{
    private static readonly string[] Sans =
    [
        "Noto Sans",
        "Segoe UI",
        "Helvetica Neue",
        "DejaVu Sans",
        "Liberation Sans",
        "Arial",
        "Roboto",
        "FreeSans",
    ];

    private static readonly string[] Serif =
    [
        "Noto Serif",
        "Times New Roman",
        "Liberation Serif",
        "DejaVu Serif",
        "Times",
        "FreeSerif",
    ];

    private static readonly string[] Monospace =
    [
        "Noto Sans Mono",
        "Consolas",
        "Menlo",
        "DejaVu Sans Mono",
        "Liberation Mono",
        "Courier New",
        "FreeMono",
    ];

    private static readonly string[] Emoji = ["Noto Color Emoji", "Segoe UI Emoji", "Apple Color Emoji", "Twemoji Mozilla"];

    // Fonts of boxes, codes or coarse bitmaps for every character.
    private static readonly string[] Last =
    [
        "LastResort",
        ".LastResort",
        "Adobe Blank",
        "Unifont",
        "Unifont Upper",
        "Unifont JP",
    ];

    // Families of the same widths, and the CSS names of the kinds.
    private static readonly Dictionary<string, string[]> Aliases = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Arial"] = ["Liberation Sans", "Arimo", "Helvetica", "Nimbus Sans"],
        ["Helvetica"] = ["Arial", "Liberation Sans", "Arimo", "Nimbus Sans", "TeX Gyre Heros"],
        ["Arial Narrow"] = ["Liberation Sans Narrow", "Helvetica Neue Condensed"],
        ["Times New Roman"] = ["Liberation Serif", "Tinos", "Times", "Nimbus Roman"],
        ["Times"] = ["Times New Roman", "Liberation Serif", "Tinos", "Nimbus Roman", "TeX Gyre Termes"],
        ["Courier New"] = ["Liberation Mono", "Cousine", "Courier", "Nimbus Mono PS"],
        ["Courier"] = ["Courier New", "Liberation Mono", "Cousine", "Nimbus Mono PS", "TeX Gyre Cursor"],
        ["Calibri"] = ["Carlito"],
        ["Cambria"] = ["Caladea"],
        ["Georgia"] = ["Gelasio"],
        ["Symbol"] = ["Standard Symbols PS", "OpenSymbol"],
        ["ZapfDingbats"] = ["D050000L", "Zapf Dingbats"],
        ["sans-serif"] = Sans,
        ["system-ui"] = Sans,
        ["ui-sans-serif"] = Sans,
        ["serif"] = Serif,
        ["ui-serif"] = Serif,
        ["monospace"] = Monospace,
        ["ui-monospace"] = Monospace,
        ["emoji"] = Emoji,
    };

    private static readonly string[] Japanese =
    [
        "Noto Sans CJK JP",
        "Noto Sans JP",
        "Yu Gothic",
        "Hiragino Sans",
        "Meiryo",
        "MS Gothic",
        "IPAGothic",
    ];
    private static readonly string[] Korean =
    [
        "Noto Sans CJK KR",
        "Noto Sans KR",
        "Malgun Gothic",
        "Apple SD Gothic Neo",
        "NanumGothic",
    ];
    private static readonly string[] Simplified =
    [
        "Noto Sans CJK SC",
        "Noto Sans SC",
        "Microsoft YaHei",
        "PingFang SC",
        "WenQuanYi Zen Hei",
        "SimSun",
    ];
    private static readonly string[] Traditional =
    [
        "Noto Sans CJK TC",
        "Noto Sans TC",
        "Microsoft JhengHei",
        "PingFang TC",
        "MingLiU",
    ];

    public static bool HasStandIns(string family) => Aliases.ContainsKey(family);

    public static IReadOnlyList<string> StandIns(string family) => Aliases.GetValueOrDefault(family, Sans);

    public static bool IsLastResort(string family) => Last.Contains(family, StringComparer.OrdinalIgnoreCase);

    // The families to look at first for a character of a script in a language.
    public static IEnumerable<string> For(UnicodeScript script, bool isEmoji, string? language)
    {
        if (isEmoji)
        {
            return Emoji;
        }

        string[]? own = script switch
        {
            UnicodeScript.Hiragana or UnicodeScript.Katakana => Japanese,
            UnicodeScript.Hangul => Korean,
            UnicodeScript.Bopomofo => Traditional,
            UnicodeScript.Han => ByLanguage(language),
            _ => null,
        };
        return own is null ? Sans : [.. own, .. Simplified, .. Japanese, .. Korean, .. Traditional];
    }

    private static string[] ByLanguage(string? language) =>
        language?.ToLowerInvariant() switch
        {
            null => Simplified,
            var tag when Is(tag, "ja") => Japanese,
            var tag when Is(tag, "ko") => Korean,
            var tag when tag.Contains("hant") || Is(tag, "zh-tw") || Is(tag, "zh-hk") || Is(tag, "zh-mo") => Traditional,
            _ => Simplified,
        };

    private static bool Is(string tag, string language) =>
        tag.StartsWith(language, StringComparison.Ordinal) && (tag.Length == language.Length || tag[language.Length] == '-');
}
