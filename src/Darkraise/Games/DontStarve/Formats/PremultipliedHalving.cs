namespace Darkraise.Games.DontStarve.Formats;

/// <summary>A 2x2 box average on premultiplied RGBA; edges clamp like KtexEncoder's halving.</summary>
internal static class PremultipliedHalving
{
    public static (byte[] Rgba, int Width, int Height) Halve(byte[] rgba, int width, int height)
    {
        int w = Math.Max(1, width / 2),
            h = Math.Max(1, height / 2);
        var outp = new byte[w * h * 4];
        // With both sides at least 2, every 2x2 source lies inside the image, so no clamp is needed and the same sums
        // come out of a loop the JIT can keep tight; build edits halve a 2048 x 2048 page on every Replace.
        if (width >= 2 && height >= 2)
        {
            int stride = width * 4;
            for (int y = 0; y < h; y++)
            {
                var top = rgba.AsSpan(y * 2 * stride, stride);
                var bottom = rgba.AsSpan((y * 2 + 1) * stride, stride);
                var row = outp.AsSpan(y * w * 4, w * 4);
                for (int x = 0, s = 0; x < w * 4; x += 4, s += 8)
                {
                    row[x] = (byte)((top[s] + top[s + 4] + bottom[s] + bottom[s + 4] + 2) >> 2);
                    row[x + 1] = (byte)((top[s + 1] + top[s + 5] + bottom[s + 1] + bottom[s + 5] + 2) >> 2);
                    row[x + 2] = (byte)((top[s + 2] + top[s + 6] + bottom[s + 2] + bottom[s + 6] + 2) >> 2);
                    row[x + 3] = (byte)((top[s + 3] + top[s + 7] + bottom[s + 3] + bottom[s + 7] + 2) >> 2);
                }
            }
            return (outp, w, h);
        }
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
