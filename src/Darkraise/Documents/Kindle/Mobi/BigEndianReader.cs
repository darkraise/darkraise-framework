using System.Buffers.Binary;

namespace Darkraise.Documents.Kindle.Mobi;

/// <summary>Reads numbers at places of a record.</summary>
internal readonly ref struct BigEndianReader(ReadOnlySpan<byte> record)
{
    private readonly ReadOnlySpan<byte> _record = record;

    internal bool Has(ReadOnlySpan<byte> mark) => _record.StartsWith(mark) && IsThere(0, 12);

    internal bool IsThere(long at, int length) => at <= _record.Length - length;

    internal uint Number(int at) => BinaryPrimitives.ReadUInt32BigEndian(_record[at..]);
}
