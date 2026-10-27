namespace Darkraise.Games.DontStarve.Formats;

/// <summary>A 2x2 box average on premultiplied RGBA; edges clamp like KtexEncoder's halving.</summary>
internal static class PremultipliedHalving
{
    public static (byte[] Rgba, int Width, int Height) Halve(byte[] rgba, int width, int height)
    {
        int w = Math.Max(1, width / 2),
            h = Math.Max(1, height / 2);
        var outp = new byte[w * h * 4];
        for (int y = 0; y < h; y++)
        for (int x = 0; x < w; x++)
        for (int c = 0; c < 4; c++)
        {
            int sum = 0;
            for (int dy = 0; dy < 2; dy++)
            for (int dx = 0; dx < 2; dx++)
            {
                int sx = Math.Min(width - 1, x * 2 + dx),
                    sy = Math.Min(height - 1, y * 2 + dy);
                sum += rgba[(sy * width + sx) * 4 + c];
            }
            outp[(y * w + x) * 4 + c] = (byte)((sum + 2) / 4);
        }
        return (outp, w, h);
    }
}
