// Origin: https://github.com/harfbuzz/harfbuzz/blob/11.4.5/src/OT/Layout/GDEF/GDEF.hh
// Version: HarfBuzz 11.4.5, ported to C#.
// Licence: Old MIT (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

namespace Darkraise.Text.Shaping.OpenType;

// GDEF version 1 (1.0 to 1.3): glyph classes, mark attachment classes and mark glyph sets, read after HarfBuzz's
// sanitizer. An absent, dropped or blocklisted table is HarfBuzz's Null GDEF: no glyph classes, so the shaper
// synthesizes them from Unicode. Attachment points and caret values are only sanitized; shaping does not read them.
internal sealed class GlyphDefinitionTable
{
    private const int BaseGlyph = 1;
    private const int LigatureGlyph = 2;
    private const int MarkGlyph = 3;

    private readonly ClassDefinition _glyphClasses;
    private readonly ClassDefinition _markAttachClasses;
    private readonly SetDigest[] _markGlyphSets;
    private readonly Coverage[] _markGlyphSetCoverages;

    private GlyphDefinitionTable(
        ClassDefinition glyphClasses,
        ClassDefinition markAttachClasses,
        SetDigest[] markGlyphSets,
        Coverage[] markGlyphSetCoverages,
        int length,
        int variationStore
    )
    {
        _glyphClasses = glyphClasses;
        _markAttachClasses = markAttachClasses;
        _markGlyphSets = markGlyphSets;
        _markGlyphSetCoverages = markGlyphSetCoverages;
        Length = length;
        VariationStoreOffset = variationStore;
    }

    public static GlyphDefinitionTable Empty { get; } = new(default, default, [], [], 0, 0);

    public bool HasGlyphClasses => !_glyphClasses.IsNull;

    // The sanitized table's length, for the blocklist.
    public int Length { get; }

    // GDEF 1.3's ItemVariationStore, sanitized here and read by phase 8 of the shaping plan; 0 when there is none.
    public int VariationStoreOffset { get; }

    // The accelerator's constructor: a table HarfBuzz blocklists by its length and those of GSUB and GPOS is dropped.
    public static GlyphDefinitionTable Create(TableReader table, int gsubLength, int gposLength)
    {
        if (table.Length == 0 || table.UInt16(0) != 1 || IsBlocklisted(table.Length, gsubLength, gposLength))
        {
            return Empty;
        }

        int version = (int)table.UInt32(0);
        var glyphClasses = new ClassDefinition(table, table.UInt16(4));
        var markAttachClasses = new ClassDefinition(table, table.UInt16(10));
        SetDigest[] markGlyphSets = [];
        Coverage[] markGlyphSetCoverages = [];
        int markGlyphSetsOffset = version >= 0x00010002 ? table.UInt16(12) : 0;
        if (markGlyphSetsOffset != 0 && table.UInt16(markGlyphSetsOffset) == 1)
        {
            int count = table.UInt16(markGlyphSetsOffset + 2);
            markGlyphSets = new SetDigest[count];
            markGlyphSetCoverages = new Coverage[count];
            for (int i = 0; i < count; i++)
            {
                int coverage = (int)table.UInt32(markGlyphSetsOffset + 4 + (4 * i));
                markGlyphSetCoverages[i] = new Coverage(table, coverage == 0 ? 0 : markGlyphSetsOffset + coverage);
                _ = markGlyphSetCoverages[i].Collect(ref markGlyphSets[i]);
            }
        }

        int variationStore = version >= 0x00010003 ? (int)table.UInt32(14) : 0;
        return new GlyphDefinitionTable(
            glyphClasses,
            markAttachClasses,
            markGlyphSets,
            markGlyphSetCoverages,
            table.Length,
            variationStore
        );
    }

