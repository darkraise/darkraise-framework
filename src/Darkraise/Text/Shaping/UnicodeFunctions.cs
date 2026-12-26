// Origin: https://github.com/harfbuzz/harfbuzz/blob/11.4.5/src/hb-unicode.hh
// Version: HarfBuzz 11.4.5, ported to C#.
// Licence: Old MIT (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using Darkraise.Text.Unicode;

namespace Darkraise.Text.Shaping;

// hb_unicode_funcs_t::space_t.
internal enum SpaceType : byte
{
    NotSpace = 0,
    Em = 1,
    Em2 = 2,
    Em3 = 3,
    Em4 = 4,
    Em5 = 5,
    Em6 = 6,
    Em16 = 16,
    FourEm18 = 17,
    Space = 18,
    Figure = 19,
    Punctuation = 20,
    Narrow = 21,
}

// The character properties HarfBuzz keeps beside the UCD's: its own default ignorables, the reordering classes of
// marks, space widths and vertical forms; the rest comes from Darkraise.Text.Unicode.
internal static class UnicodeFunctions
{
    // _hb_modified_combining_class (hb-unicode.cc): the Hebrew, Arabic, Syriac, Telugu, Thai, Lao and Tibetan classes
    // permuted; every other class stays.
    private static readonly byte[] ModifiedClasses = BuildModifiedClasses();

    public static int ModifiedCombiningClass(int u) =>
        u switch
        {
            // SAKOT after any tone marks; PADMA after any vowel marks; TSA -PHRU before U+0F74.
            0x1A60 => 254,
            0x0FC6 => 254,
            0x0F39 => 127,
            _ => ModifiedClasses[UnicodeProperties.GetCombiningClass(u)],
        };

    // U+180B..180D and U+180F, the Mongolian free variation selectors, are the Arabic shaper's.
    public static bool IsVariationSelector(int u) => u is >= 0xFE00 and <= 0xFE0F or >= 0xE0100 and <= 0xE01EF;

    // Default_Ignorable_Code_Point but U+115F, U+1160, U+3164 and U+FFA0, which Uniscribe shows as spacing glyphs, and
    // U+1BCA0..1BCA3.
    public static bool IsDefaultIgnorable(int ch)
    {
        int plane = ch >> 16;
        if (plane == 0)
        {
            return (ch >> 8) switch
            {
                0x00 => ch == 0x00AD,
                0x03 => ch == 0x034F,
                0x06 => ch == 0x061C,
                0x17 => ch is >= 0x17B4 and <= 0x17B5,
                0x18 => ch is >= 0x180B and <= 0x180E,
                0x20 => ch is >= 0x200B and <= 0x200F or >= 0x202A and <= 0x202E or >= 0x2060 and <= 0x206F,
                0xFE => ch is >= 0xFE00 and <= 0xFE0F or 0xFEFF,
                0xFF => ch is >= 0xFFF0 and <= 0xFFF8,
                _ => false,
            };
        }

        return plane switch
        {
            0x01 => ch is >= 0x1D173 and <= 0x1D17A,
            0x0E => ch is >= 0xE0000 and <= 0xE0FFF,
            _ => false,
        };
    }

    public static SpaceType SpaceFallbackType(int u) =>
        u switch
        {
            0x0020 => SpaceType.Space,
            0x00A0 => SpaceType.Space,
            0x2000 => SpaceType.Em2,
            0x2001 => SpaceType.Em,
            0x2002 => SpaceType.Em2,
            0x2003 => SpaceType.Em,
            0x2004 => SpaceType.Em3,
            0x2005 => SpaceType.Em4,
            0x2006 => SpaceType.Em6,
            0x2007 => SpaceType.Figure,
            0x2008 => SpaceType.Punctuation,
            0x2009 => SpaceType.Em5,
            0x200A => SpaceType.Em16,
            0x202F => SpaceType.Narrow,
            0x205F => SpaceType.FourEm18,
            0x3000 => SpaceType.Em,
            // U+1680 OGHAM SPACE MARK and every other character.
            _ => SpaceType.NotSpace,
        };

    public static int VerticalCharFor(int u) =>
        u switch
        {
            0x2013 => 0xFE32,
            0x2014 => 0xFE31,
            0x2025 => 0xFE30,
            0x2026 => 0xFE19,
            0x3001 => 0xFE11,
            0x3002 => 0xFE12,
            0x3008 => 0xFE3F,
            0x3009 => 0xFE40,
            0x300A => 0xFE3D,
            0x300B => 0xFE3E,
            0x300C => 0xFE41,
            0x300D => 0xFE42,
            0x300E => 0xFE43,
            0x300F => 0xFE44,
            0x3010 => 0xFE3B,
            0x3011 => 0xFE3C,
            0x3014 => 0xFE39,
            0x3015 => 0xFE3A,
            0x3016 => 0xFE17,
            0x3017 => 0xFE18,
            0xFE4F => 0xFE34,
            0xFF01 => 0xFE15,
            0xFF08 => 0xFE35,
            0xFF09 => 0xFE36,
            0xFF0C => 0xFE10,
            0xFF1A => 0xFE13,
            0xFF1B => 0xFE14,
            0xFF1F => 0xFE16,
            0xFF3B => 0xFE47,
            0xFF3D => 0xFE48,
            0xFF3F => 0xFE33,
            0xFF5B => 0xFE37,
            0xFF5D => 0xFE38,
            _ => u,
        };

    // Bidi_Mirroring_Glyph, or the character itself.
    public static int Mirroring(int u) => UnicodeProperties.TryGetMirror(u, out int mirror) ? mirror : u;

    public static bool IsEmojiExtendedPictographic(int u) => UnicodeProperties.IsExtendedPictographic(u);

    public static bool IsRegionalIndicator(int u) => u is >= 0x1F1E6 and <= 0x1F1FF;

    private static byte[] BuildModifiedClasses()
    {
        byte[] classes = new byte[256];
        for (int i = 0; i < classes.Length; i++)
        {
            classes[i] = (byte)i;
        }

        // Hebrew: the fixed-position classes 10-26 in the SBL Hebrew manual's order.
        ReadOnlySpan<byte> hebrew = [22, 15, 16, 17, 23, 18, 19, 20, 21, 14, 24, 12, 25, 13, 10, 11, 26];
        hebrew.CopyTo(classes.AsSpan(10));

        // Arabic: shadda (33) before the other marks.
        ReadOnlySpan<byte> arabic = [28, 29, 30, 31, 32, 33, 27, 34, 35];
        arabic.CopyTo(classes.AsSpan(27));

        // Telugu length marks, Thai sara u and uu, Tibetan sign i and u.
        classes[84] = 4;
        classes[91] = 5;
        classes[103] = 3;
        classes[130] = 132;
        classes[132] = 131;
        return classes;
    }
}
