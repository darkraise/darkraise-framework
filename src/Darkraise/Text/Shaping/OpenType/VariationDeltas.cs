// Origin: https://github.com/harfbuzz/harfbuzz/blob/11.4.5/src/hb-ot-layout-common.hh
// Version: HarfBuzz 11.4.5, ported to C#.
// Licence: Old MIT (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using Darkraise.Text.Fonts.Variations;

namespace Darkraise.Text.Shaping.OpenType;

// ItemVarStoreInstancer over GDEF's ItemVariationStore, and Device::get_x_delta for the VariationIndex tables of GPOS
// values and anchors and the ConditionValue conditions of FeatureVariations. The location is the instance's, rounded to
// 2.14 as HarfBuzz's font->coords; the store is the font module's reader, its region scales taken once per font.
internal sealed class VariationDeltas
{
    // VarIdx::NO_VARIATION.
    public const uint NoVariation = 0xFFFFFFFF;

    // DeviceFormat of a VariationIndex table.
    private const int VariationIndexFormat = 0x8000;

    private readonly ItemVariationStore? _store;
    private readonly float[] _scales;
    private readonly int[] _coords;

    public VariationDeltas(int[] coords, ItemVariationStore? store, float[] scales)
    {
        _coords = coords;
        _store = store;
        _scales = scales;
        HasNonzeroCoords = coords.AsSpan().ContainsAnyExcept(0);
    }

    public static VariationDeltas None { get; } = new([], null, []);

    // font->coords: the normalized coordinates in 2.14 units, one per axis; empty for a font at its default.
    public ReadOnlySpan<int> Coords => _coords;

    // font->has_nonzero_coords: Device tables apply only away from the default, there being no ppem (shaping plan D8).
    public bool HasNonzeroCoords { get; }

    // The 2.14 coordinate HarfBuzz keeps for a normalized one (roundf).
    public static int ToF2Dot14(float coordinate) => (int)MathF.Round(coordinate * 16384f, MidpointRounding.AwayFromZero);

    // ItemVarStoreInstancer::operator(): no store, no coordinates or NO_VARIATION give 0, as does an index the store does
    // not hold. A delta costs its list's region count, charged to the budget when there is one.
    public float GetDelta(uint varIdx, ShapingBuffer? budget)
    {
        if (_store is null || _coords.Length == 0 || varIdx == NoVariation)
        {
            return 0;
        }

        int list = (int)(varIdx >> 16);
        budget?.ConsumeOperations(1 + (_store.GetRegionCount(list) ?? 0));
        return _store.GetDelta(list, (int)(varIdx & 0xFFFF), _scales);
    }

    // Device::get_x_delta and get_y_delta: the hinting formats need a ppem (none, D8) and give 0, as an unknown format
    // does; a VariationIndex gives the store's delta at the location. `device` is a sanitized Device or 0 for Null.
    public float GetDeviceDelta(TableReader table, int device, ShapingBuffer budget)
    {
        if (device == 0 || table.UInt16(device + 4) != VariationIndexFormat)
        {
            return 0;
        }

        return GetDelta(((uint)table.UInt16(device) << 16) | table.UInt16(device + 2), budget);
    }
}
