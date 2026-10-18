using Darkraise.Win32UI.Automation.Screen;

namespace Darkraise.Win32UI.Tests.Automation.Support;

/// <summary>Deterministic synthetic images for matcher tests, and an exhaustive scan to check a match against.</summary>
internal static class TestImages
{
    public static uint Argb(int a, int r, int g, int b) => (uint)((a << 24) | (r << 16) | (g << 8) | b);

    public static ImageData Noise(int width, int height, int seed)
    {
        var random = new Random(seed);
        var pixels = new uint[width * height];
        for (var i = 0; i < pixels.Length; i++)
            pixels[i] = 0xFF000000u | (uint)random.Next(0x1000000);
        return new ImageData(pixels, width, height);
    }

    // Smooth, like the faces of real controls: a one-pixel shift changes each 2x2 average only a little.
    public static ImageData Gradient(int width, int height)
    {
        var pixels = new uint[width * height];
        for (var y = 0; y < height; y++)
        {
            for (var x = 0; x < width; x++)
                pixels[y * width + x] = Argb(255, 40 + x * 160 / width, 200 - y * 150 / height, 90 + ((x / 6 + y / 6) % 2) * 50);
        }
        return new ImageData(pixels, width, height);
    }

    public static ImageData Solid(int width, int height, uint color) =>
        new(Enumerable.Repeat(color, width * height).ToArray(), width, height);

    public static void Plant(ImageData haystack, ImageData template, int x, int y, int noise = 0, int seed = 1)
    {
        var random = new Random(seed);
        for (var ty = 0; ty < template.Height; ty++)
        {
            for (var tx = 0; tx < template.Width; tx++)
            {
                var p = template.Pixels[ty * template.Width + tx];
                if ((p >> 24) == 0)
                    continue;
                haystack.Pixels[(y + ty) * haystack.Width + x + tx] = Argb(
                    255,
                    Jitter((int)((p >> 16) & 0xFF)),
                    Jitter((int)((p >> 8) & 0xFF)),
                    Jitter((int)(p & 0xFF))
                );
            }
        }

        int Jitter(int channel) => Math.Clamp(channel + (noise == 0 ? 0 : random.Next(-noise, noise + 1)), 0, 255);
    }

    public static (int X, int Y, double Score)? Exhaustive(ImageData haystack, ImageData template, double minScore)
    {
        (int X, int Y, double Score)? best = null;
        var opaque = template.Pixels.Count(p => (p >> 24) != 0);
        for (var y = 0; y <= haystack.Height - template.Height; y++)
        {
            for (var x = 0; x <= haystack.Width - template.Width; x++)
            {
                long error = 0;
                for (var ty = 0; ty < template.Height; ty++)
                {
                    for (var tx = 0; tx < template.Width; tx++)
                    {
                        var t = template.Pixels[ty * template.Width + tx];
                        if ((t >> 24) == 0)
                            continue;
                        var h = haystack.Pixels[(y + ty) * haystack.Width + x + tx];
                        for (var shift = 0; shift <= 16; shift += 8)
                            error += Math.Abs((int)((h >> shift) & 0xFF) - (int)((t >> shift) & 0xFF));
                    }
                }
                var score = 1 - (double)error / (3L * 255 * opaque);
                if (score >= minScore && (best is null || score > best.Value.Score))
                    best = (x, y, score);
            }
        }
        return best;
    }
}
