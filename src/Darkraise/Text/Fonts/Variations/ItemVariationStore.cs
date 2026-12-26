// Origin: https://github.com/harfbuzz/ttf-parser/blob/v0.25.1/src/var_store.rs
// Version: ttf-parser 0.25.1, ported to C#.
// Licence: MIT (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using Darkraise.Imaging;
using Darkraise.IO;

namespace Darkraise.Text.Fonts.Variations;

// Adjustments of single values, such as advances. Each is named by a list and a row in it; a row holds one delta per
// region its list names.
internal sealed class ItemVariationStore
{
    private const int RegionAxisBytes = 3 * F2Dot14.Bytes;
    private const int LongWords = 0x8000;
    private const string Structure = "item variation store";

    // What one list takes in memory.
    private const int ListCost = 24;

    private const int RegionsPerTokenCheck = 4_096;

    private readonly ReadOnlyMemory<byte> _data;
    private readonly int _regionsStart;
    private readonly int _axisCount;
    private readonly int _regionCount;
    private readonly DeltaList[] _lists;

    private ItemVariationStore(ReadOnlyMemory<byte> data, int regionsStart, int axisCount, int regionCount, DeltaList[] lists)
    {
        _data = data;
        _regionsStart = regionsStart;
        _axisCount = axisCount;
        _regionCount = regionCount;
        _lists = lists;
    }

    // `data` starts at the store and may run on past it.
    public static ItemVariationStore Parse(ReadOnlyMemory<byte> data, LoadContext context)
    {
        var header = new FontReader(data.Span, Structure);
        int format = header.ReadUInt16();
        if (format != 1)
        {
            throw new MalformedFileException($"The item variation store has the format {format}.");
        }

        uint regionsOffset = header.ReadUInt32();
        int listCount = header.ReadUInt16();
        if (header.Remaining / 4 < listCount)
        {
            throw new MalformedFileException($"The item variation store declares {listCount} lists and ends before them.");
        }

        var regions = new FontReader(From(data, regionsOffset).Span, Structure);
        int axisCount = regions.ReadUInt16();
        int regionCount = regions.ReadUInt16();
        if ((long)axisCount * regionCount * RegionAxisBytes > regions.Remaining)
        {
            throw new MalformedFileException(
                $"The item variation store declares {regionCount} regions of {axisCount} axes and ends before them."
            );
        }

        context.Charge((long)listCount * ListCost, Structure);
        DeltaList[] lists = AllocationHook.Allocate<DeltaList>(listCount);
        for (int i = 0; i < lists.Length; i++)
        {
            uint offset = header.ReadUInt32();
            lists[i] = offset == 0 ? default : DeltaList.Parse(From(data, offset).Span, (int)offset);
        }

        return new ItemVariationStore(data, (int)regionsOffset + regions.Position, axisCount, regionCount, lists);
    }

    // How far each region applies at a location. Asking once per instance bounds the work of a delta by its own row. The
    // pass is linear in the store's region bytes; the token is checked every RegionsPerTokenCheck regions.
    public float[] GetScales(ReadOnlySpan<float> location, CancellationToken cancellationToken = default)
    {
        float[] scales = AllocationHook.Allocate<float>(_regionCount);
        int regionBytes = _axisCount * RegionAxisBytes;
        for (int i = 0; i < scales.Length; i++)
        {
            if (i % RegionsPerTokenCheck == 0)
            {
                cancellationToken.ThrowIfCancellationRequested();
            }

            var reader = new FontReader(_data.Span.Slice(_regionsStart + (i * regionBytes), regionBytes), Structure);
            float scale = 1;
            for (int axis = 0; axis < _axisCount && scale != 0; axis++)
            {
                var region = new VariationRegion(F2Dot14.Read(ref reader), F2Dot14.Read(ref reader), F2Dot14.Read(ref reader));
                scale *= region.ScaleAt(axis < location.Length ? location[axis] : 0);
            }

            scales[i] = scale;
        }

        return scales;
    }

    // A list or a row the store does not hold adjusts nothing; fonts name one on purpose for a value that stays.
    public float GetDelta(int list, int row, ReadOnlySpan<float> scales)
    {
        if (list >= _lists.Length || row >= _lists[list].RowCount)
        {
            return 0;
        }

        DeltaList deltas = _lists[list];
        var regions = new FontReader(_data.Span[deltas.RegionsStart..], Structure);
        var values = new FontReader(_data.Span[(deltas.RowsStart + (row * deltas.RowBytes))..], Structure);
        float sum = 0;
        for (int i = 0; i < deltas.RegionCount; i++)
        {
            int value = deltas.IsLong
                ? (i < deltas.WordCount ? values.ReadInt32() : values.ReadInt16())
                : (i < deltas.WordCount ? values.ReadInt16() : (sbyte)values.ReadByte());
            int region = regions.ReadUInt16();
            sum += region < scales.Length ? value * scales[region] : 0;
        }

        return sum;
    }

    // How many regions a list names; null for a list the store does not hold.
    public int? GetRegionCount(int list) => list >= 0 && list < _lists.Length ? _lists[list].RegionCount : null;

    // The same for deltas kept outside the store, one per region of the list, as CFF2 programs hold theirs.
    public double GetDelta(int list, ReadOnlySpan<double> deltas, ReadOnlySpan<float> scales)
    {
        var regions = new FontReader(_data.Span[_lists[list].RegionsStart..], Structure);
        double sum = 0;
        foreach (double delta in deltas)
        {
            int region = regions.ReadUInt16();
            sum += region < scales.Length ? delta * scales[region] : 0;
        }

        return sum;
    }

    private static ReadOnlyMemory<byte> From(ReadOnlyMemory<byte> data, uint offset) =>
        offset <= data.Length
            ? data[(int)offset..]
            : throw new MalformedFileException($"The item variation store has {data.Length} bytes and names offset {offset}.");

    // The first WordCount deltas of a row are twice as wide as the rest. Every row lies inside the store.
    private readonly record struct DeltaList(
        int RowCount,
        int WordCount,
        int RegionCount,
        bool IsLong,
        int RegionsStart,
        int RowsStart
    )
    {
        public int RowBytes => (RegionCount + WordCount) * (IsLong ? 2 : 1);

        public static DeltaList Parse(ReadOnlySpan<byte> data, int start)
        {
            var reader = new FontReader(data, Structure);
            int rows = reader.ReadUInt16();
            int words = reader.ReadUInt16();
            int regions = reader.ReadUInt16();
            int regionsStart = reader.Position;
            reader.Skip(2 * regions);
            var list = new DeltaList(
                rows,
                words & ~LongWords,
                regions,
                (words & LongWords) != 0,
                start + regionsStart,
                start + reader.Position
            );
            if (list.WordCount > regions || (long)rows * list.RowBytes > reader.Remaining)
            {
                throw new MalformedFileException(
                    $"The item variation store has a list of {rows} rows, {regions} deltas each, {list.WordCount} of them "
                        + $"wide, in {reader.Remaining} bytes."
                );
            }

            return list;
        }
    }
}
