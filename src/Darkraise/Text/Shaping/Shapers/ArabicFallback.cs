// Origin: https://github.com/harfbuzz/harfbuzz/blob/11.4.5/src/hb-ot-shaper-arabic-fallback.hh
// Version: HarfBuzz 11.4.5, ported to C#.
// Licence: Old MIT (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using System.Buffers.Binary;
using Darkraise.Text.Shaping.OpenType;
using Darkraise.Text.Unicode.Data;

namespace Darkraise.Text.Shaping.Shapers;

// arabic_fallback_plan_t: shaping for a font that maps the Arabic Presentation Forms but has no init, medi, fina, isol
// or rlig of its own. One GSUB lookup per feature is synthesized from the font's cmap and applied by the common lookup
// engine; HarfBuzz's serializer is not ported, so a small writer lays the lookups out as a GSUB table. HarfBuzz's
// Windows-1256 lookups are built only into its Windows binaries and are left out, as its other builds leave them.
internal sealed class ArabicFallback
{
    private const int IgnoreMarks = 0x0008;

    // arabic_fallback_features: the shaping table's columns in order, then rlig once per ligature table.
    private static readonly uint[] Features =
    [
        ShapePlan.Tag("init"),
        ShapePlan.Tag("medi"),
        ShapePlan.Tag("fina"),
        ShapePlan.Tag("isol"),
        ShapePlan.Tag("rlig"),
        ShapePlan.Tag("rlig"),
        ShapePlan.Tag("rlig"),
    ];

    private static readonly ArabicFallback Empty = new([], LayoutTable.Empty);

    private readonly uint[] _masks;
    private readonly LayoutTable _table;

    private ArabicFallback(uint[] masks, LayoutTable table)
    {
        _masks = masks;
        _table = table;
    }

    // arabic_fallback_plan_create through arabic_fallback_plan_init_unicode: a lookup for each feature the plan masks
    // and the font can fill.
    public static ArabicFallback Create(ShapePlan plan, ShapingFont font)
    {
        var masks = new List<uint>();
        var lookups = new List<byte[]>();
        for (int i = 0; i < Features.Length; i++)
        {
            uint mask = plan.Map.Get1Mask(Features[i]);
            if (mask == 0)
            {
                continue;
            }

            byte[]? lookup = i switch
            {
                < 4 => SingleLookup(font, i),
                4 => LigatureLookup(font, ArabicShapingData.Ligatures3, 2, IgnoreMarks),
                5 => LigatureLookup(font, ArabicShapingData.Ligatures, 1, IgnoreMarks),
                _ => LigatureLookup(font, ArabicShapingData.MarkLigatures, 1, 0),
            };
            if (lookup is not null)
            {
                masks.Add(mask);
                lookups.Add(lookup);
            }
        }

        return masks.Count == 0
            ? Empty
            : new ArabicFallback([.. masks], LayoutTable.Create(new TableReader(Gsub(lookups), "GSUB")));
    }

    // arabic_fallback_plan_shape: each lookup over the whole buffer under its feature's mask.
    public void Shape(ShapingFont font, ShapingBuffer buffer)
    {
        if (_masks.Length != 0)
        {
            LookupApplier.SubstituteSynthesized(font, buffer, _table, _masks);
        }
    }

    // arabic_fallback_synthesize_lookup_single: each letter whose form the font maps, to that form.
    private static byte[]? SingleLookup(ShapingFont font, int column)
    {
        ReadOnlySpan<ushort> forms = ArabicShapingData.Forms;
        var pairs = new List<(ushort Glyph, ushort Substitute)>();
        for (int u = ArabicShapingData.First; u <= ArabicShapingData.Last; u++)
        {
            int s = forms[(4 * (u - ArabicShapingData.First)) + column];
            if (
                s == 0
                || !font.TryGetNominalGlyph(u, out int glyph)
                || !font.TryGetNominalGlyph(s, out int substitute)
                || glyph == substitute
                || glyph > 0xFFFF
                || substitute > 0xFFFF
            )
            {
                continue;
            }

            pairs.Add(((ushort)glyph, (ushort)substitute));
        }

        if (pairs.Count == 0)
        {
            return null;
        }

        // hb_stable_sort by glyph; List.Sort is not stable, so the index breaks ties.
        (ushort Glyph, ushort Substitute)[] sorted =
        [
            .. pairs.Select((pair, index) => (pair, index)).OrderBy(p => p.pair.Glyph).ThenBy(p => p.index).Select(p => p.pair),
        ];

        // SingleSubstFormat2 and a format 1 coverage.
        var writer = new GsubWriter();
        writer.LookupHeader(1, IgnoreMarks);
        int subtable = writer.Length;
        writer.UInt16(2);
        int coverageOffset = writer.Reserve();
        writer.UInt16(sorted.Length);
        foreach ((_, ushort substitute) in sorted)
        {
            writer.UInt16(substitute);
        }

        writer.Patch(coverageOffset, writer.Length - subtable);
        writer.Coverage(sorted.Select(p => p.Glyph));
        return writer.ToArray();
    }

