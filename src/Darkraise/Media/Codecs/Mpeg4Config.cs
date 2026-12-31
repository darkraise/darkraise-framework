using Darkraise.IO.Bits;

namespace Darkraise.Media.Codecs;

/// <summary>What stands before the pictures of MPEG-4 Visual (ISO/IEC 14496-2, 6.2.3).</summary>
internal static class Mpeg4Config
{
    /// <summary>The size of the pictures; zeros when it is not told.</summary>
    internal static (int Width, int Height) SizeOf(ReadOnlySpan<byte> data)
    {
        const int FirstLayer = 0x20,
            LastLayer = 0x2F,
            OwnRatio = 15;
        int at = 0;
        while (true)
        {
            int next = data[at..].IndexOf((ReadOnlySpan<byte>)[0, 0, 1]);
            if (next < 0 || at + next + 4 > data.Length)
                return default;
            at += next + 4;
            if (data[at - 1] is >= FirstLayer and <= LastLayer)
                break;
        }

        var bits = new MsbBitReader(data[at..]);
        bits.Read(9);
        uint version = 1;
        if (bits.Read(1) == 1)
        {
            version = bits.Read(4);
            bits.Read(3);
        }

        if (bits.Read(4) == OwnRatio)
            bits.Read(16);
        if (bits.Read(1) == 1)
        {
            bits.Read(3);
            if (bits.Read(1) == 1)
            {
                for (int i = 0; i < 79; i++)
                    bits.Read(1);
            }
        }

        uint shape = bits.Read(2);
        if (shape == 3 && version != 1)
            bits.Read(4);
        bits.Read(1);
        int units = (int)bits.Read(16);
        bits.Read(1);
        if (bits.Read(1) == 1)
            bits.Read(Math.Max(System.Numerics.BitOperations.Log2((uint)Math.Max(units - 1, 1)) + 1, 1));
        if (shape != 0)
            return default;
        bits.Read(1);
        int width = (int)bits.Read(13);
        bits.Read(1);
        int height = (int)bits.Read(13);
        return bits.OverrunBits > 0 ? default : (width, height);
    }
}
