using System.Buffers.Binary;
using Darkraise.Archives.Compression;

namespace Darkraise.Archives.Rar;

/// <summary>Reads the bits of RAR's packed data, the highest of a byte first.</summary>
internal sealed class RarBits(ByteFeed feed)
{
    private int _bit;

    /// <summary>How many bits were taken so far.</summary>
    internal long Taken { get; private set; }

    /// <summary>The place in the buffer of the feed, in bits. A read may move the buffer.</summary>
    internal int At => (feed.Position * 8) + _bit;

    /// <summary>Goes on behind bits that a decoder took from the buffer itself.</summary>
    internal void MoveTo(int at)
    {
        Taken += at - At;
        feed.Position = at >> 3;
        _bit = at & 7;
    }

    /// <summary>At least 57 bits from a place in the buffer on, the first one highest.</summary>
    internal static ulong Peek(byte[] buffer, int at) =>
        BinaryPrimitives.ReadUInt64BigEndian(buffer.AsSpan(at >> 3, sizeof(ulong))) << (at & 7);

    /// <summary>Reads up to 32 bits.</summary>
    internal uint Read(int count)
    {
        if (count == 0)
            return 0;
        feed.Ensure(16);
        uint value = (uint)(Peek(feed.Buffer, At) >> (64 - count));
        MoveTo(At + count);
        return value;
    }

    internal void Align() => MoveTo((At + 7) & ~7);

    internal int Read(RarCode code)
    {
        feed.Ensure(16);
        int at = At,
            symbol = code.Decode(Peek(feed.Buffer, at), ref at);
        MoveTo(at);
        return symbol;
    }
}
