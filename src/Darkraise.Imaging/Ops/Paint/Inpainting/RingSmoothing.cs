namespace Darkraise.Imaging.Ops.Paint.Inpainting;

/// <summary>
/// A weighted box average over the pixels whose weight is above zero, used on a seam ring's error before
/// pull-push carries it inward. It is for brightness, not grain: on a texture the ring's per-pixel error is
/// the texture itself, and carrying that inward adds noise and, once clamped, flattens it. Pixels of weight
/// zero come out as zero.
/// </summary>
internal static class RingSmoothing
{
    internal static void LowPass(
        float[] values,
        float[] weights,
        int width,
        int height,
        int channels,
        int radius
    )
    {
        var smoothed = new float[values.Length];
        Span<double> acc = stackalloc double[channels];
        for (int y = 0; y < height; y++)
        for (int x = 0; x < width; x++)
        {
            int i = y * width + x;
            if (weights[i] == 0)
                continue;
            acc.Clear();
            double wsum = 0;
            for (int yy = Math.Max(0, y - radius); yy <= Math.Min(height - 1, y + radius); yy++)
            for (int xx = Math.Max(0, x - radius); xx <= Math.Min(width - 1, x + radius); xx++)
            {
                int j = yy * width + xx;
                if (weights[j] == 0)
                    continue;
                wsum += weights[j];
                for (int c = 0; c < channels; c++)
                    acc[c] += values[j * channels + c] * weights[j];
            }
            for (int c = 0; c < channels; c++)
                smoothed[i * channels + c] = (float)(acc[c] / wsum);
        }
        Array.Copy(smoothed, values, values.Length);
    }
}
