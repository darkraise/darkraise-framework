using System.Buffers.Binary;
using Darkraise.Imaging;
using Darkraise.IO;
using Darkraise.Media;

namespace Darkraise.Audio.Flac;

/// <summary>What a file says of its sound before the first frame.</summary>
/// <param name="LeastBlock">The fewest samples a frame has, but for the last.</param>
/// <param name="MostBlock">The most samples a frame has.</param>
/// <param name="MostBytes">The most bytes a frame has; 0 when it is not told.</param>
/// <param name="SampleRate">How many samples a second.</param>
/// <param name="Channels">How many channels.</param>
/// <param name="Bits">How many bits a sample has.</param>
/// <param name="Samples">How many samples there are; 0 when it is not told.</param>
internal sealed record FlacStreamInfo(
    int LeastBlock,
    int MostBlock,
    int MostBytes,
    int SampleRate,
    int Channels,
    int Bits,
    long Samples
)
{
    internal const int Length = 34;

    /// <summary>Reads the block; null when it cannot be one.</summary>
    internal static FlacStreamInfo? Read(ReadOnlySpan<byte> data)
    {
        if (data.Length < Length)
            return null;
        ulong packed = BinaryPrimitives.ReadUInt64BigEndian(data[10..]);
        var info = new FlacStreamInfo(
            BinaryPrimitives.ReadUInt16BigEndian(data),
            BinaryPrimitives.ReadUInt16BigEndian(data[2..]),
            (int)(BinaryPrimitives.ReadUInt32BigEndian(data[6..]) & 0xFFFFFF),
            (int)(packed >> 44),
            (int)(packed >> 41 & 7) + 1,
            (int)(packed >> 36 & 31) + 1,
            (long)(packed & 0xF_FFFF_FFFF)
        );
        return info.SampleRate == 0 || info.Bits < 4 ? null : info;
    }

    /// <summary>Walks the metadata of a file.</summary>
    /// <param name="source">The file.</param>
    /// <param name="start">Where the frames begin.</param>
    /// <returns>What it says of its sound; null when it does not.</returns>
    internal static FlacStreamInfo? Find(IByteSource source, out long start)
    {
        const int HeadLength = 4,
            MostBlocks = 1 << 16;
        Span<byte> data = stackalloc byte[Length];
        start = Id3v2.LengthOf(source);
        if (source.ReadAt(start, data[..HeadLength]) < HeadLength || !data[..HeadLength].SequenceEqual("fLaC"u8))
            return null;
        start += HeadLength;
        FlacStreamInfo? info = null;
        for (int i = 0; i < MostBlocks; i++)
        {
            // Where the lengths of blocks are wrong, a frame may be met first.
            if (
                source.ReadAt(start, data[..HeadLength]) < HeadLength
                || data[0] == 0xFF
                || start + HeadLength + (BinaryPrimitives.ReadInt32BigEndian(data) & 0xFFFFFF) is var end && end > source.Length
            )
                return info;
            bool isLast = data[0] >= 0x80;
            if ((data[0] & 0x7F) == 0 && info is null)
                info = Read(data[..source.ReadAt(start + HeadLength, data)]);
            start = end;
            if (isLast)
                return info;
        }

        throw new MalformedFileException("The FLAC file is damaged: its metadata does not end.");
    }
}
