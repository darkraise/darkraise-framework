namespace Darkraise.Imaging.Codecs;

// Names a format from its signature when no codec in a registry claimed the bytes, so the caller learns which codec is
// missing rather than that the content is unknown.
internal static class KnownSignatures
{
    internal const int Length = 32;

    private static ReadOnlySpan<byte> Png => [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];

    private static ReadOnlySpan<byte> JxlBox => [0x00, 0x00, 0x00, 0x0C, 0x4A, 0x58, 0x4C, 0x20, 0x0D, 0x0A, 0x87, 0x0A];

    private static ReadOnlySpan<byte> Jbig2 => [0x97, 0x4A, 0x42, 0x32, 0x0D, 0x0A, 0x1A, 0x0A];

    private static ReadOnlySpan<byte> Jp2Box => [0x00, 0x00, 0x00, 0x0C, 0x6A, 0x50, 0x20, 0x20, 0x0D, 0x0A, 0x87, 0x0A];

    internal static string? Match(ReadOnlySpan<byte> header)
    {
        if (header.StartsWith((ReadOnlySpan<byte>)[0xFF, 0xD8, 0xFF]))
            return "jpeg";
        if (
            header.StartsWith("II*\0"u8)
            || header.StartsWith("MM\0*"u8)
            || header.StartsWith("II+\0"u8)
            || header.StartsWith("MM\0+"u8)
        )
            return "tiff";
        if (header.StartsWith("GIF87a"u8) || header.StartsWith("GIF89a"u8))
            return "gif";
        if (header.Length >= 12 && header.StartsWith("RIFF"u8) && header[8..12].SequenceEqual("WEBP"u8))
            return "webp";
        if (header.StartsWith("BM"u8))
            return "bmp";
        if (header.StartsWith(Png))
            return "png";
        if (header.Length >= 12 && header[4..8].SequenceEqual("ftyp"u8))
        {
            ReadOnlySpan<byte> brand = header[8..12];
            if (
                brand.SequenceEqual("heic"u8)
                || brand.SequenceEqual("heix"u8)
                || brand.SequenceEqual("hevc"u8)
                || brand.SequenceEqual("mif1"u8)
            )
                return "heif";
            if (brand.SequenceEqual("avif"u8) || brand.SequenceEqual("avis"u8))
                return "avif";
        }
        if (header.StartsWith((ReadOnlySpan<byte>)[0xFF, 0x0A]) || header.StartsWith(JxlBox))
            return "jxl";
        if (header.StartsWith(Jbig2))
            return "jbig2";
        if (header.StartsWith(Jp2Box) || header.StartsWith((ReadOnlySpan<byte>)[0xFF, 0x4F, 0xFF, 0x51]))
            return "jpeg2000";
        if (header.StartsWith("8BPS"u8))
            return "psd";
        return null;
    }
}
