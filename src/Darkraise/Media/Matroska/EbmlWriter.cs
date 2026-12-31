using System.Buffers;
using System.Buffers.Binary;
using System.Numerics;
using System.Text;

namespace Darkraise.Media.Matroska;

/// <summary>Puts elements of a Matroska file together in memory.</summary>
internal sealed class EbmlWriter
{
    private readonly ArrayBufferWriter<byte> _data = new();

    internal int Length => _data.WrittenCount;

    internal ReadOnlySpan<byte> Written => _data.WrittenSpan;

    internal void Clear() => _data.ResetWrittenCount();

    internal void Group(uint id, Action<EbmlWriter> content)
    {
        var inner = new EbmlWriter();
        content(inner);
        Bytes(id, inner.Written);
    }

    internal void Bytes(uint id, ReadOnlySpan<byte> value)
    {
        Head(id, value.Length);
        _data.Write(value);
    }

    /// <summary>The start of an element, whose content comes after it.</summary>
    internal void Head(uint id, long size)
    {
        Id(id);
        int length = 1;
        // All ones would say that the size is not known.
        while (size >= (1L << 7 * length) - 1)
            length++;
        Size(size, length);
    }

    /// <summary>A size in a number of bytes.</summary>
    internal void Size(long size, int length)
    {
        Span<byte> bytes = stackalloc byte[8];
        BinaryPrimitives.WriteInt64BigEndian(bytes, size | 1L << 7 * length);
        _data.Write(bytes[^length..]);
    }

    internal void Raw(ReadOnlySpan<byte> bytes) => _data.Write(bytes);

    internal void Number(uint id, long value)
    {
        Span<byte> bytes = stackalloc byte[8];
        BinaryPrimitives.WriteInt64BigEndian(bytes, value);
        int length = Math.Max((71 - BitOperations.LeadingZeroCount((ulong)value)) / 8, 1);
        Bytes(id, bytes[^length..]);
    }

    /// <summary>A number that may be negative.</summary>
    internal void SignedNumber(uint id, long value)
    {
        Span<byte> bytes = stackalloc byte[8];
        BinaryPrimitives.WriteInt64BigEndian(bytes, value);
        Bytes(id, bytes);
    }

    internal void Double(uint id, double value)
    {
        Span<byte> bytes = stackalloc byte[8];
        BinaryPrimitives.WriteDoubleBigEndian(bytes, value);
        Bytes(id, bytes);
    }

    internal void Text(uint id, string value) => Bytes(id, Encoding.UTF8.GetBytes(value));

    private void Id(uint id)
    {
        Span<byte> bytes = stackalloc byte[4];
        BinaryPrimitives.WriteUInt32BigEndian(bytes, id);
        _data.Write(bytes[(BitOperations.LeadingZeroCount(id) / 8)..]);
    }
}
