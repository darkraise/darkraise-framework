// Origin: https://github.com/harfbuzz/harfbuzz/blob/11.4.5/src/hb-ot-layout.hh
// Version: HarfBuzz 11.4.5, ported to C#.
// Licence: Old MIT (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using Darkraise.Text.Unicode;

namespace Darkraise.Text.Shaping;

// hb_glyph_info_t with its var1/var2 allocations as named fields: Codepoint holds the character until the glyphs are
// mapped, then the glyph id.
internal struct GlyphInfo
{
    public int Codepoint;
    public uint Mask;
    public int Cluster;

    // unicode_props(): the general category, the flags below and, for a mark, its modified combining class (or for a
    // space its fallback type) in the high byte.
    public ushort UnicodeProps;

    // glyph_props(): GDEF's class bits, a mark's attachment class in the high byte, and the substitution history.
    public ushort GlyphProps;

    // lig_props() and syllable().
    public byte LigProps;
    public byte Syllable;

    // The normalizer's glyph index (normalizer_glyph_index()).
    public int GlyphIndex;

    // The complex shapers' per-glyph bytes (var2's upper bytes in HarfBuzz).
    public byte ShaperCategory;
    public byte ShaperPosition;
}

// hb_glyph_position_t in font units: y up, offsets from the pen position.
internal struct GlyphPosition
{
    public float XAdvance;
    public float YAdvance;
    public float XOffset;
    public float YOffset;

    // GPOS attachment: the relative index of the glyph this one attaches to, and how.
    public short AttachChain;
    public byte AttachType;
}

// hb_ot_layout_glyph_props_flags_t.
internal static class GlyphProps
{
    public const int BaseGlyph = 0x02;
    public const int Ligature = 0x04;
    public const int Mark = 0x08;
    public const int ClassMask = BaseGlyph | Ligature | Mark;
    public const int Substituted = 0x10;
    public const int Ligated = 0x20;
    public const int Multiplied = 0x40;
    public const int Preserve = Substituted | Ligated | Multiplied;
}

// hb_glyph_flags_t in the low bits of the mask.
internal static class GlyphFlag
{
    public const uint UnsafeToBreak = 0x1;
    public const uint UnsafeToConcat = 0x2;
    public const uint SafeToInsertTatweel = 0x4;
    public const uint Defined = 0x7;
}

// The unicode_props() accessors of hb-ot-layout.hh.
internal static class UnicodeProps
{
    public const int GeneralCategoryMask = 0x001F;
    public const int Ignorable = 0x0020;
    public const int Hidden = 0x0040;
    public const int Continuation = 0x0080;
    public const int Zwj = 0x0100;
    public const int Zwnj = 0x0200;
    public const int VariationSelector = 0x0400;

    // _hb_glyph_info_set_unicode_props.
    public static void Set(ref GlyphInfo info, ShapingBuffer buffer)
    {
        int u = info.Codepoint;
        var generalCategory = UnicodeProperties.GetGeneralCategory(u);
        int props = (int)generalCategory;

        if (u >= 0x80)
        {
            buffer.ScratchFlags |= ScratchFlags.HasNonAscii;

            if (UnicodeFunctions.IsDefaultIgnorable(u))
            {
                buffer.ScratchFlags |= ScratchFlags.HasDefaultIgnorables;
                props |= Ignorable;
                if (u == 0x200C)
                {
                    props |= Zwnj;
                }
                else if (u == 0x200D)
                {
                    props |= Zwj;
                }
                else if (u is >= 0x180B and <= 0x180D or 0x180F)
                {
                    // Mongolian free variation selectors are hidden like default ignorables but take part in shaping.
                    props |= Hidden;
                }
                else if (u is >= 0xE0020 and <= 0xE007F)
                {
                    props |= Hidden;
                }
                else if (u == 0x034F)
                {
                    // COMBINING GRAPHEME JOINER is not skipped during GSUB either.
                    buffer.ScratchFlags |= ScratchFlags.HasCgj;
                    props |= Hidden;
                }
            }

            if (IsMark(generalCategory))
            {
                props |= Continuation;
                props |= UnicodeFunctions.ModifiedCombiningClass(u) << 8;
            }
        }

        info.UnicodeProps = (ushort)props;
    }

    public static GeneralCategory GetGeneralCategory(in GlyphInfo info) =>
        (GeneralCategory)(info.UnicodeProps & GeneralCategoryMask);

    public static void SetGeneralCategory(ref GlyphInfo info, GeneralCategory category) =>
        info.UnicodeProps = (ushort)((int)category | (info.UnicodeProps & (0xFF & ~GeneralCategoryMask)));

