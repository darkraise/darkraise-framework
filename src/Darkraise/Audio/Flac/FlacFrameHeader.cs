using System.Numerics;

namespace Darkraise.Audio.Flac;

/// <summary>How the channels of a frame are written.</summary>
internal enum FlacStereo
{
    None,
    LeftSide,
    SideRight,
    MiddleSide,
}

/// <summary>What a frame says of itself.</summary>
/// <param name="Length">How many bytes the header has.</param>
/// <param name="Samples">How many samples each channel has.</param>
/// <param name="SampleRate">How many a second; 0 when the file has to say.</param>
/// <param name="Channels">How many channels there are.</param>
/// <param name="Stereo">How the channels are written.</param>
/// <param name="Bits">How many bits a sample has; 0 when the file has to say.</param>
/// <param name="Number">The number of the frame, or of its first sample.</param>
/// <param name="IsSampleNumber">Whether it is that of the sample.</param>
internal readonly record struct FlacFrameHeader(
    int Length,
    int Samples,
    int SampleRate,
    int Channels,
    FlacStereo Stereo,
    int Bits,
    long Number,
    bool IsSampleNumber
)
{
    /// <summary>The most bytes a header has.</summary>
    internal const int MostBytes = 16;

    /// <summary>Whether a header may begin with these two bytes.</summary>
    internal static bool IsSync(byte first, byte second) => first == 0xFF && (second & 0xFE) == 0xF8;

    /// <summary>Reads the header of a frame; null when there is none.</summary>
    internal static FlacFrameHeader? Read(ReadOnlySpan<byte> data)
    {
        if (data.Length < 6 || !IsSync(data[0], data[1]) || (data[3] & 1) != 0)
            return null;
        int channelCode = data[3] >> 4,
            bitsCode = data[3] >> 1 & 7,
            at = 4;
        if (channelCode > 10 || bitsCode == 3)
            return null;

        // The number has the form of a character of UTF-8 with up to 36 bits.
        int more = BitOperations.LeadingZeroCount(~((uint)data[at] << 24));
        long number = data[at++];
        if (more == 1 || more > 7)
            return null;
        if (more > 0)
        {
            number &= 0x7F >> more;
            for (; more > 1; more--)
            {
                if (at == data.Length || (data[at] & 0xC0) != 0x80)
                    return null;
                number = number << 6 | (uint)(data[at++] & 0x3F);
            }
        }

        int? samples = (data[2] >> 4) switch
        {
            0 => null,
            1 => 192,
            <= 5 and var code => 576 << (code - 2),
            6 => Take(data, ref at, 1) + 1,
            7 => Take(data, ref at, 2) + 1,
            var code => 256 << (code - 8),
        };
        int? rate = (data[2] & 15) switch
        {
            0 => 0,
            1 => 88_200,
            2 => 176_400,
            3 => 192_000,
            4 => 8000,
            5 => 16_000,
            6 => 22_050,
            7 => 24_000,
            8 => 32_000,
            9 => 44_100,
            10 => 48_000,
            11 => 96_000,
            12 => Take(data, ref at, 1) * 1000,
            13 => Take(data, ref at, 2),
            14 => Take(data, ref at, 2) * 10,
            _ => null,
        };
        if (samples is not (> 0 and <= ushort.MaxValue + 1) || rate is null || at >= data.Length || Crc8(data[..at]) != data[at])
            return null;
        return new FlacFrameHeader(
            at + 1,
            samples.Value,
            rate.Value,
            channelCode < 8 ? channelCode + 1 : 2,
            channelCode < 8 ? FlacStereo.None : (FlacStereo)(channelCode - 7),
            bitsCode switch
            {
                0 => 0,
                1 => 8,
                2 => 12,
                4 => 16,
                5 => 20,
                6 => 24,
                _ => 32,
            },
            number,
            (data[1] & 1) != 0
        );
    }

    private static int? Take(ReadOnlySpan<byte> data, ref int at, int bytes)
    {
        if (at + bytes > data.Length)
            return null;
        int value = 0;
        for (; bytes > 0; bytes--)
            value = value << 8 | data[at++];
        return value;
    }

    internal static byte Crc8(ReadOnlySpan<byte> data)
    {
        const int Polynomial = 0x07;
        int crc = 0;
        foreach (byte one in data)
        {
            crc ^= one;
            for (int bit = 0; bit < 8; bit++)
                crc = crc << 1 ^ ((crc & 0x80) != 0 ? Polynomial : 0);
        }

        return (byte)crc;
    }
}
