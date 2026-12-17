using Darkraise.Imaging.Pixels;

namespace Darkraise.Imaging.Textures;

/// <summary>Tools for tiling textures. Every method returns a new buffer that the caller disposes.</summary>
public static class Tiling
{
    private const int C = TexturePixels.Channels;

    /// <summary>
    /// Shifts the image by (<paramref name="dx"/>, <paramref name="dy"/>) pixels, wrapping what leaves one edge in at
    /// the opposite one. Offsetting by half the size puts the seams of a tiling texture in the middle, where they show.
    /// The pixels are moved as stored, in any interleaved format.
    /// </summary>
    /// <param name="source">The image.</param>
    /// <param name="dx">The shift to the right, in pixels; negative shifts left.</param>
    /// <param name="dy">The shift down, in pixels; negative shifts up.</param>
    /// <returns>The shifted image, in the source's format.</returns>
    /// <exception cref="NotSupportedException">The source's format is planar.</exception>
    public static PixelBuffer Offset(PixelBuffer source, int dx, int dy)
    {
        ArgumentNullException.ThrowIfNull(source);
        PixelFormat format = source.Format;
        if (format.PlaneCount != 1)
            throw new NotSupportedException($"Offset takes an interleaved format, not {format}.");
        int width = source.Width;
        int height = source.Height;
        int pixelBytes = format.BytesPerPixel(0);
        int shift = TexturePixels.Wrap(dx, width) * pixelBytes;
        int down = TexturePixels.Wrap(dy, height);
        PixelBuffer result = PixelBuffer.Allocate(width, height, format);
        for (int y = 0; y < height; y++)
        {
            ReadOnlySpan<byte> from = source.GetRow(0, y);
            Span<byte> to = result.GetRow(0, (y + down) % height);
            from[..(from.Length - shift)].CopyTo(to[shift..]);
            from[(from.Length - shift)..].CopyTo(to);
        }
        TexturePixels.CopyTags(source, result);
        return result;
    }

    /// <summary>
    /// Makes the image tile without a visible seam: within <paramref name="blendWidth"/> pixels of each edge the image
    /// is cross-faded with its mirror image from the opposite edge, so that opposite edges meet at the same colour. The
    /// middle of the image is untouched.
    /// </summary>
    /// <param name="source">The image, in any interleaved gray or RGB format.</param>
    /// <param name="blendWidth">The width of the fade at each edge, in pixels; clamped to half the image.</param>
    /// <param name="cancellationToken">Cancels the work.</param>
    /// <returns>The seamless image, in the source's format.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="blendWidth"/> is below 1.</exception>
    public static PixelBuffer MakeSeamless(PixelBuffer source, int blendWidth, CancellationToken cancellationToken = default)
    {
        TexturePixels.CheckReadable(source, nameof(source));
        ArgumentOutOfRangeException.ThrowIfLessThan(blendWidth, 1);
        int width = source.Width;
        int height = source.Height;
        float[] pixels = TexturePixels.ReadAll(source, cancellationToken);

        int across = Math.Min(blendWidth, width / 2);
        if (across > 0)
        {
            TexturePixels.Rows(
                width,
                height,
                y =>
                {
                    Span<float> row = pixels.AsSpan(y * width * C, width * C);
                    for (int x = 0; x < across; x++)
                    {
                        // 0.5 at the edge, 0 where the band ends: both edges become the mean of the two.
                        float weight = 0.5f * TexturePixels.SmoothStep(1f - (x / (float)across));
                        int left = x * C;
                        int right = (width - 1 - x) * C;
                        for (int c = 0; c < C; c++)
                        {
                            float a = row[left + c];
                            float b = row[right + c];
                            row[left + c] = a + ((b - a) * weight);
                            row[right + c] = b + ((a - b) * weight);
                        }
                    }
                },
                cancellationToken
            );
        }

        int along = Math.Min(blendWidth, height / 2);
        int rowLength = width * C;
        for (int y = 0; y < along; y++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            float weight = 0.5f * TexturePixels.SmoothStep(1f - (y / (float)along));
            Span<float> top = pixels.AsSpan(y * rowLength, rowLength);
            Span<float> bottom = pixels.AsSpan((height - 1 - y) * rowLength, rowLength);
            for (int i = 0; i < rowLength; i++)
            {
                float a = top[i];
                float b = bottom[i];
                top[i] = a + ((b - a) * weight);
                bottom[i] = b + ((a - b) * weight);
            }
        }
        return TexturePixels.WriteAll(
            pixels,
            width,
            height,
            TexturePixels.OutputFormat(source.Format),
            source,
            cancellationToken
        );
    }
}
