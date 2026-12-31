namespace Darkraise.Media.Codecs;

/// <summary>The start of a frame of MPEG audio, layers I to III (ISO/IEC 11172-3 and 13818-3).</summary>
/// <param name="Length">How many bytes the frame has.</param>
/// <param name="SampleRate">Samples in a second.</param>
/// <param name="Channels">The channels.</param>
/// <param name="Samples">How many samples the frame has.</param>
/// <param name="Layer">1, 2 or 3.</param>
/// <param name="IsLow">Whether it is of MPEG-2 or 2.5, which have fewer samples a second.</param>
internal readonly record struct MpegAudioHeader(int Length, int SampleRate, int Channels, int Samples, int Layer, bool IsLow)
{
    internal const int HeaderLength = 4;

    private static readonly int[] s_rates = [44100, 48000, 32000];

    // For each layer of MPEG-1, then for layer I and the others of MPEG-2.
    private static readonly int[][] s_kilobits =
    [
        [0, 32, 64, 96, 128, 160, 192, 224, 256, 288, 320, 352, 384, 416, 448],
        [0, 32, 48, 56, 64, 80, 96, 112, 128, 160, 192, 224, 256, 320, 384],
        [0, 32, 40, 48, 56, 64, 80, 96, 112, 128, 160, 192, 224, 256, 320],
        [0, 32, 48, 56, 64, 80, 96, 112, 128, 144, 160, 176, 192, 224, 256],
        [0, 8, 16, 24, 32, 40, 48, 56, 64, 80, 96, 112, 128, 144, 160],
    ];

    internal static MpegAudioHeader? Read(ReadOnlySpan<byte> data)
    {
        if (data.Length < HeaderLength || data[0] != 0xFF || (data[1] & 0xE0) != 0xE0)
            return null;
        int version = data[1] >> 3 & 3,
            layer = 4 - (data[1] >> 1 & 3),
            bitRate = data[2] >> 4,
            rate = data[2] >> 2 & 3,
            padding = data[2] >> 1 & 1;
        if (version == 1 || layer == 4 || bitRate is 0 or 15 || rate == 3)
            return null;
        bool isLow = version != 3;
        int bits =
                s_kilobits[
                    !isLow ? layer - 1
                    : layer == 1 ? 3
                    : 4
                ][bitRate] * 1000,
            samples = layer switch
            {
                1 => 384,
                3 when isLow => 576,
                _ => 1152,
            },
            frequency =
                s_rates[rate]
                >> version switch
                {
                    3 => 0,
                    2 => 1,
                    _ => 2,
                };
        int length = layer == 1 ? (12 * bits / frequency + padding) * 4 : samples / 8 * bits / frequency + padding;
        return new MpegAudioHeader(length, frequency, data[3] >> 6 == 3 ? 1 : 2, samples, layer, isLow);
    }
}
