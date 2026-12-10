using System.Buffers.Binary;
using System.Globalization;
using Darkraise.Imaging.Pixels;

namespace Darkraise.Benchmarks;

internal static class Checksum
{
    private const ulong OffsetBasis = 0xcbf29ce484222325;
    private const ulong Prime = 0x100000001b3;

    public static string Of(IReadOnlyList<PixelBuffer> images)
    {
        ArgumentNullException.ThrowIfNull(images);
        ulong hash = OffsetBasis;
        Span<byte> size = stackalloc byte[8];
        for (int i = 0; i < images.Count; i++)
        {
            PixelBuffer image = images[i];
            if (image.Format != PixelFormat.Rgba8)
            {
                throw new InvalidDataException("checksum needs RGBA 8-bit, not " + image.Format);
            }

            BinaryPrimitives.WriteInt32BigEndian(size, image.Width);
            BinaryPrimitives.WriteInt32BigEndian(size[4..], image.Height);
            hash = Mix(hash, size);
            int rowBytes = image.Width * 4;
            for (int y = 0; y < image.Height; y++)
            {
                hash = Mix(hash, image.GetRow(0, y)[..rowBytes]);
            }
        }

        return hash.ToString("x16", CultureInfo.InvariantCulture);
    }

    // The same hash over each block's bytes in order, for a row that compares encoded bytes.
    public static string OfBytes(IReadOnlyList<ReadOnlyMemory<byte>> blocks)
    {
        ArgumentNullException.ThrowIfNull(blocks);
        ulong hash = OffsetBasis;
        for (int i = 0; i < blocks.Count; i++)
        {
            hash = Mix(hash, blocks[i].Span);
        }

        return hash.ToString("x16", CultureInfo.InvariantCulture);
    }

    public static string OfBytes(ReadOnlySpan<byte> bytes) =>
        Mix(OffsetBasis, bytes).ToString("x16", CultureInfo.InvariantCulture);

    private static ulong Mix(ulong hash, ReadOnlySpan<byte> bytes)
    {
        foreach (byte b in bytes)
        {
            hash = unchecked((hash ^ b) * Prime);
        }

        return hash;
    }
}
