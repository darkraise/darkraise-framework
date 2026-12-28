using Darkraise.IO;

namespace Darkraise.Audio;

/// <summary>The tag that may stand before the sound of MP3 files, and wrongly of others.</summary>
internal static class Id3v2
{
    /// <summary>How many bytes the tags at the start of a file have; 0 without one.</summary>
    internal static long LengthOf(IByteSource source)
    {
        const int HeadLength = 10,
            MostTags = 16;
        long length = 0;
        Span<byte> head = stackalloc byte[HeadLength];
        for (int i = 0; i < MostTags; i++)
        {
            if (
                source.ReadAt(length, head) < HeadLength
                || !head.StartsWith("ID3"u8)
                || ((head[6] | head[7] | head[8] | head[9]) & 0x80) != 0
            )
                break;
            // A footer repeats the head behind the tag.
            length += HeadLength * ((head[5] & 0x10) != 0 ? 2 : 1) + (head[6] << 21 | head[7] << 14 | head[8] << 7 | head[9]);
        }

        return Math.Min(length, source.Length);
    }
}
