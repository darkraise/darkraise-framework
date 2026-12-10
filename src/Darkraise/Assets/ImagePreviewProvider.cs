using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Pixels;
using Darkraise.Imaging.Svg;
using Darkraise.IO;

namespace Darkraise.Assets;

/// <summary>Previews the raster images a <see cref="CodecRegistry"/> decodes; SVG files are <see cref="SvgPreviewProvider"/>'s.</summary>
/// <param name="codecs">The codecs to decode with.</param>
/// <param name="limits">The sizes a preview refuses to decode; <see cref="DefaultLimits"/> when null.</param>
public sealed class ImagePreviewProvider(CodecRegistry codecs, DecodeLimits? limits = null) : IAssetPreviewProvider
{
    private readonly CodecRegistry _codecs = codecs ?? throw new ArgumentNullException(nameof(codecs));
    private readonly DecodeLimits _limits = limits ?? DefaultLimits;

    /// <summary>
    /// The limits of a preview: 16,384 pixels a side, 8,192 x 8,192 pixels in all (256 MB decoded) and 512 MB
    /// decompressed. Several previews decode at once, so they are well below <see cref="DecodeLimits.Default"/>.
    /// </summary>
    public static DecodeLimits DefaultLimits { get; } =
        new()
        {
            MaxWidth = 16_384,
            MaxHeight = 16_384,
            MaxPixels = 8_192 * 8_192,
            MaxDecompressedBytes = 512 * 1024 * 1024,
        };

    /// <inheritdoc/>
    public bool CanPreview(AssetEntry entry)
    {
        ArgumentNullException.ThrowIfNull(entry);
        return entry.Kind == AssetKind.Image && !SvgDocument.IsSvgPath(entry.Path);
    }

    /// <inheritdoc/>
    public PixelBuffer CreatePreview(AssetEntry entry, int maxDimension, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(entry);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxDimension);
        cancellationToken.ThrowIfCancellationRequested();

        using IByteSource source = ByteSource.FromFile(entry.Path);
        PixelBuffer decoded = _codecs.DecodeToBuffer(
            source,
            limits: _limits,
            target: AssetPreview.Format,
            extensionHint: Path.GetExtension(entry.Path),
            cancellationToken: cancellationToken
        );
        int longer = Math.Max(decoded.Width, decoded.Height);
        if (longer <= maxDimension)
            return decoded;

        using (decoded)
        {
            int width = Math.Max(1, (int)Math.Round((double)decoded.Width * maxDimension / longer));
            int height = Math.Max(1, (int)Math.Round((double)decoded.Height * maxDimension / longer));
            return Downscale(decoded, width, height, cancellationToken);
        }
    }

    // A box filter: each output pixel is the mean of the source pixels it covers. The colours are premultiplied, so a
    // transparent pixel adds nothing to the mean.
    private static PixelBuffer Downscale(PixelBuffer source, int width, int height, CancellationToken cancellationToken)
    {
        PixelBuffer result = PixelBuffer.Allocate(width, height, AssetPreview.Format);
        try
        {
            Span<int> sums = stackalloc int[4];
            for (int y = 0; y < height; y++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                (int top, int bottom) = Cover(y, height, source.Height);
                Span<byte> output = result.GetRow(0, y);
                for (int x = 0; x < width; x++)
                {
                    (int left, int right) = Cover(x, width, source.Width);
                    sums.Clear();
                    for (int sourceY = top; sourceY < bottom; sourceY++)
                    {
                        ReadOnlySpan<byte> row = source.GetRow(0, sourceY)[(left * 4)..(right * 4)];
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
