namespace Darkraise.Video.Vp9.Encoding;

/// <summary>Writes the bits at the beginning of a frame, which nothing compresses.</summary>
internal sealed class HeaderBitWriter
{
    private readonly List<byte> _data = [];
    private int _count;

    /// <summary>The bytes that were begun.</summary>
    internal byte[] ToArray() => [.. _data];

    internal void Write(bool bit)
    {
        if ((_count & 7) == 0)
            _data.Add(0);
        if (bit)
            _data[^1] |= (byte)(0x80 >> (_count & 7));
        _count++;
    }

    /// <summary>Writes a number, the highest bit first.</summary>
    internal void Write(int value, int bits)
    {
        while (--bits >= 0)
            Write((value >> bits & 1) != 0);
    }

    /// <summary>Writes a number and behind it whether it is below 0.</summary>
    internal void WriteSigned(int value, int bits)
    {
        Write(Math.Abs(value), bits);
        Write(value < 0);
    }
}
