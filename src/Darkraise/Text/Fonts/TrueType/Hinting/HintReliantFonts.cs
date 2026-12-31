// Origin: https://gitlab.freedesktop.org/freetype/freetype/-/blob/VER-2-15-0/src/truetype/ttobjs.c
// Version: FreeType 2.15.0, ported to C#.
// Licence: FreeType Project License (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using System.Buffers.Binary;
using Darkraise.Text.Fonts.Sfnt;

namespace Darkraise.Text.Fonts.TrueType.Hinting;

// Older fonts whose glyphs are put together by their programs: they are hinted in full, across as well, or fall apart.
// A font is known by its family, or by the sums and lengths of its three tables where a PDF file took the name away.
internal static class HintReliantFonts
{
    private static readonly string[] Families =
    [
        "cpop",
        "DFGirl-W6-WIN-BF",
        "DFGothic-EB",
        "DFGyoSho-Lt",
        "DFHei",
        "DFHSGothic-W5",
        "DFHSMincho-W3",
        "DFHSMincho-W7",
        "DFKaiSho-SB",
        "DFKaiShu",
        "DFKai-SB",
        "DFMing",
        "DLC",
        "HuaTianKaiTi?",
        "HuaTianSongTi?",
        "Ming(for ISO10646)",
        "MingLiU",
        "MingMedium",
        "PMingLiU",
        "MingLi43",
    ];

    // The sum and the length of cvt, fpgm and prep, font after font; 0 and 0 for a table the font does not have.
    // csharpier-ignore
    private static ReadOnlySpan<uint> Tables =>
    [
        0x05BCF058, 0x2E4, 0x28233BF1, 0x87C4, 0xA344A1EA, 0x1E1,
        0x05BCF058, 0x2E4, 0x28233BF1, 0x87C4, 0xA344A1EB, 0x1E1,
        0x12C3EBB2, 0x350, 0xB680EE64, 0x87A7, 0xCE939563, 0x758,
        0x11E5EAD4, 0x350, 0xCE5956E9, 0xBC85, 0x8272F416, 0x45,
        0x1257EB46, 0x350, 0xF699D160, 0x715F, 0xD222F568, 0x3BC,
        0x1262EB4E, 0x350, 0xE86A5D64, 0x7940, 0x7850F729, 0x5FF,
        0x122DEB0A, 0x350, 0x3D16328A, 0x859B, 0xA93FC33B, 0x2CB,
        0x125FEB26, 0x350, 0xA5ACC982, 0x7EE1, 0x90999196, 0x41F,
        0x11E5EAD4, 0x350, 0x5A30CA3B, 0x9063, 0x13A42602, 0x7E,
        0x11E5EAD4, 0x350, 0xA6E78C01, 0x8998, 0x13A42602, 0x7E,
        0x11E5EAD4, 0x360, 0x9DB282B2, 0xC06E, 0x53E6D7CA, 0x82,
        0x1243EB18, 0x350, 0xBA0A8C30, 0x74AD, 0xF3D83409, 0x37B,
        0x07DCF546, 0x308, 0x40FE7C90, 0x8E2A, 0x608174B5, 0x7A,
        0xEB891238, 0x308, 0xD2E4DCD4, 0x676F, 0x8EA5F293, 0x3B8,
        0xFFFBFFFC, 0x8, 0x9C9E48B8, 0xBEA2, 0x70020112, 0x8,
        0xFFFBFFFC, 0x8, 0x0A5A0483, 0x17C39, 0x70020112, 0x8,
        0x00000000, 0x0, 0x40C92555, 0xE5, 0xA39B58E3, 0x117C,
        0x00000000, 0x0, 0x33C41652, 0xE5, 0x26D6C52A, 0xF6A,
        0x00000000, 0x0, 0x6DB1651D, 0x19D, 0x6C6E4B03, 0x2492,
        0x00000000, 0x0, 0x40C92555, 0xE5, 0xDE51FAD0, 0x117C,
        0x00000000, 0x0, 0x85E47664, 0xE5, 0xA6C62831, 0x1CAA,
        0x00000000, 0x0, 0x2D891CFD, 0x19D, 0xA0604633, 0x1DE8,
        0x00000000, 0x0, 0x40AA774C, 0x1CB, 0x9B5CAA96, 0x1F9A,
        0x00000000, 0x0, 0x0D3DE9CB, 0x141, 0xD4127766, 0x2280,
        0x00000000, 0x0, 0x4A692698, 0x1F0, 0x340D4346, 0x1FCA,
        0x00000000, 0x0, 0xCD34C604, 0x166, 0x6CF31046, 0x22B0,
        0x00000000, 0x0, 0x5DA75315, 0x19D, 0x40745A5F, 0x22E0,
        0x00000000, 0x0, 0xF055FC48, 0x1C2, 0x3900DED3, 0x1E18,
        0x00170003, 0x60, 0xDBB4306E, 0x58AA, 0xD643482A, 0x35,
        0x1269EB58, 0x350, 0x5CD5957A, 0x6A4E, 0xF758323A, 0x380,
        0x122FEB0B, 0x350, 0x7F10919A, 0x70A9, 0x7CD7E7B7, 0x25C,
    ];

    public static bool Contains(FontNames names, ReadOnlySpan<byte> values, ReadOnlySpan<byte> font, ReadOnlySpan<byte> prepare)
    {
        foreach (string family in Families)
        {
            if (IsIn(names.Family) || IsIn(names.TypographicFamily))
            {
                return true;
            }

            bool IsIn(string? name) => name?.Contains(family, StringComparison.Ordinal) == true;
        }

        for (ReadOnlySpan<uint> left = Tables; !left.IsEmpty; left = left[6..])
        {
            if (Matches(left, values) && Matches(left[2..], font) && Matches(left[4..], prepare))
            {
                return true;
            }
        }

        return false;
    }

    private static bool Matches(ReadOnlySpan<uint> known, ReadOnlySpan<byte> table) =>
        table.Length == known[1] && Sum(table) == known[0];

    private static uint Sum(ReadOnlySpan<byte> table)
    {
        uint sum = 0;
        for (; table.Length >= 4; table = table[4..])
        {
            sum += BinaryPrimitives.ReadUInt32BigEndian(table);
        }

        Span<byte> rest = stackalloc byte[4];
        rest.Clear();
        table.CopyTo(rest);
        return sum + BinaryPrimitives.ReadUInt32BigEndian(rest);
    }
}
