using Darkraise.IO.Bits;

namespace Darkraise.Media.Codecs;

/// <summary>What the first bytes of a picture of VP8 or VP9 tell.</summary>
internal static class VpxConfig
{
    /// <summary>Whether decoding can begin with a picture of VP8.</summary>
    internal static bool IsKeyVp8(ReadOnlySpan<byte> frame) => !frame.IsEmpty && (frame[0] & 1) == 0;

    /// <summary>Whether decoding can begin with a picture of VP9.</summary>
    internal static bool IsKeyVp9(ReadOnlySpan<byte> frame) => ReadHeader(frame, out _) is { IsKey: true };

    // The levels of VP9 with the most samples of light in a second, and in a picture.
    private static readonly (byte Level, long Rate, long Size)[] s_levels =
    [
        (10, 829_440, 36_864),
        (11, 2_764_800, 73_728),
        (20, 4_608_000, 122_880),
        (21, 9_216_000, 245_760),
        (30, 20_736_000, 552_960),
        (31, 36_864_000, 983_040),
        (40, 83_558_400, 2_228_224),
        (41, 160_432_128, 2_228_224),
        (50, 311_951_360, 8_912_896),
        (51, 588_251_136, 8_912_896),
        (52, 1_176_502_272, 8_912_896),
        (60, 1_176_502_272, 35_651_584),
        (61, 2_353_004_544, 35_651_584),
        (62, 4_706_009_088, 35_651_584),
    ];

    private static byte LevelOf(long pixels, double rate)
    {
        foreach ((byte level, long most, long size) in s_levels)
        {
            if (pixels <= size && pixels * rate <= most)
                return level;
        }

        return s_levels[^1].Level;
    }

    /// <summary>Makes a <c>VPCodecConfigurationRecord</c> of a picture that decoding can begin with.</summary>
    /// <param name="key">The picture.</param>
    /// <param name="isVp9">Whether it is VP9, else VP8.</param>
    /// <param name="pixels">How many pixels a picture has.</param>
    /// <param name="rate">How many pictures a second has; 0 when that is not known.</param>
    internal static byte[] Create(ReadOnlySpan<byte> key, bool isVp9, long pixels, double rate)
    {
        const int Usual = 30,
            Unknown = 2;
        byte level = LevelOf(pixels, rate > 0 ? rate : Usual);
        if (!isVp9 || ReadHeader(key, out MsbBitReader bits) is not { IsKey: true } header)
            return [0, level, 0x82, Unknown, Unknown, Unknown, 0, 0];
        // Past the code that starts the picture.
        bits.Read(24);
        int depth = 8;
        if (header.Profile >= 2)
            depth = bits.Read(1) == 1 ? 12 : 10;
        const uint Rgb = 7;
        uint space = bits.Read(3);
        int chroma = 1,
            isFull = 1;
        if (space != Rgb)
        {
            isFull = (int)bits.Read(1);
            if ((header.Profile & 1) != 0)
            {
                uint across = bits.Read(1),
                    down = bits.Read(1);
                chroma =
                    across == 0 ? 3
                    : down == 0 ? 2
                    : 1;
            }
        }
        else
        {
            chroma = 3;
        }

        (int primaries, int transfer, int matrix) = space switch
        {
            1 or 3 => (6, 6, 6),
            2 => (1, 1, 1),
            4 => (7, 7, 7),
            5 => (9, depth == 8 ? 1 : 14, 9),
            Rgb => (1, 13, 0),
            _ => (Unknown, Unknown, Unknown),
        };
        return
        [
            (byte)header.Profile,
            level,
            (byte)(depth << 4 | chroma << 1 | isFull),
            (byte)primaries,
            (byte)transfer,
            (byte)matrix,
            0,
            0,
        ];
    }

    /// <summary>What a record tells of the colours, or null when it does not.</summary>
    internal static MediaColor? ColorOf(ReadOnlySpan<byte> data)
    {
        const int Unknown = 2;
        return data.Length < 6 || data[3] == Unknown && data[4] == Unknown && data[5] == Unknown
            ? null
            : MediaColor.Of(data[3], data[4], data[5], (data[2] & 1) != 0);
    }

    /// <summary>
    /// The record with what is known of the colours: the packets of VP9 tell only how they are mixed, and those of VP8 nothing.
    /// </summary>
    internal static byte[] WithColor(ReadOnlySpan<byte> data, MediaColor? color)
    {
        byte[] own = data.ToArray();
        if (color is not null && own.Length >= 6)
        {
            // The mixture and the range stay as the pictures have them.
            const int Unknown = 2;
            own[3] = (byte)color.Primaries;
            own[4] = (byte)color.Transfer;
            if (own[5] == Unknown)
                own[5] = (byte)color.Matrix;
        }

        return own;
    }

    private readonly record struct Header(int Profile, bool IsKey);

    // The uncompressed header up to the colours (VP9 Bitstream & Decoding Process, 6.2).
    private static Header? ReadHeader(ReadOnlySpan<byte> frame, out MsbBitReader bits)
    {
        bits = new MsbBitReader(frame);
        if (frame.IsEmpty || bits.Read(2) != 2)
            return null;
        int profile = (int)(bits.Read(1) | bits.Read(1) << 1);
        if (profile == 3)
            bits.Read(1);
        // A picture that shows an older one again.
        if (bits.Read(1) == 1)
            return new Header(profile, false);
        bool isKey = bits.Read(1) == 0;
        bits.Read(2);
        return new Header(profile, isKey);
    }
}
