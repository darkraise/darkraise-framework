using System.Buffers;
using System.Buffers.Binary;
using System.Text;

namespace Darkraise.Media.Mp4;

/// <summary>Puts boxes together in memory.</summary>
internal sealed class Mp4BoxWriter
{
    private readonly ArrayBufferWriter<byte> _data = new();
    private readonly List<(int Offset, int Value)> _patches = [];

    internal int Length => _data.WrittenCount;

    /// <summary>What was written, with the sizes of all boxes.</summary>
    internal byte[] ToArray()
    {
        byte[] all = _data.WrittenSpan.ToArray();
        foreach ((int offset, int value) in _patches)
            BinaryPrimitives.WriteInt32BigEndian(all.AsSpan(offset), value);
        return all;
    }

    internal void Box(string type, Action content)
    {
        int start = Length;
        U32(0);
        Text(type);
        content();
        _patches.Add((start, Length - start));
    }

    /// <summary>A box that begins with a version and flags.</summary>
    internal void FullBox(string type, int version, int flags, Action content) =>
        Box(
            type,
            () =>
            {
                U32((uint)(version << 24 | flags));
                content();
            }
        );

    /// <summary>Changes a number that was written.</summary>
    internal void Patch(int offset, int value) => _patches.Add((offset, value));

    internal void U8(int value) => Bytes([(byte)value]);

    internal void U16(int value)
    {
        BinaryPrimitives.WriteUInt16BigEndian(_data.GetSpan(2), (ushort)value);
        _data.Advance(2);
    }

    internal void U32(long value)
    {
        BinaryPrimitives.WriteUInt32BigEndian(_data.GetSpan(4), checked((uint)value));
        _data.Advance(4);
    }

    internal void I32(long value)
    {
        BinaryPrimitives.WriteInt32BigEndian(_data.GetSpan(4), checked((int)value));
        _data.Advance(4);
    }

    internal void I64(long value)
    {
        BinaryPrimitives.WriteInt64BigEndian(_data.GetSpan(8), value);
        _data.Advance(8);
    }

    internal void Bytes(ReadOnlySpan<byte> bytes) => _data.Write(bytes);

    internal void Zeros(int count)
    {
        _data.GetSpan(count)[..count].Clear();
        _data.Advance(count);
    }

    internal void Text(string text) => Bytes(Encoding.UTF8.GetBytes(text));
}
