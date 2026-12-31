using System.Buffers.Binary;
using Darkraise.Tests.Fonts;
using Darkraise.Tests.Shaping;
using static Darkraise.Tests.Fonts.SfntBuilder;

namespace Darkraise.Tests.FontCollections;

// Synthetic fonts with a family, a style and ranges of characters, each half an em wide and drawn as the outline.
internal static class NamedFonts
{
    public static byte[] Build(
        string family,
        int weight = 400,
        int width = 5,
        bool isItalic = false,
        (int First, int Last)[]? characters = null,
        (string Tag, float Minimum, float Default, float Maximum)[]? axes = null,
        string? typographicFamily = null,
        string? japaneseFamily = null,
        byte[]? outline = null,
        bool isMonospaced = false
    )
    {
        byte[] style = new byte[96];
        style[1] = 4;
        BinaryPrimitives.WriteInt16BigEndian(style.AsSpan(4), (short)weight);
        BinaryPrimitives.WriteInt16BigEndian(style.AsSpan(6), (short)width);
        style[63] = (byte)(isItalic ? 1 : 0x40);
        var names = new List<(int, int, int, int, byte[])> { (3, 1, 0x409, 1, Utf16(family)) };
        if (typographicFamily is not null)
            names.Add((3, 1, 0x409, 16, Utf16(typographicFamily)));
        if (japaneseFamily is not null)
            names.Add((3, 1, 0x411, 1, Utf16(japaneseFamily)));
        var tables = new List<(string, byte[])> { ("OS/2", style), ("name", Names([.. names])) };
        if (isMonospaced)
        {
            byte[] description = Post(0x30000);
            description[15] = 1;
            tables.Add(("post", description));
        }

        if (axes is not null)
            tables.Add(("fvar", VariationBuilder.Fvar(axes)));
        return LineFonts.Build(
            [.. (characters ?? [(0x20, 0x7E)]).Select(range => (range.First, range.Last, 500))],
            outline ?? [],
            [.. tables]
        );
    }
}
