using Darkraise.Imaging;

namespace Darkraise.Video.Vp9;

/// <summary>Reads the bits at the beginning of a frame, which nothing compresses.</summary>
internal ref struct HeaderBits(ReadOnlySpan<byte> data)
{
    private readonly ReadOnlySpan<byte> _data = data;
    private int _at;

    /// <summary>How many bytes were begun.</summary>
    internal readonly int Bytes => (_at + 7) / 8;

    internal bool Read()
    {
        if (_at >> 3 >= _data.Length)
            throw new MalformedFileException("A frame ends in its header.");
        bool bit = (_data[_at >> 3] >> (7 - (_at & 7)) & 1) != 0;
        _at++;
        return bit;
    }

    /// <summary>Reads a number, the highest bit first.</summary>
    internal int Read(int bits)
    {
        int value = 0;
        while (bits-- > 0)
            value = value << 1 | (Read() ? 1 : 0);
        return value;
    }

    /// <summary>Reads a number and behind it whether it is below 0.</summary>
    internal int ReadSigned(int bits)
    {
        int value = Read(bits);
        return Read() ? -value : value;
    }
}
