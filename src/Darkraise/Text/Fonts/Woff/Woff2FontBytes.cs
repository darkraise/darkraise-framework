using Darkraise.Text.Fonts.Sfnt;

namespace Darkraise.Text.Fonts.Woff;

// The tables of an unpacked WOFF2 font, each in memory of its own, at offsets that only tell them apart.
internal sealed class Woff2FontBytes : FontBytes
{
    private readonly Dictionary<long, ReadOnlyMemory<byte>> _tables = [];
    private long _length;

    public override long Length => _length;

    public TableRecord Add(uint tag, ReadOnlyMemory<byte> data)
    {
        var record = new TableRecord(tag, (uint)_length, (uint)data.Length);
        if (!data.IsEmpty)
        {
            _tables.Add(_length, data);
            _length += data.Length;
        }

        return record;
    }

    // Tables are read from their start, whole or in part.
    protected override ReadOnlyMemory<byte> Fetch(long offset, int length, string structure) => _tables[offset][..length];
}
