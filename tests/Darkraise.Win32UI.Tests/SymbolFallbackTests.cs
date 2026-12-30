using System.Globalization;
using Darkraise.Win32UI.Graphics.Direct2D;

namespace Darkraise.Win32UI.Tests;

// The characters a web page shows as pictures, and the emoji below U+10000, against Unicode's own lists.
public sealed class SymbolFallbackTests
{
    private static readonly string[] Data = File.ReadAllLines(
        Path.Combine(Scenes.ScenesProjectTests.RepositoryRoot(), "tools", "unicode", "ucd", "emoji", "emoji-data.txt")
    );

    [Fact]
    public void The_pictures_are_the_characters_with_emoji_presentation() =>
        Assert.Equal(
            Unicode("Emoji_Presentation"),
            SymbolFallback.Parse(SymbolFallback.Pictures).SelectMany(range => Characters(range.First, range.Last))
        );

    [Fact]
    public void Every_emoji_in_the_first_plane_is_known() =>
        Assert.Equal(
            Unicode("Emoji").Where(character => character < 0x10000),
            Characters(0, 0xD7FF).Concat(Characters(0xE000, 0xFFFF)).Where(character => EmojiSequences.IsEmoji((char)character))
        );

    // The first fonts Chromium 159 asks for on Windows once the page's own lack a character: its standard font, then those of
    // font_fallback_win.cc and font_cache_skia_win.cc. Measured on Linux in a font without them: an arrow, an ohm sign and a
    // smiling face come from the standard font, and so does every other symbol once the standard font has it.
    [Theory]
    [InlineData(0x1F680u, "Segoe UI Emoji")]
    [InlineData(0x263Au, "Times New Roman", "Segoe UI Symbol", "Tahoma")]
    [InlineData(0x2139u, "Times New Roman", "Segoe UI Symbol", "Tahoma")]
    [InlineData(0x2713u, "Times New Roman", "Segoe UI Symbol", "Tahoma")]
    [InlineData(0x2192u, "Times New Roman", "Cambria Math", "Tahoma")]
    [InlineData(0x2318u, "Times New Roman", "Cambria Math", "Tahoma")]
    [InlineData(0x21D2u, "Times New Roman", "Cambria Math", "Tahoma")]
    [InlineData(0x2126u, "Times New Roman", "Lucida Sans Unicode", "Tahoma")]
    [InlineData(0x2460u, "Times New Roman", "Lucida Sans Unicode", "Tahoma")]
    [InlineData(0x2400u, "Times New Roman", "Lucida Sans Unicode", "Tahoma")]
    [InlineData(0x338Fu, "Times New Roman", "Lucida Sans Unicode", "Tahoma")]
    [InlineData(0x270Cu, "Segoe UI Emoji", "Times New Roman", "Segoe UI Symbol")]
    [InlineData(0x0E01u, "Tahoma")]
    [InlineData(0x3067u, "Noto Sans JP", "Noto Sans CJK JP", "Meiryo")]
    [InlineData(0x30FBu, "Noto Sans JP", "Noto Sans CJK JP", "Meiryo")]
    [InlineData(0x32D0u, "Noto Sans JP", "Noto Sans CJK JP", "Meiryo")]
    [InlineData(0x3314u, "Noto Sans JP", "Noto Sans CJK JP", "Meiryo")]
    [InlineData(0xFF71u, "Noto Sans JP", "Noto Sans CJK JP", "Meiryo")]
    public void A_character_is_looked_for_in_Chromiums_order(uint character, params string[] families) =>
        Assert.Equal(families, SymbolFallback.FamiliesFor(character, hasMathFont: true).Take(families.Length));

    [Fact]
    public void Without_a_font_for_mathematics_the_symbol_font_takes_its_place() =>
        Assert.Equal(
            ["Times New Roman", "Segoe UI Symbol", "Tahoma"],
            SymbolFallback.FamiliesFor(0x21D2, hasMathFont: false).Take(3)
        );

    // Chinese text shares the full stop with Japanese, so it gets no kana font of its own.
    [Theory]
    [InlineData(0x61u)]
    [InlineData(0x436u)]
    [InlineData(0x3002u)]
    public void A_letter_or_an_ideographic_full_stop_is_left_to_the_system(uint character) =>
        Assert.Empty(SymbolFallback.FamiliesFor(character, hasMathFont: true));

    private static IEnumerable<uint> Characters(uint first, uint last)
    {
        for (uint character = first; character <= last; character++)
            yield return character;
    }

    // Lines such as "231A..231B    ; Emoji_Presentation   # E0.6   [2] (⌚..⌛)    watch..hourglass done".
    private static IEnumerable<uint> Unicode(string property) =>
        from line in Data
        let fields = line.Split('#')[0].Split(';', StringSplitOptions.TrimEntries)
        where fields.Length == 2 && fields[1] == property
        let ends = Array.ConvertAll(
            fields[0].Split(".."),
            end => uint.Parse(end, NumberStyles.HexNumber, CultureInfo.InvariantCulture)
        )
        from character in Characters(ends[0], ends[^1])
        orderby character
        select character;
}
