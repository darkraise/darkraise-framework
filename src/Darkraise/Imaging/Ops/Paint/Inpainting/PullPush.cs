namespace Darkraise.Imaging.Ops.Paint.Inpainting;

/// <summary>
/// Pull-push interpolation (Gortler et al. 1996, "The Lumigraph"): fills pixels of weight below one from
/// a weighted pyramid of their surroundings. Pixels of weight one are left exactly as they are.
/// </summary>
internal static class PullPush
{
    internal static void Fill(float[] values, float[] weights, int width, int height, int channels)
    {
        if (width <= 1 && height <= 1)
            return;
        int cw = (width + 1) / 2,
            ch = (height + 1) / 2;
        var cv = new float[cw * ch * channels];
        var cwt = new float[cw * ch];
        var sum = new float[channels];
        for (int y = 0; y < ch; y++)
        for (int x = 0; x < cw; x++)
        {
            Array.Clear(sum);
            float wsum = 0;
            for (int dy = 0; dy < 2; dy++)
            for (int dx = 0; dx < 2; dx++)
            {
                int fx = 2 * x + dx,
                    fy = 2 * y + dy;
                if (fx >= width || fy >= height)
                    continue;
                int fi = fy * width + fx;
                float w = weights[fi];
                if (w <= 0)
                    continue;
                wsum += w;
                for (int c = 0; c < channels; c++)
                    sum[c] += values[fi * channels + c] * w;
            }
            int ci = y * cw + x;
            cwt[ci] = MathF.Min(1f, wsum);
            if (wsum > 0)
                for (int c = 0; c < channels; c++)
                    cv[ci * channels + c] = sum[c] / wsum;
        }

        Fill(cv, cwt, cw, ch, channels);

        for (int y = 0; y < height; y++)
        for (int x = 0; x < width; x++)
        {
            int i = y * width + x;
            float w = weights[i];
            if (w >= 1f)
                continue;
            float fx = (x + 0.5f) / 2f - 0.5f,
                fy = (y + 0.5f) / 2f - 0.5f;
            for (int c = 0; c < channels; c++)
            {
                float coarse = Bilinear(cv, cw, ch, channels, c, fx, fy);
                values[i * channels + c] = w * values[i * channels + c] + (1f - w) * coarse;
            }
            weights[i] = 1f;
        }
    }

    private static float Bilinear(float[] v, int w, int h, int channels, int c, float fx, float fy)
    {
        fx = Math.Clamp(fx, 0, w - 1);
        fy = Math.Clamp(fy, 0, h - 1);
        int x0 = (int)fx,
            y0 = (int)fy;
        int x1 = Math.Min(x0 + 1, w - 1),
            y1 = Math.Min(y0 + 1, h - 1);
        float tx = fx - x0,
            ty = fy - y0;
        float a = v[(y0 * w + x0) * channels + c],
            b = v[(y0 * w + x1) * channels + c];
        float d = v[(y1 * w + x0) * channels + c],
            e = v[(y1 * w + x1) * channels + c];
        return (a * (1 - tx) + b * tx) * (1 - ty) + (d * (1 - tx) + e * tx) * ty;
    }
}
