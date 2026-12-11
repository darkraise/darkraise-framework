using System.Buffers.Binary;
using Darkraise.Imaging.Codecs;

namespace Darkraise.Imaging.Metadata.Containers;

/// <summary>Names the metadata container a file's first bytes announce.</summary>
internal static class ContainerSniffer
{
    /// <summary>The bytes <see cref="Identify"/> reads at most: an <c>ftyp</c> box with several compatible brands.</summary>
    internal const int HeaderLength = 64;

    /// <summary>
    /// The container id (<c>jpeg</c>, <c>png</c>, <c>webp</c>, <c>gif</c>, <c>tiff</c>, <c>heif</c>, <c>avif</c>,
    /// <c>jxl</c>, <c>cr3</c>, <c>raf</c>), or <see langword="null"/> for any other file.
    /// </summary>
    internal static string? Identify(ReadOnlySpan<byte> header)
    {
        if (header.Length >= 12 && header[4..8].SequenceEqual("ftyp"u8))
            return FromBrands(header);
        string? known = KnownSignatures.Match(header);
        if (known is "jpeg" or "png" or "webp" or "gif" or "tiff" or "jxl")
            return known;
        if (
            header.StartsWith("IIRO"u8)
            || header.StartsWith("IIRS"u8)
            || header.StartsWith("MMOR"u8)
            || header.StartsWith("IIU\0"u8)
        )
            return "tiff";
        if (header.StartsWith("FUJIFILMCCD-RAW"u8))
            return "raf";
        return null;
    }

    // The major brand and every compatible brand the box (or the header, when shorter) holds; avif wins over heif.
    private static string? FromBrands(ReadOnlySpan<byte> header)
    {
        uint size = BinaryPrimitives.ReadUInt32BigEndian(header);
        int end = size >= 16 && size < header.Length ? (int)size : header.Length;
        bool heif = false,
            cr3 = false;
        for (int at = 8; at + 4 <= end; at += at == 8 ? 8 : 4)
        {
            ReadOnlySpan<byte> brand = header.Slice(at, 4);
            if (brand.SequenceEqual("avif"u8) || brand.SequenceEqual("avis"u8))
                return "avif";
            heif |= IsHeifBrand(brand);
            cr3 |= brand.SequenceEqual("crx "u8);
        }
        return heif ? "heif"
            : cr3 ? "cr3"
            : null;
    }

    private static bool IsHeifBrand(ReadOnlySpan<byte> brand) =>
        brand.SequenceEqual("heic"u8)
        || brand.SequenceEqual("heix"u8)
        || brand.SequenceEqual("hevc"u8)
        || brand.SequenceEqual("heim"u8)
        || brand.SequenceEqual("heis"u8)
        || brand.SequenceEqual("hevs"u8)
        || brand.SequenceEqual("msf1"u8)
        || brand.SequenceEqual("mif1"u8);
}
