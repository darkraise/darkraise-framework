// Origin: https://github.com/harfbuzz/ttf-parser/blob/v0.25.1/src/tables/mvar.rs
// Version: ttf-parser 0.25.1, ported to C#.
// Licence: MIT (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using System.Buffers.Binary;
using Darkraise.Imaging;

namespace Darkraise.Text.Fonts.Variations;

// The changes of values that belong to the whole font, each named by a tag.
internal sealed class MvarTable
{
    private const int HeaderBytes = 12;
    private const int RecordBytes = 8;

    private readonly ReadOnlyMemory<byte> _records;
    private readonly int _count;
    private readonly int _recordSize;
    private readonly ItemVariationStore? _store;

    private MvarTable(ReadOnlyMemory<byte> records, int count, int recordSize, ItemVariationStore? store)
    {
        _records = records;
        _count = count;
        _recordSize = recordSize;
        _store = store;
    }

    public static MvarTable Parse(ReadOnlyMemory<byte> data, LoadContext context)
    {
        var reader = new FontReader(data.Span, "MVAR table");
        uint version = reader.ReadUInt32();
        if (version != 0x00010000)
        {
            throw new MalformedFileException($"The MVAR table has the version 0x{version:X8}.");
        }

        reader.Skip(2);
        int recordSize = reader.ReadUInt16();
        int count = reader.ReadUInt16();
        int storeOffset = reader.ReadUInt16();
        if (count > 0 && (recordSize < RecordBytes || (long)count * recordSize > reader.Remaining))
        {
            throw new MalformedFileException(
                $"The MVAR table declares {count} values of {recordSize} bytes in {data.Length} bytes."
            );
        }

        if (storeOffset > data.Length)
        {
            throw new MalformedFileException($"The MVAR table has {data.Length} bytes and names offset {storeOffset}.");
        }

        ItemVariationStore? store = storeOffset == 0 ? null : ItemVariationStore.Parse(data[storeOffset..], context);
        return new MvarTable(data[HeaderBytes..], count, recordSize, store);
    }

    public MetricDeltas At(ReadOnlySpan<float> location) =>
        _store is null ? default : new MetricDeltas(this, _store.GetScales(location));

    private float GetDelta(uint tag, ReadOnlySpan<float> scales)
    {
        int low = 0;
        int high = _count - 1;
        while (low <= high)
        {
            int middle = (low + high) / 2;
            ReadOnlySpan<byte> record = _records.Span.Slice(middle * _recordSize, RecordBytes);
            uint found = BinaryPrimitives.ReadUInt32BigEndian(record);
            if (found == tag)
            {
                return _store!.GetDelta(
                    BinaryPrimitives.ReadUInt16BigEndian(record[4..]),
                    BinaryPrimitives.ReadUInt16BigEndian(record[6..]),
                    scales
                );
            }

            if (found < tag)
            {
                low = middle + 1;
            }
            else
            {
                high = middle - 1;
            }
        }

        return 0;
    }

    // The changes at one location; the default value changes nothing.
    internal readonly struct MetricDeltas(MvarTable table, float[] scales)
    {
        private readonly MvarTable? _table = table;

        public float this[uint tag] => _table?.GetDelta(tag, scales) ?? 0;
    }
}
