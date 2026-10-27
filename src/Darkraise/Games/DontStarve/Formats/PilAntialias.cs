namespace Darkraise.Games.DontStarve.Formats;

/// <summary>
/// PIL 1.1.7's Image.resize(size, ANTIALIAS), which Klei's atlas compiler uses for every region at every mip level.
/// Ported to the bit: two one-axis passes through an 8-bit intermediate, float32 weights normalised over the taps
/// inside the image, rounding by +0.5 then truncation.
/// </summary>
internal static class PilAntialias
{
    public static byte[] Resize(byte[] rgba, int width, int height, int newWidth, int newHeight)
    {
        // _stretch picks the pass order that keeps the intermediate image smaller.
        if ((long)width * newHeight < (long)newWidth * height)
            return Stretch(Stretch(rgba, width, height, width, newHeight), width, newHeight, newWidth, newHeight);
        return Stretch(Stretch(rgba, width, height, newWidth, height), newWidth, height, newWidth, newHeight);
    }

    private static byte[] Stretch(byte[] src, int w, int h, int ow, int oh)
    {
        // ImagingStretch tests the y sizes first, so equal sizes take the horizontal branch.
        bool horizontal = h == oh;
        int inSize = horizontal ? w : h,
            outSize = horizontal ? ow : oh;
        float scale = (float)inSize / outSize,
            filterscale = scale,
            support = 3.0f;
        if (filterscale < 1.0f)
        {
            filterscale = 1.0f;
            support = 0.5f;
        }
        support *= filterscale;
        var k = new float[(int)support * 2 + 10];
        var dst = new byte[ow * oh * 4];
        for (int o = 0; o < outSize; o++)
        {
            float center = (float)((o + 0.5) * scale);
            float ww = 0.0f,
                ss = 1.0f / filterscale;
            float min = (float)Math.Floor(center - support);
            if (min < 0.0f)
                min = 0.0f;
            float max = (float)Math.Ceiling(center + support);
            if (max > inSize)
                max = inSize;
            int lo = (int)min,
                hi = (int)max;
            for (int i = lo; i < hi; i++)
            {
                float weight = Filter((float)((i - center + 0.5) * ss)) * ss;
                k[i - lo] = weight;
                ww = (float)((double)ww + weight);
            }
            // The 32-bit build evaluates each multiply-add in double and rounds to float on assignment; a pure
            // float32 chain differs from PIL by one on exact .5 ties.
            ww = ww == 0.0f ? 1.0f : 1.0f / ww;
            int lines = horizontal ? oh : ow;
            for (int line = 0; line < lines; line++)
            for (int b = 0; b < 4; b++)
            {
                float acc = 0.0f;
                for (int i = lo; i < hi; i++)
                {
                    int s = horizontal ? (line * w + i) * 4 + b : (i * w + line) * 4 + b;
                    acc = (float)(acc + src[s] * (double)k[i - lo]);
                }
                acc = (float)((double)acc * ww + 0.5);
                int d = horizontal ? (line * ow + o) * 4 + b : (o * ow + line) * 4 + b;
                dst[d] =
                    acc < 0.5f ? (byte)0
                    : acc >= 255.0f ? (byte)255
                    : (byte)acc;
            }
        }
        return dst;
    }

    private static float Filter(float x) => -3.0f <= x && x < 3.0f ? Sinc(x) * Sinc(x / 3) : 0.0f;

    private static float Sinc(float x)
    {
        if (x == 0.0f)
            return 1.0f;
        float px = (float)(x * Math.PI);
        return (float)(Math.Sin(px) / px);
    }
}