    // get_glyph_props: the class as a LookupFlag-compatible bit, a mark's attachment class in the high byte.
    public int GetGlyphProps(int glyph) =>
        _glyphClasses.GetClass(glyph) switch
        {
            BaseGlyph => GlyphProps.BaseGlyph,
            LigatureGlyph => GlyphProps.Ligature,
            MarkGlyph => GlyphProps.Mark | (_markAttachClasses.GetClass(glyph) << 8),
            _ => 0,
        };

    // mark_set_covers: HarfBuzz's accelerator holds each set exactly (hb_bit_set_t); the digest only rules glyphs out
    // before the coverage lookup. A set past the list covers nothing.
    public bool MarkSetCovers(int setIndex, int glyph) =>
        (uint)setIndex < (uint)_markGlyphSets.Length
        && _markGlyphSets[setIndex].MayHave((uint)glyph)
        && _markGlyphSetCoverages[setIndex].GetIndex(glyph) != Coverage.NotCovered;

    // GDEF::sanitize: a version other than 1 is accepted and reads as no table.
    public static bool Sanitize(Sanitizer s, int position)
    {
        if (!s.CheckStruct(position, 4))
        {
            return false;
        }

        if (s.UInt16(position) != 1)
        {
            return true;
        }

        int version = (int)s.UInt32(position);
        return s.Offset16(position + 4, position, ClassDefinition.Sanitize)
            && s.Offset16(position + 6, position, SanitizeAttachList)
            && s.Offset16(position + 8, position, SanitizeLigCaretList)
            && s.Offset16(position + 10, position, ClassDefinition.Sanitize)
            && (version < 0x00010002 || s.Offset16(position + 12, position, SanitizeMarkGlyphSets))
            && (version < 0x00010003 || s.Offset32(position + 14, position, SanitizeVariationStore));
    }

    // Device::sanitize: hinting formats 1 to 3 and the variation index 0x8000; other formats are accepted.
    public static bool SanitizeDevice(Sanitizer s, int position)
    {
        if (!s.CheckStruct(position + 4, 2))
        {
            return false;
        }

        switch (s.UInt16(position + 4))
        {
            case 1:
            case 2:
            case 3:
            {
                if (!s.CheckStruct(position, 6))
                {
                    return false;
                }

                int startSize = s.UInt16(position);
                int endSize = s.UInt16(position + 2);
                int format = s.UInt16(position + 4);
                int size = startSize > endSize ? 6 : 2 * (4 + ((endSize - startSize) >> (4 - format)));
                return s.CheckRange(position, size);
            }
            case 0x8000:
                return s.CheckStruct(position, 6);
            default:
                return true;
        }
    }

    private static bool SanitizeAttachList(Sanitizer s, int position) =>
        s.Offset16(position, position, Coverage.Sanitize)
        && s.Offset16Array(position + 2, position, static (s, point) => s.CheckArray16(point, 2));

    private static bool SanitizeLigCaretList(Sanitizer s, int position) =>
        s.Offset16(position, position, Coverage.Sanitize)
        && s.Offset16Array(
            position + 2,
            position,
            static (s, ligGlyph) => s.Offset16Array(ligGlyph, ligGlyph, SanitizeCaretValue)
        );

    private static bool SanitizeCaretValue(Sanitizer s, int position)
    {
        if (!s.CheckStruct(position, 2))
        {
            return false;
        }

        return s.UInt16(position) switch
        {
            1 or 2 => s.CheckStruct(position, 4),
            3 => s.CheckStruct(position, 6) && s.Offset16(position + 4, position, SanitizeDevice),
            _ => true,
        };
    }

    // MarkGlyphSets: format 1 is an array of 32-bit offsets to coverages.
    private static bool SanitizeMarkGlyphSets(Sanitizer s, int position)
    {
        if (!s.CheckStruct(position, 2))
        {
            return false;
        }

        if (s.UInt16(position) != 1)
        {
            return true;
        }

        if (!s.CheckArray16(position + 2, 4))
        {
            return false;
        }

        int count = s.UInt16(position + 2);
        for (int i = 0; i < count; i++)
        {
            if (!s.Offset32(position + 4 + (4 * i), position, Coverage.Sanitize))
            {
                return false;
            }
        }

        return true;
    }

