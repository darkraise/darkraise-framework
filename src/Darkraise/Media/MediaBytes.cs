using System.Buffers.Binary;
using Darkraise.Imaging;

namespace Darkraise.Media;

/// <summary>Reads numbers, the greatest byte first, out of a part of a file whose end it does not pass.</summary>
/// <param name="data">The part.</param>
/// <param name="what">What it is, for the failure when it is too short.</param>
internal ref struct MediaBytes(ReadOnlySpan<byte> data, string what)
{
    private readonly ReadOnlySpan<byte> _data = data;

    internal int Position { get; private set; }

    internal readonly int Remaining => _data.Length - Position;

    internal readonly ReadOnlySpan<byte> Rest => _data[Position..];

    internal ReadOnlySpan<byte> Take(long count)
    {
        if (count < 0 || count > Remaining)
            throw new MalformedFileException($"The media file is damaged: {what} is too short.");
        ReadOnlySpan<byte> taken = _data.Slice(Position, (int)count);
        Position += (int)count;
        return taken;
    }

    internal void Skip(long count) => Take(count);

    internal byte U8() => Take(1)[0];

    internal int U16() => BinaryPrimitives.ReadUInt16BigEndian(Take(2));

    internal int U24()
    {
        ReadOnlySpan<byte> bytes = Take(3);
        return bytes[0] << 16 | bytes[1] << 8 | bytes[2];
    }

    internal uint U32() => BinaryPrimitives.ReadUInt32BigEndian(Take(4));

    internal int I32() => BinaryPrimitives.ReadInt32BigEndian(Take(4));

    internal long I64() => BinaryPrimitives.ReadInt64BigEndian(Take(8));

    /// <summary>A number of 8 bytes that counts something, which is not negative.</summary>
    internal long U64()
    {
        long value = I64();
        return value >= 0
            ? value
            : throw new MalformedFileException($"The media file is damaged: {what} has too large a number.");
    }
}
