using Darkraise.IO.Bits;

namespace Darkraise.Media.Codecs;

/// <summary>The start of a frame of Dolby Digital or Dolby Digital Plus (ETSI TS 102 366).</summary>
/// <param name="IsPlus">Whether it is Dolby Digital Plus.</param>
/// <param name="Length">How many bytes the frame has.</param>
/// <param name="SampleRate">Samples in a second.</param>
/// <param name="Channels">The channels.</param>
/// <param name="Samples">How many samples the frame has.</param>
/// <param name="IsDependent">Whether it adds channels to the frame before.</param>
/// <param name="Box">What an MP4 file tells about it, without the number of bits a second.</param>
/// <param name="Places">Which channels a frame adds, as an MP4 file tells it.</param>
internal readonly record struct Ac3Header(
    bool IsPlus,
    int Length,
    int SampleRate,
    int Channels,
    int Samples,
    bool IsDependent,
    Ac3Box Box,
    int Places = 0
)
{
    internal const int MinLength = 8;

    private static readonly int[] s_rates = [48000, 44100, 32000];
    private static readonly int[] s_channels = [2, 1, 2, 3, 3, 4, 4, 5];
    private static readonly int[] s_kilobits =
    [
        32,
        40,
        48,
        56,
        64,
        80,
        96,
        112,
        128,
        160,
        192,
        224,
        256,
        320,
        384,
        448,
        512,
        576,
        640,
    ];

    /// <summary>What an MP4 file tells about a stream, by its first packet; null when that is none.</summary>
    internal static byte[]? Describe(ReadOnlySpan<byte> packet, bool isPlus)
    {
        if (Read(packet) is not { } first)
            return null;
        Ac3Box box = first.Box;
        while (packet.Length > first.Length && Read(packet = packet[first.Length..]) is { IsDependent: true } next)
        {
            box = box with { Added = box.Added + 1, Places = box.Places | next.Places };
            first = next;
        }

        return box.ToBytes(isPlus);
    }

    // The channels that a frame adds (E.1.2.2), whose bits an MP4 file has in the other order.
    private static int ReadPlaces(ref MsbBitReader bits, int mode)
    {
        const int FirstPair = 10,
            Pairs = 8,
            SecondBass = 1;
        for (int i = mode == 0 ? 2 : 1; i > 0; i--)
        {
            bits.Read(i == 1 && mode == 0 ? 5 : 10);
            if (bits.Read(1) == 1)
                bits.Read(8);
        }

        if (bits.Read(1) == 0)
            return 0;
        uint map = bits.Read(16);
        int places = (map >> SecondBass & 1) != 0 ? 1 << Pairs : 0;
        for (int i = 0; i < Pairs; i++)
            places |= (int)(map >> (FirstPair - i) & 1) << i;
        return places;
    }

    internal static Ac3Header? Read(ReadOnlySpan<byte> data)
    {
        const int OldestPlus = 11,
            NewestPlus = 16,
            NewestPlain = 10,
            FrameSamples = 1536,
            BlockSamples = 256;
        if (data.Length < MinLength || data[0] != 0x0B || data[1] != 0x77)
            return null;
        int version = data[5] >> 3;
        var bits = new MsbBitReader(data[2..]);
        if (version is >= OldestPlus and <= NewestPlus)
        {
            int kind = (int)bits.Read(2);
            bits.Read(3);
            int length = ((int)bits.Read(11) + 1) * 2,
                rate = (int)bits.Read(2),
                blocks = (int)bits.Read(2),
                mode = (int)bits.Read(3),
                low = (int)bits.Read(1);
            if (rate == 3 && blocks == 3)
                return null;
            int places = kind == 1 ? ReadPlaces(ref bits, mode) : 0;
            return new Ac3Header(
                true,
                length,
                rate == 3 ? s_rates[blocks] / 2 : s_rates[rate],
                s_channels[mode] + low,
                rate == 3 || blocks == 3 ? FrameSamples : (blocks + 1) * BlockSamples,
                kind == 1,
                new Ac3Box(rate, version, 0, mode, low, 0),
                places
            );
        }

        if (version > NewestPlain)
            return null;
        bits.Read(16);
        int frequency = (int)bits.Read(2),
            size = (int)bits.Read(6);
        bits.Read(5);
        int service = (int)bits.Read(3),
            channels = (int)bits.Read(3);
        if (frequency == 3 || size / 2 >= s_kilobits.Length)
            return null;
        if ((channels & 1) != 0 && channels != 1)
            bits.Read(2);
        if ((channels & 4) != 0)
            bits.Read(2);
        if (channels == 2)
            bits.Read(2);
        int bass = (int)bits.Read(1),
            kilobits = s_kilobits[size / 2],
            words = frequency switch
            {
                0 => kilobits * 2,
                1 => kilobits * 96000 / 44100 + (size & 1),
                _ => kilobits * 3,
            };
        // The versions 9 and 10 have a half and a quarter of the samples a second.
        int slower = Math.Max(version - 8, 0);
        return new Ac3Header(
            false,
            words * 2,
            s_rates[frequency] >> slower,
            s_channels[channels] + bass,
            FrameSamples,
            false,
            new Ac3Box(frequency, version, service, channels, bass, size / 2)
        );
    }
}

/// <summary>The numbers that the boxes <c>dac3</c> and <c>dec3</c> have of a frame.</summary>
internal readonly record struct Ac3Box(
    int Rate,
    int Version,
    int Service,
    int Mode,
    int Bass,
    int BitRate,
    int Added = 0,
    int Places = 0
)
{
    /// <summary>What is likely for a track of which nothing is known but its rate and its channels.</summary>
    internal static Ac3Box Guess(MediaTrack track)
    {
        const int Version = 8,
            PlusVersion = 16,
            Usual = 14;
        int rate = track.SampleRate switch
            {
                44100 => 1,
                32000 => 2,
                _ => 0,
            },
            mode = track.Channels switch
            {
                1 => 1,
                2 => 2,
                3 => 3,
                4 => 6,
                _ => 7,
            };
        return new Ac3Box(
            rate,
            track.Codec == MediaCodecs.Eac3 ? PlusVersion : Version,
            0,
            mode,
            track.Channels > 5 ? 1 : 0,
            Usual
        );
    }

    /// <summary>The content of the box.</summary>
    /// <param name="isPlus">Whether it is that of Dolby Digital Plus.</param>
    internal byte[] ToBytes(bool isPlus)
    {
        const int MostKilobits = 640;
        if (!isPlus)
        {
            int all = Rate << 22 | Version << 17 | Service << 14 | Mode << 11 | Bass << 10 | BitRate << 5;
            return [(byte)(all >> 16), (byte)(all >> 8), (byte)all];
        }

        int head = MostKilobits << 3,
            part = Rate << 22 | Version << 17 | Service << 12 | Mode << 9 | Bass << 8;
        if (Added == 0)
            return [(byte)(head >> 8), (byte)head, (byte)(part >> 16), (byte)(part >> 8), (byte)part];
        part |= Math.Min(Added, 15) << 1 | Places >> 8;
        return [(byte)(head >> 8), (byte)head, (byte)(part >> 16), (byte)(part >> 8), (byte)part, (byte)Places];
    }
}
