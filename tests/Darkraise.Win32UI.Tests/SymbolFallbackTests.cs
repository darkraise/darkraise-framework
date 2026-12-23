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
