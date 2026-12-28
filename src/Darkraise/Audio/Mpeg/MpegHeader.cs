namespace Darkraise.Audio.Mpeg;

/// <summary>The four bytes before each frame of MPEG audio.</summary>
/// <param name="Version">3 for MPEG-1, 2 for MPEG-2, 0 for the lower sample rates that are called 2.5.</param>
/// <param name="Layer">1 to 3.</param>
/// <param name="BitRate">In bits a second; 0 when the frame does not say, and its length neither.</param>
/// <param name="RateIndex">The place of the sample rate in the table of its version.</param>
/// <param name="Mode">0 stereo, 1 joint stereo, 2 two channels, 3 one channel.</param>
/// <param name="ModeExtension">What is joined.</param>
/// <param name="IsPadded">Whether the frame is a little longer.</param>
/// <param name="HasChecksum">Whether a checksum follows.</param>
internal readonly record struct MpegHeader(
    int Version,
    int Layer,
    int BitRate,
    int RateIndex,
    int Mode,
    int ModeExtension,
    bool IsPadded,
    bool HasChecksum
)
{
    internal const int Size = 4;

    private static ReadOnlySpan<short> BitRates =>
        [
            0,
            32,
            64,
            96,
            128,
            160,
            192,
            224,
            256,
            288,
            320,
            352,
            384,
            416,
            448,
            0,
            32,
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
            0,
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
            0,
            32,
            48,
            56,
            64,
            80,
            96,
            112,
            128,
            144,
            160,
            176,
            192,
            224,
            256,
            0,
            8,
            16,
            24,
            32,
            40,
            48,
            56,
            64,
            80,
            96,
            112,
            128,
            144,
            160,
        ];

    internal bool IsFirstVersion => Version == 3;

    internal bool IsMono => Mode == 3;

    /// <summary>Whether the channels may be their middle and what differs.</summary>
    internal bool HasMiddle => Mode == 1 && (ModeExtension & 2) != 0;

    /// <summary>Whether one channel may stand for both, with the place it is heard from.</summary>
    internal bool HasPlaces => Mode == 1 && (ModeExtension & 1) != 0;

    internal int Channels => IsMono ? 1 : 2;

    internal int SampleRate =>
        RateIndex switch
        {
            0 => 44_100,
            1 => 48_000,
            _ => 32_000,
        }
        >> Version switch
        {
            3 => 0,
            2 => 1,
            _ => 2,
        };

    /// <summary>How many samples each channel has.</summary>
    internal int Samples =>
        Layer == 1 ? 384
        : Layer == 3 && !IsFirstVersion ? 576
        : 1152;

    /// <summary>How many bytes are filled up.</summary>
    internal int Padding =>
        !IsPadded ? 0
        : Layer == 1 ? 4
        : 1;

    /// <summary>The bytes of the frame with its header; 0 when it does not say.</summary>
    internal int Length
    {
        get
        {
            if (BitRate == 0)
                return 0;
            int length = Samples / 8 * BitRate / SampleRate;
            return (Layer == 1 ? length & ~3 : length) + Padding;
        }
    }

    /// <summary>Whether both may be of one sound.</summary>
    internal bool IsLike(MpegHeader other) =>
        (Version, Layer, RateIndex, BitRate == 0) == (other.Version, other.Layer, other.RateIndex, other.BitRate == 0);

    /// <summary>Reads a header; null when there is none.</summary>
    internal static MpegHeader? Read(ReadOnlySpan<byte> bytes)
    {
        const int Rates = 15;
        if (bytes.Length < Size || bytes[0] != 0xFF || (bytes[1] & 0xE0) != 0xE0)
            return null;
        int version = bytes[1] >> 3 & 3,
            layer = 4 - (bytes[1] >> 1 & 3),
            rate = bytes[2] >> 4,
            index = bytes[2] >> 2 & 3;
        if (version == 1 || layer == 4 || rate == Rates || index == 3)
            return null;
        int row =
            version == 3 ? layer - 1
            : layer == 1 ? 3
            : 4;
        return new MpegHeader(
            version,
            layer,
            BitRates[row * Rates + rate] * 1000,
            index,
            bytes[3] >> 6,
            bytes[3] >> 4 & 3,
            (bytes[2] & 2) != 0,
            (bytes[1] & 1) == 0
        );
    }
}