    // ItemVariationStore::sanitize (hb-ot-layout-common.hh): format 1, the region list and each VarData.
    private static bool SanitizeVariationStore(Sanitizer s, int position)
    {
        if (!s.CheckStruct(position, 8) || s.UInt16(position) != 1)
        {
            return false;
        }

        if (!s.Offset32(position + 2, position, SanitizeRegionList) || !s.CheckArray16(position + 6, 4))
        {
            return false;
        }

        int count = s.UInt16(position + 6);
        for (int i = 0; i < count; i++)
        {
            if (!s.Offset32(position + 8 + (4 * i), position, SanitizeVarData))
            {
                return false;
            }
        }

        return true;
    }

    private static bool SanitizeRegionList(Sanitizer s, int position) =>
        s.CheckStruct(position, 4) && s.CheckArray(position + 4, (long)s.UInt16(position) * s.UInt16(position + 2), 6);

    private static bool SanitizeVarData(Sanitizer s, int position)
    {
        if (!s.CheckStruct(position, 6) || !s.CheckArray16(position + 4, 2))
        {
            return false;
        }

        int itemCount = s.UInt16(position);
        int wordSizeCount = s.UInt16(position + 2);
        int regionCount = s.UInt16(position + 4);
        int wordCount = wordSizeCount & 0x7FFF;
        bool longWords = (wordSizeCount & 0x8000) != 0;
        if (wordCount > regionCount)
        {
            return false;
        }

        long rowSize = longWords
            ? (4L * wordCount) + (2L * (regionCount - wordCount))
            : (2L * wordCount) + (regionCount - wordCount);
        return itemCount * rowSize <= uint.MaxValue && s.CheckRange(position + 6 + (2 * regionCount), itemCount * rowSize);
    }

    // GDEF::is_blocklisted (hb-ot-layout.cc): tables of known fonts whose classes are wrong, by the lengths of GDEF,
    // GSUB and GPOS, each taken to 21 bits as HB_CODEPOINT_ENCODE3 packs them.
    private static bool IsBlocklisted(int gdef, int gsub, int gpos) =>
        (gdef & 0x1FFFFF, gsub & 0x1FFFFF, gpos & 0x1FFFFF) switch
        {
            (442, 2874, 42038) or (430, 2874, 40662) or (442, 2874, 39116) or (430, 2874, 39374) => true,
            (490, 3046, 41638) or (478, 3046, 41902) => true,
            (898, 12554, 46470) or (910, 12566, 47732) or (928, 23298, 59332) or (940, 23310, 60732) => true,
            (964, 23836, 60072) or (976, 23832, 61456) or (994, 24474, 60336) or (1006, 24470, 61740) => true,
            (1006, 24576, 61346) or (1018, 24572, 62828) or (1006, 24576, 61352) or (1018, 24572, 62834) => true,
            (832, 7324, 47162) or (844, 7302, 45474) => true,
            (180, 13054, 7254) or (192, 12638, 7254) or (192, 12690, 7254) => true,
            (188, 248, 3852) or (188, 264, 3426) => true,
            (1058, 47032, 11818) or (1046, 47030, 12600) or (1058, 71796, 16770) or (1046, 71790, 17862) => true,
            (1046, 71788, 17112) or (1058, 71794, 17514) or (1330, 109904, 57938) or (1330, 109904, 58972) => true,
            (1004, 59092, 14836) => true,
            (588, 5078, 14418) or (588, 5078, 14238) or (894, 17162, 33960) or (894, 17154, 34472) => true,
            (816, 7868, 17052) or (816, 7868, 17138) => true,
            _ => false,
        };
}
