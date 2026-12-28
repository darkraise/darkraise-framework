using Darkraise.IO.Bits;

namespace Darkraise.Media.Codecs;

/// <summary>What an <c>AudioSpecificConfig</c> (ISO/IEC 14496-3, 1.6.2.1) or an ADTS header tells about AAC.</summary>
/// <param name="ObjectType">The kind of AAC: 2 for low complexity, 5 and 29 for high efficiency.</param>
/// <param name="SampleRate">Samples in a second, with what high efficiency adds where it is told.</param>
/// <param name="Channels">The channels; 0 when the data tells them in another way.</param>
/// <param name="Samples">How many samples a packet has at that rate.</param>
internal readonly record struct AacConfig(int ObjectType, int SampleRate, int Channels, int Samples)
{
    internal const int SamplesPerPacket = 1024;

    private const int Escape = 31;
    private const int OtherRate = 15;

    private static readonly int[] s_rates =
    [
        96000,
        88200,
        64000,
        48000,
        44100,
        32000,
        24000,
        22050,
        16000,
        12000,
        11025,
        8000,
        7350,
    ];

    /// <summary>Reads an <c>AudioSpecificConfig</c>; what it does not tell is 0.</summary>
    internal static AacConfig Read(ReadOnlySpan<byte> data)
    {
        var bits = new MsbBitReader(data);
        int kind = ReadKind(ref bits),
            rate = ReadRate(ref bits),
            channels = ToChannels((int)bits.Read(4));
        const int ShortSamples = 960;
        int coreRate = rate,
            core = kind;
        if (kind is 5 or 29)
        {
            rate = ReadRate(ref bits);
            core = ReadKind(ref bits);
        }

        int samples = core is >= 1 and <= 4 && bits.Read(1) == 1 ? ShortSamples : SamplesPerPacket;
        if (coreRate > 0 && rate == 2 * coreRate)
            samples *= 2;
        // Parametric stereo makes two channels of one.
        if (kind == 29)
            channels = 2;
        return bits.OverrunBits > 0 ? default : new AacConfig(kind, rate, channels, samples);
    }

    /// <summary>The kind of AAC that an <c>AudioSpecificConfig</c> tells first.</summary>
    internal static int ObjectTypeOf(ReadOnlySpan<byte> data)
    {
        var bits = new MsbBitReader(data);
        return ReadKind(ref bits);
    }

    /// <summary>Writes the <c>AudioSpecificConfig</c> of what an ADTS header tells.</summary>
    internal static byte[] Write(int objectType, int rateIndex, int channelIndex) =>
        [(byte)(objectType << 3 | rateIndex >> 1), (byte)((rateIndex & 1) << 7 | channelIndex << 3)];

    internal static int RateOf(int index) => index < s_rates.Length ? s_rates[index] : 0;

    internal static int ToChannels(int index) =>
        index switch
        {
            <= 6 => index,
            7 => 8,
            11 => 7,
            12 or 14 => 8,
            13 => 24,
            _ => 0,
        };

    private static int ReadKind(ref MsbBitReader bits)
    {
        int kind = (int)bits.Read(5);
        return kind == Escape ? 32 + (int)bits.Read(6) : kind;
    }

    private static int ReadRate(ref MsbBitReader bits)
    {
        int index = (int)bits.Read(4);
        return index == OtherRate ? (int)bits.Read(24) : RateOf(index);
    }
}

/// <summary>The header of a frame of AAC in a stream (ISO/IEC 13818-7, 6.2).</summary>
/// <param name="HeaderLength">How many bytes it has.</param>
/// <param name="FrameLength">How many bytes it and the frame have.</param>
/// <param name="Config">The <c>AudioSpecificConfig</c> that says the same.</param>
/// <param name="Blocks">How many packets of 1,024 samples the frame has.</param>
internal readonly record struct AdtsHeader(int HeaderLength, int FrameLength, byte[] Config, int Blocks)
{
    internal const int Length = 7;

    internal static AdtsHeader? Read(ReadOnlySpan<byte> data)
    {
        const int CheckLength = 2;
        if (data.Length < Length || data[0] != 0xFF || (data[1] & 0xF6) != 0xF0)
            return null;
        int kind = (data[2] >> 6) + 1,
            rate = data[2] >> 2 & 15,
            channels = (data[2] & 1) << 2 | data[3] >> 6,
            length = (data[3] & 3) << 11 | data[4] << 3 | data[5] >> 5,
            header = Length + ((data[1] & 1) == 0 ? CheckLength : 0);
        return length <= header || AacConfig.RateOf(rate) == 0
            ? null
            : new AdtsHeader(header, length, AacConfig.Write(kind, rate, channels), (data[6] & 3) + 1);
    }

    /// <summary>Writes the header of a packet; null when the configuration is one that no header can tell.</summary>
    internal static byte[]? Write(ReadOnlySpan<byte> config, int packetLength)
    {
        int length = Length + packetLength;
        if (config.Length < 2 || length >= 1 << 13)
            return null;
        int kind = config[0] >> 3,
            rate = (config[0] & 7) << 1 | config[1] >> 7,
            channels = config[1] >> 3 & 15;
        // High efficiency is found by the decoder in what is low complexity to others.
        if (kind is 5 or 29)
            kind = 2;
        if (kind is < 1 or > 4 || AacConfig.RateOf(rate) == 0 || channels > 7)
            return null;
        return
        [
            0xFF,
            0xF1,
            (byte)((kind - 1) << 6 | rate << 2 | channels >> 2),
            (byte)((channels & 3) << 6 | length >> 11),
            (byte)(length >> 3),
            (byte)((length & 7) << 5 | 0x1F),
            0xFC,
        ];
    }
}
