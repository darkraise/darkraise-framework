using Darkraise.Imaging.Pixels;
using Darkraise.Imaging.Primitives;

namespace Darkraise.Assets;

/// <summary>What every asset preview has in common.</summary>
public static class AssetPreview
{
    /// <summary>The format of every preview: 8-bit BGRA with premultiplied alpha, as a window draws it.</summary>
    public static PixelFormat Format { get; } = new(ColorModel.Rgb, SampleType.UInt8, AlphaMode.Premultiplied, ChannelOrder.Bgr);

    /// <summary>
    /// <paramref name="region"/> of a preview in <see cref="Format"/>, copied as it is when its longer side is at most
    /// <paramref name="maxDimension"/>, and otherwise averaged down to that size: a sprite's thumbnail cut from its sheet,
    /// for one.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">The region is empty or reaches outside the source.</exception>
    public static PixelBuffer Scale(
        PixelBuffer source,
        RectI region,
        int maxDimension,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxDimension);
        if (region.IsEmpty || region.X < 0 || region.Y < 0 || region.Right > source.Width || region.Bottom > source.Height)
            throw new ArgumentOutOfRangeException(nameof(region), region, "The region must be inside the source and not empty.");

        int longer = Math.Max(region.Width, region.Height);
        int width = region.Width;
        int height = region.Height;
        if (longer > maxDimension)
        {
            width = Math.Max(1, (int)Math.Round((double)region.Width * maxDimension / longer));
            height = Math.Max(1, (int)Math.Round((double)region.Height * maxDimension / longer));
        }

        return Downscale(source, region, width, height, cancellationToken);
    }

    // A box filter: each output pixel is the mean of the source pixels it covers. The colours are premultiplied, so a
    // transparent pixel adds nothing to the mean.
    private static PixelBuffer Downscale(
        PixelBuffer source,
        RectI region,
        int width,
        int height,
        CancellationToken cancellationToken
    )
    {
        PixelBuffer result = PixelBuffer.Allocate(width, height, Format);
        try
        {
            Span<int> sums = stackalloc int[4];
            for (int y = 0; y < height; y++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                (int top, int bottom) = Cover(y, height, region.Height);
                Span<byte> output = result.GetRow(0, y);
                for (int x = 0; x < width; x++)
                {
                    (int left, int right) = Cover(x, width, region.Width);
                    sums.Clear();
                    for (int sourceY = region.Y + top; sourceY < region.Y + bottom; sourceY++)
                    {
                        ReadOnlySpan<byte> row = source.GetRow(0, sourceY)[((region.X + left) * 4)..((region.X + right) * 4)];
                        for (int i = 0; i < row.Length; i++)
                            sums[i & 3] += row[i];
                    }

                    int count = (bottom - top) * (right - left);
                    for (int channel = 0; channel < 4; channel++)
                        output[(x * 4) + channel] = (byte)((sums[channel] + (count / 2)) / count);
                }
            }

            return result;
        }
        catch
        {
            result.Dispose();
            throw;
        }
    }

    private static (int Start, int End) Cover(int index, int count, int sourceCount)
    {
        int start = (int)((long)index * sourceCount / count);
        int end = (int)((((long)index + 1) * sourceCount + count - 1) / count);
        return (start, Math.Min(end, sourceCount));
    }
}