    public static bool IsMark(GeneralCategory category) =>
        category is GeneralCategory.Mc or GeneralCategory.Me or GeneralCategory.Mn;

    public static bool IsLetter(GeneralCategory category) =>
        category is GeneralCategory.Ll or GeneralCategory.Lm or GeneralCategory.Lo or GeneralCategory.Lt or GeneralCategory.Lu;

    public static bool IsUnicodeMark(in GlyphInfo info) => IsMark(GetGeneralCategory(info));

    public static void SetModifiedCombiningClass(ref GlyphInfo info, int modifiedClass)
    {
        if (IsUnicodeMark(info))
        {
            info.UnicodeProps = (ushort)((modifiedClass << 8) | (info.UnicodeProps & 0xFF));
        }
    }

    public static int GetModifiedCombiningClass(in GlyphInfo info) => IsUnicodeMark(info) ? info.UnicodeProps >> 8 : 0;

    public static bool IsUnicodeSpace(in GlyphInfo info) => GetGeneralCategory(info) == GeneralCategory.Zs;

    public static void SetSpaceFallbackType(ref GlyphInfo info, SpaceType type)
    {
        if (IsUnicodeSpace(info))
        {
            info.UnicodeProps = (ushort)(((int)type << 8) | (info.UnicodeProps & 0xFF));
        }
    }

    public static SpaceType GetSpaceFallbackType(in GlyphInfo info) =>
        IsUnicodeSpace(info) ? (SpaceType)(info.UnicodeProps >> 8) : SpaceType.NotSpace;

    public static bool IsVariationSelector(in GlyphInfo info) =>
        GetGeneralCategory(info) == GeneralCategory.Cf && (info.UnicodeProps & VariationSelector) != 0;

    public static void SetVariationSelector(ref GlyphInfo info, bool customize)
    {
        if (customize)
        {
            SetGeneralCategory(ref info, GeneralCategory.Cf);
            info.UnicodeProps |= VariationSelector;
        }
        else
        {
            // Back to their original condition.
            SetGeneralCategory(ref info, GeneralCategory.Mn);
        }
    }

    public static bool IsDefaultIgnorable(in GlyphInfo info) =>
        (info.UnicodeProps & Ignorable) != 0 && (info.GlyphProps & GlyphProps.Substituted) == 0;

    public static void ClearDefaultIgnorable(ref GlyphInfo info) => info.UnicodeProps &= unchecked((ushort)~Ignorable);

    public static bool IsHidden(in GlyphInfo info) => (info.UnicodeProps & Hidden) != 0;

    public static void Unhide(ref GlyphInfo info) => info.UnicodeProps &= unchecked((ushort)~Hidden);

    public static void SetContinuation(ref GlyphInfo info) => info.UnicodeProps |= Continuation;

    public static bool IsContinuation(in GlyphInfo info) => (info.UnicodeProps & Continuation) != 0;

    public static void ClearContinuation(ref GlyphInfo info) => info.UnicodeProps &= unchecked((ushort)~Continuation);

    public static bool IsUnicodeFormat(in GlyphInfo info) => GetGeneralCategory(info) == GeneralCategory.Cf;

    public static bool IsZwnj(in GlyphInfo info) => IsUnicodeFormat(info) && (info.UnicodeProps & Zwnj) != 0;

    public static bool IsZwj(in GlyphInfo info) => IsUnicodeFormat(info) && (info.UnicodeProps & Zwj) != 0;

    public static bool IsMarkGlyph(in GlyphInfo info) => (info.GlyphProps & GlyphProps.Mark) != 0;

    public static bool IsBaseGlyph(in GlyphInfo info) => (info.GlyphProps & GlyphProps.BaseGlyph) != 0;

    public static bool IsLigatureGlyph(in GlyphInfo info) => (info.GlyphProps & GlyphProps.Ligature) != 0;

    public static bool IsSubstituted(in GlyphInfo info) => (info.GlyphProps & GlyphProps.Substituted) != 0;

    public static bool IsLigated(in GlyphInfo info) => (info.GlyphProps & GlyphProps.Ligated) != 0;

    public static bool IsMultiplied(in GlyphInfo info) => (info.GlyphProps & GlyphProps.Multiplied) != 0;

    public static bool IsLigatedAndDidntMultiply(in GlyphInfo info) => IsLigated(info) && !IsMultiplied(info);

    public static void ClearLigatedAndMultiplied(ref GlyphInfo info) =>
        info.GlyphProps &= unchecked((ushort)~(GlyphProps.Ligated | GlyphProps.Multiplied));
}