    // arabic_fallback_synthesize_lookup_ligature: per first component the font maps, the ligatures whose glyph and
    // other components it maps. The table lists a first component, its count, then per ligature the components and
    // the ligature.
    private static byte[]? LigatureLookup(ShapingFont font, ReadOnlySpan<ushort> table, int componentCount, int lookupFlags)
    {
        var firsts = new List<(ushort Glyph, int At)>();
        for (int at = 0; at < table.Length; at += 2 + (table[at + 1] * (componentCount + 1)))
        {
            if (font.TryGetNominalGlyph(table[at], out int glyph))
            {
                firsts.Add(((ushort)glyph, at));
            }
        }

        (ushort Glyph, int At)[] sortedFirsts =
        [
            .. firsts
                .Select((first, index) => (first, index))
                .OrderBy(p => p.first.Glyph)
                .ThenBy(p => p.index)
                .Select(p => p.first),
        ];

        var ligatureCounts = new int[sortedFirsts.Length];
        var ligatures = new List<ushort>();
        var components = new List<ushort>();
        for (int i = 0; i < sortedFirsts.Length; i++)
        {
            int at = sortedFirsts[i].At;
            for (int index = 0; index < table[at + 1]; index++)
            {
                int entry = at + 2 + (index * (componentCount + 1));
                if (!font.TryGetNominalGlyph(table[entry + componentCount], out int ligatureGlyph))
                {
                    continue;
                }

                // HarfBuzz keeps the components it mapped before one it could not, so the later ligatures' components
                // shift; the port keeps that.
                bool matched = true;
                for (int j = 0; j < componentCount; j++)
                {
                    int u = table[entry + j];
                    if (u == 0 || !font.TryGetNominalGlyph(u, out int componentGlyph))
                    {
                        matched = false;
                        break;
                    }

                    components.Add((ushort)componentGlyph);
                }

                if (!matched)
                {
                    continue;
                }

                ligatures.Add((ushort)ligatureGlyph);
                ligatureCounts[i]++;
            }
        }

        if (ligatures.Count == 0)
        {
            return null;
        }

        // LigatureSubstFormat1 and a format 1 coverage of the first components.
        var writer = new GsubWriter();
        writer.LookupHeader(4, lookupFlags);
        int subtable = writer.Length;
        writer.UInt16(1);
        int coverageOffset = writer.Reserve();
        writer.UInt16(sortedFirsts.Length);
        int setOffsets = writer.Length;
        for (int i = 0; i < sortedFirsts.Length; i++)
        {
            writer.Reserve();
        }

        int ligature = 0;
        int component = 0;
        for (int i = 0; i < sortedFirsts.Length; i++)
        {
            int set = writer.Length;
            writer.Patch(setOffsets + (2 * i), set - subtable);
            writer.UInt16(ligatureCounts[i]);
            int ligatureOffsets = writer.Length;
            for (int k = 0; k < ligatureCounts[i]; k++)
            {
                writer.Reserve();
            }

            for (int k = 0; k < ligatureCounts[i]; k++)
            {
                writer.Patch(ligatureOffsets + (2 * k), writer.Length - set);
                writer.UInt16(ligatures[ligature++]);
                writer.UInt16(1 + componentCount);
                for (int j = 0; j < componentCount; j++)
                {
                    writer.UInt16(components[component++]);
                }
            }
        }

        writer.Patch(coverageOffset, writer.Length - subtable);
        writer.Coverage(sortedFirsts.Select(f => f.Glyph));
        return writer.ToArray();
    }

    // A GSUB 1.0 table with no scripts or features and these lookups in its lookup list.
    private static byte[] Gsub(List<byte[]> lookups)
    {
        const int header = 10;
        int listLength = 2 + (2 * lookups.Count);
        var gsub = new byte[header + listLength + lookups.Sum(l => l.Length)];
        Span<byte> span = gsub;
        BinaryPrimitives.WriteUInt16BigEndian(span, 1);
        BinaryPrimitives.WriteUInt16BigEndian(span[8..], header);
        BinaryPrimitives.WriteUInt16BigEndian(span[header..], (ushort)lookups.Count);
        int at = listLength;
        for (int i = 0; i < lookups.Count; i++)
        {
            BinaryPrimitives.WriteUInt16BigEndian(span[(header + 2 + (2 * i))..], checked((ushort)at));
            lookups[i].CopyTo(span[(header + at)..]);
            at += lookups[i].Length;
        }

        return gsub;
    }

    // Big-endian 16-bit fields of one lookup, its offsets relative to where it says.
    private sealed class GsubWriter
    {
        private readonly List<byte> _bytes = [];

        public int Length => _bytes.Count;

        // A lookup of one subtable, which starts right after the header.
        public void LookupHeader(int type, int flags)
        {
            UInt16(type);
            UInt16(flags);
            UInt16(1);
            UInt16(8);
        }

        public void UInt16(int value)
        {
            _bytes.Add((byte)(value >> 8));
            _bytes.Add((byte)value);
        }

        public int Reserve()
        {
            int at = _bytes.Count;
            UInt16(0);
            return at;
        }

        public void Patch(int at, int value)
        {
            ushort field = checked((ushort)value);
            _bytes[at] = (byte)(field >> 8);
            _bytes[at + 1] = (byte)field;
        }

        public void Coverage(IEnumerable<ushort> glyphs)
        {
            ushort[] list = [.. glyphs];
            UInt16(1);
            UInt16(list.Length);
            foreach (ushort glyph in list)
            {
                UInt16(glyph);
            }
        }

        public byte[] ToArray() => [.. _bytes];
    }
}
