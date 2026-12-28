using Darkraise.IO.Bits;

namespace Darkraise.Media.Codecs;

/// <summary>What the first bytes of a picture of VP8 or VP9 tell.</summary>
internal static class VpxConfig
{
    /// <summary>Whether decoding can begin with a picture of VP8.</summary>
    internal static bool IsKeyVp8(ReadOnlySpan<byte> frame) => !frame.IsEmpty && (frame[0] & 1) == 0;

    /// <summary>Whether decoding can begin with a picture of VP9.</summary>
    internal static bool IsKeyVp9(ReadOnlySpan<byte> frame) => ReadHeader(frame, out _) is { IsKey: true };

    /// <summary>Makes a <c>VPCodecConfigurationRecord</c> of a picture that decoding can begin with.</summary>
    internal static byte[] Create(ReadOnlySpan<byte> key, bool isVp9)
    {
        const int Level = 10,
            Unknown = 2;
        if (!isVp9 || ReadHeader(key, out MsbBitReader bits) is not { IsKey: true } header)
            return [0, Level, 0x82, Unknown, Unknown, Unknown, 0, 0];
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
            Level,
            (byte)(depth << 4 | chroma << 1 | isFull),
            (byte)primaries,
            (byte)transfer,
            (byte)matrix,
            0,
            0,
        ];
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
