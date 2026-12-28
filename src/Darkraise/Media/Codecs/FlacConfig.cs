using System.Buffers.Binary;

namespace Darkraise.Media.Codecs;

/// <summary>The data of FLAC before its first frame: <c>fLaC</c> and the metadata blocks.</summary>
internal static class FlacConfig
{
    internal const int StreamInfoLength = 34;

    private const int Before = 8;

    /// <summary>The block that tells about the stream; empty when there is none.</summary>
    internal static ReadOnlySpan<byte> StreamInfoOf(ReadOnlySpan<byte> data) =>
        data.Length >= Before + StreamInfoLength && data.StartsWith("fLaC"u8) && (data[4] & 0x7F) == 0
            ? data.Slice(Before, StreamInfoLength)
            : [];

    /// <summary>Makes the data of the metadata blocks alone, of which the last has to say so.</summary>
    internal static byte[] Create(ReadOnlySpan<byte> blocks) => [.. "fLaC"u8, .. blocks];

    /// <summary>Makes the data of the block that tells about the stream.</summary>
    internal static byte[] FromStreamInfo(ReadOnlySpan<byte> info) => [.. "fLaC"u8, 0x80, 0, 0, StreamInfoLength, .. info];

    internal static (int SampleRate, int Channels, int Bits) Describe(ReadOnlySpan<byte> data)
    {
        ReadOnlySpan<byte> info = StreamInfoOf(data);
        if (info.IsEmpty)
            return default;
        uint packed = BinaryPrimitives.ReadUInt32BigEndian(info[10..]);
        return ((int)(packed >> 12), (int)(packed >> 9 & 7) + 1, (int)(packed >> 4 & 31) + 1);
    }

    /// <summary>How many samples a frame has, by its header; 0 when it is damaged.</summary>
    internal static int SamplesOf(ReadOnlySpan<byte> frame)
    {
        if (frame.Length < 6 || frame[0] != 0xFF || (frame[1] & 0xFC) != 0xF8)
            return 0;
        int code = frame[2] >> 4;
        if (code is not (6 or 7))
            return code switch
            {
                0 => 0,
                1 => 192,
                <= 5 => 576 << (code - 2),
                _ => 256 << (code - 8),
            };
        // The number of the frame stands between, in as many bytes as UTF-8 has.
        int at = 4 + (frame[4] < 0x80 ? 1 : int.LeadingZeroCount(~(frame[4] << 24)));
        if (at + code - 5 > frame.Length)
            return 0;
        return code == 6 ? frame[at] + 1 : (frame[at] << 8 | frame[at + 1]) + 1;
    }
}
