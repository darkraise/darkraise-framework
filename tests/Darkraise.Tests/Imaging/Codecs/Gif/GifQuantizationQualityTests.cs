using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Codecs.Gif;
using Darkraise.Imaging.Pixels;
using Darkraise.IO;
using Xunit;
using PixelBuffer = Darkraise.Imaging.Pixels.PixelBuffer;
using VerificationAssets = Darkraise.Imaging.Testing.VerificationAssets;

namespace Darkraise.Imaging.Tests.Codecs.Gif;

// benchmark.png is a milestone asset no push fetches; gate 6's corpus=true dispatch runs this.
[Corpus]
public sealed class GifQuantizationQualityTests
{
    private const int Photographs = 24;

    [Fact]
    public void Wu_error_is_at_most_median_cut()
    {
        var registry = CodecRegistry.CreateDefault();
        var worse = new List<string>();
        for (int k = 1; k <= Photographs; k++)
        {
            string path = VerificationAssets.Path($"benchmark/png/images/kodim{k:00}.png");
            using PixelBuffer image = registry.DecodeToBuffer(ByteSource.FromFile(path), target: PixelFormat.Rgba8);
            var counts = new Dictionary<uint, long>();
            for (int y = 0; y < image.Height; y++)
            {
                ReadOnlySpan<byte> row = image.GetRow(0, y);
                for (int x = 0; x < image.Width; x++)
                {
                    uint rgb = 0xFF00_0000 | ((uint)row[x * 4] << 16) | ((uint)row[(x * 4) + 1] << 8) | row[(x * 4) + 2];
                    counts[rgb] = counts.GetValueOrDefault(rgb) + 1;
                }
            }
            GifColorCount[] colours = [.. counts.Select(c => new GifColorCount(c.Key, c.Value))];

            double medianCut = MeanSquaredError(GifQuantizer.Reduce(colours, 256), colours);
            double wu = MeanSquaredError(GifWuQuantizer.Reduce(colours, 256), colours);
            if (wu > medianCut)
                worse.Add($"kodim{k:00}: Wu {wu:0.00}, median cut {medianCut:0.00}");
        }

        Assert.True(worse.Count == 0, string.Join("\n", worse));
    }

    private static double MeanSquaredError(GifReduction reduction, GifColorCount[] colours)
    {
        double sum = 0;
        long pixels = 0;
        for (int c = 0; c < colours.Length; c++)
        {
            GifColorCount colour = colours[c];
            int entry = reduction.Entries[c];
            long dr = (long)((colour.Rgb >> 16) & 0xFF) - reduction.Palette[entry * 3],
                dg = (long)((colour.Rgb >> 8) & 0xFF) - reduction.Palette[(entry * 3) + 1],
                db = (long)(colour.Rgb & 0xFF) - reduction.Palette[(entry * 3) + 2];
            sum += (double)((dr * dr) + (dg * dg) + (db * db)) * colour.Count;
            pixels += colour.Count;
        }
        return sum / (3.0 * pixels);
    }
}
