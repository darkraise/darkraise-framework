// Origin: https://github.com/harfbuzz/ttf-parser/blob/v0.25.1/src/tables/hvar.rs
// Version: ttf-parser 0.25.1, ported to C#.
// Licence: MIT (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using Darkraise.Imaging;

namespace Darkraise.Text.Fonts.Variations;

// HVAR, and VVAR, which has the same layout with a map for the vertical origins at its end.
internal sealed class MetricsVariations
{
    private readonly ItemVariationStore _store;
    private readonly DeltaSetIndexMap? _advances;
    private readonly DeltaSetIndexMap? _bearings;
    private readonly DeltaSetIndexMap? _origins;

    private MetricsVariations(
        ItemVariationStore store,
        DeltaSetIndexMap? advances,
        DeltaSetIndexMap? bearings,
        DeltaSetIndexMap? origins
    )
    {
        _store = store;
        _advances = advances;
        _bearings = bearings;
        _origins = origins;
    }

    public static MetricsVariations Parse(ReadOnlyMemory<byte> data, bool isVertical, LoadContext context)
    {
        string table = isVertical ? "VVAR" : "HVAR";
        var reader = new FontReader(data.Span, $"{table} table");
        uint version = reader.ReadUInt32();
        if (version != 0x00010000)
        {
            throw new MalformedFileException($"The {table} table has the version 0x{version:X8}.");
        }

        var store = ItemVariationStore.Parse(From(reader.ReadUInt32()), context);
        DeltaSetIndexMap? advances = Map(reader.ReadUInt32());
        DeltaSetIndexMap? bearings = Map(reader.ReadUInt32());
        // The far side bearings follow from the other values.
        reader.Skip(4);
        return new MetricsVariations(store, advances, bearings, isVertical ? Map(reader.ReadUInt32()) : null);

        DeltaSetIndexMap? Map(uint offset) => offset == 0 ? null : DeltaSetIndexMap.Parse(From(offset));

        ReadOnlyMemory<byte> From(uint offset) =>
            offset <= data.Length
                ? data[(int)offset..]
                : throw new MalformedFileException($"The {table} table has {data.Length} bytes and names offset {offset}.");
    }

    public AtLocation At(ReadOnlySpan<float> location) => new(this, _store.GetScales(location));

    // The changes at one location, in font units; null for a value the table says nothing about.
    internal sealed class AtLocation(MetricsVariations table, float[] scales)
    {
        public float GetAdvanceDelta(int glyphId)
        {
            (int list, int row) = table._advances?.Find(glyphId) ?? (0, glyphId);
            return table._store.GetDelta(list, row, scales);
        }

        // How many deltas GetAdvanceDelta adds up.
        public int GetAdvanceWork(int glyphId) => table._store.GetRegionCount(table._advances?.Find(glyphId).List ?? 0) ?? 0;

        public float? FindBearingDelta(int glyphId) => Find(table._bearings, glyphId);

        public float? FindOriginDelta(int glyphId) => Find(table._origins, glyphId);

        private float? Find(DeltaSetIndexMap? map, int glyphId)
        {
            if (map is null)
            {
                return null;
            }

            (int list, int row) = map.Find(glyphId);
            return table._store.GetDelta(list, row, scales);
        }
    }
}
