using Darkraise.Audio;
using Darkraise.Imaging.Pixels;

namespace Darkraise.Assets;

/// <summary>
/// Previews audio files as their waveform: a lane per channel (one for a file of more than two), twice as wide as it is
/// high, in <see cref="WaveColor"/> on transparent.
/// </summary>
/// <param name="decoders">The decoders that open the files.</param>
public sealed class AudioPreviewProvider(AudioDecoderRegistry decoders) : IAssetPreviewProvider
{
    /// <summary>
    /// The waveform's colour, as blue, green, red and alpha: a mid grey that reads on a dark and a light background, since
    /// a cached preview cannot follow the theme.
    /// </summary>
    public static (byte B, byte G, byte R, byte A) WaveColor { get; } = (0x98, 0x8F, 0x8A, 0xFF);

    /// <inheritdoc/>
    public bool CanPreview(AssetEntry entry)
    {
        ArgumentNullException.ThrowIfNull(entry);
        return entry.Kind == AssetKind.Audio;
    }

    /// <inheritdoc/>
    public PixelBuffer CreatePreview(AssetEntry entry, int maxDimension, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(entry);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxDimension);
        cancellationToken.ThrowIfCancellationRequested();

        WaveformPeaks peaks;
        using (AudioStream stream = decoders.OpenFile(entry.Path, cancellationToken: cancellationToken))
            peaks = WaveformPeaks.Compute(stream, maxDimension, cancellationToken);

        int width = maxDimension;
        int height = Math.Max(1, maxDimension / 2);
        PixelBuffer pixels = PixelBuffer.Allocate(width, height, AssetPreview.Format);
        try
        {
            for (int y = 0; y < height; y++)
                pixels.GetRow(0, y)[..(width * 4)].Clear();
            Draw(pixels, peaks);
            return pixels;
        }
        catch
        {
            pixels.Dispose();
            throw;
        }
    }

    private static void Draw(PixelBuffer pixels, WaveformPeaks peaks)
    {
        int laneHeight = pixels.Height / peaks.Lanes;
        for (int lane = 0; lane < peaks.Lanes; lane++)
        {
            int top = lane * laneHeight;
            int height = lane == peaks.Lanes - 1 ? pixels.Height - top : laneHeight;
            double centre = top + height / 2;
            double half = height / 2.0;
            ReadOnlySpan<float> minimum = peaks.Minimum(lane);
            ReadOnlySpan<float> maximum = peaks.Maximum(lane);
            for (int x = 0; x < peaks.Columns; x++)
            {
                int from = Math.Clamp((int)Math.Floor(centre - Math.Clamp(maximum[x], -1, 1) * half), top, top + height - 1);
                int to = Math.Clamp((int)Math.Ceiling(centre - Math.Clamp(minimum[x], -1, 1) * half) - 1, top, top + height - 1);
                // Silence, or a column narrower than a pixel, is still a pixel high.
                for (int y = from; y <= Math.Max(from, to); y++)
                {
                    Span<byte> pixel = pixels.GetRow(0, y).Slice(4 * x, 4);
                    (pixel[0], pixel[1], pixel[2], pixel[3]) = WaveColor;
                }
            }
        }
    }
}
