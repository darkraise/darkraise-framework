using System.Buffers.Binary;

namespace Darkraise.Media.Codecs;

/// <summary>What the headers of Vorbis tell of the length of its packets (Vorbis I, 4.2 and 4.3).</summary>
internal sealed class VorbisConfig
{
    private const int IdentificationLength = 30;

    private readonly bool[] _isLong;
    private readonly int[] _sizes;
    private int _previous;

    private VorbisConfig(int sampleRate, int channels, int[] sizes, bool[] isLong) =>
        (SampleRate, Channels, _sizes, _isLong) = (sampleRate, channels, sizes, isLong);

    internal int SampleRate { get; }

    internal int Channels { get; }

    /// <summary>Reads the headers in the form of <see cref="MediaCodecs.Vorbis"/>; null when they are damaged.</summary>
    internal static VorbisConfig? Read(ReadOnlyMemory<byte> data)
    {
        if (PacketLacing.Split(data) is not { Length: 3 } headers)
            return null;
        ReadOnlySpan<byte> first = headers[0].Span;
        if (first.Length < IdentificationLength || !first.StartsWith("\u0001vorbis"u8))
            return null;
        int rate = BinaryPrimitives.ReadInt32LittleEndian(first[12..]);
        if (rate <= 0 || first[11] == 0 || ReadModes(headers[2].Span) is not { } modes)
            return null;
        return new VorbisConfig(rate, first[11], [1 << (first[28] & 15), 1 << (first[28] >> 4)], modes);
    }

    /// <summary>Forgets the packet before, of which a part is heard with the next.</summary>
    internal void Reset() => _previous = 0;

    /// <summary>How many samples can be heard once a packet is decoded; 0 for the first.</summary>
    internal int SamplesOf(ReadOnlySpan<byte> packet)
    {
        if (packet.IsEmpty || (packet[0] & 1) != 0)
            return 0;
        int bits = _isLong.Length > 1 ? System.Numerics.BitOperations.Log2((uint)_isLong.Length - 1) + 1 : 0,
            mode = packet[0] >> 1 & ((1 << bits) - 1);
        if (mode >= _isLong.Length)
            return 0;
        int size = _sizes[_isLong[mode] ? 1 : 0],
            samples = _previous == 0 ? 0 : (_previous + size) / 4;
        _previous = size;
        return samples;
    }

    // The modes are the last thing in the third header, and nothing else of it is needed, so they are read from the end: of each
    // 41 bits 32 are 0. The longest list wins whose number stands before it.
    private static bool[]? ReadModes(ReadOnlySpan<byte> setup)
    {
        const int ModeBits = 41,
            CountBits = 6,
            Most = 64;
        if (!setup.StartsWith("\u0005vorbis"u8))
            return null;
        int end = setup.Length * 8 - 1;
        while (end > 0 && Bits(setup, end, 1) == 0)
            end--;
        int found = 0;
        for (int count = 1; count <= Most && end - count * ModeBits - CountBits > 0; count++)
        {
            int at = end - count * ModeBits;
            if (Bits(setup, at + 1, 16) != 0 || Bits(setup, at + 17, 16) != 0 || Bits(setup, at + 33, 8) >= Most)
                break;
            if (Bits(setup, at - CountBits, CountBits) + 1 == count)
                found = count;
        }

        if (found == 0)
            return null;
        var modes = new bool[found];
        for (int i = 0; i < found; i++)
            modes[i] = Bits(setup, end - (found - i) * ModeBits, 1) == 1;
        return modes;
    }

    // The first bit of a byte is its least.
    private static int Bits(ReadOnlySpan<byte> data, int at, int count)
    {
        int value = 0;
        for (int i = 0; i < count; i++)
            value |= (data[(at + i) >> 3] >> ((at + i) & 7) & 1) << i;
        return value;
    }
}
