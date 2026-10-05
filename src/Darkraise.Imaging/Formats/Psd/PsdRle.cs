using Darkraise.Imaging;

namespace Darkraise.Imaging.Formats.Psd;

/// <summary>
/// PackBits, the run-length scheme PSD calls compression method 1 (doc 10 §PSD import). A control byte
/// in [0,127] introduces that many plus one literal bytes; one in [129,255] repeats the next byte
/// 257 minus its value times; 128 is a no-op.
/// </summary>
internal static class PsdRle
{
    /// <summary>
    /// Expands one scanline, which must fill <paramref name="destination"/> exactly from within
    /// <paramref name="source"/>. The caller slices <paramref name="source"/> to the length the file's
    /// own scanline table declared, so a count that lies short cannot be quietly made up from the next
    /// scanline's bytes — it fails here instead.
    /// </summary>
    public static void DecodeScanline(ReadOnlySpan<byte> source, Span<byte> destination)
    {
        int src = 0;
        int dst = 0;
        while (dst < destination.Length)
        {
            if (src >= source.Length)
            {
                throw new MalformedFileException(
                    $"PSD scanline ran out after {dst} of {destination.Length} bytes."
                );
            }

            byte control = source[src++];
            if (control < 128)
            {
                int count = control + 1;
                if (src + count > source.Length || dst + count > destination.Length)
                {
                    throw new MalformedFileException(
                        $"PSD literal run of {count} overruns the scanline."
                    );
                }
                source.Slice(src, count).CopyTo(destination.Slice(dst, count));
                src += count;
                dst += count;
            }
            else if (control > 128)
            {
                int count = 257 - control;
                if (src >= source.Length || dst + count > destination.Length)
                {
                    throw new MalformedFileException(
                        $"PSD repeat run of {count} overruns the scanline."
                    );
                }
                destination.Slice(dst, count).Fill(source[src++]);
                dst += count;
            }
        }
    }
}
