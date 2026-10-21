namespace Darkraise.Imaging.Adjustments;

/// <summary>
/// One flag byte per pixel of an 8-bit BGRA frame saying which channels clip at which end. A pixel with zero alpha
/// lies outside the picture (a viewport's letterbox) and gets no flags.
/// </summary>
public static class ClippingMask
{
    public const byte HighR = 1;
    public const byte HighG = 2;
    public const byte HighB = 4;
    public const byte LowR = 8;
    public const byte LowG = 16;
    public const byte LowB = 32;

    public static void Compute(
        ReadOnlySpan<byte> bgra,
        int stride,
        int width,
        int height,
        ClippingLimits limits,
        Span<byte> flags
    )
    {
        ArgumentOutOfRangeException.ThrowIfNegative(width);
        ArgumentOutOfRangeException.ThrowIfNegative(height);
        if (width == 0 || height == 0)
            return;
        ArgumentOutOfRangeException.ThrowIfLessThan(stride, width * 4);
        if (bgra.Length < ((long)stride * (height - 1)) + (width * 4L))
            throw new ArgumentException("The pixels end before the last row does.", nameof(bgra));
        if (flags.Length < (long)width * height)
            throw new ArgumentException("The flags need one byte per pixel.", nameof(flags));

        int shadow = limits.Shadow;
        int highlight = limits.Highlight;
        for (int y = 0; y < height; y++)
        {
            var row = bgra.Slice(y * stride, width * 4);
            var target = flags.Slice(y * width, width);
            for (int x = 0; x < width; x++)
            {
                int o = x * 4;
                if (row[o + 3] == 0)
                {
                    target[x] = 0;
                    continue;
                }
                int b = row[o];
                int g = row[o + 1];
                int r = row[o + 2];
                int f = 0;
                if (r >= highlight)
                    f |= HighR;
                if (g >= highlight)
                    f |= HighG;
                if (b >= highlight)
                    f |= HighB;
                if (r <= shadow)
                    f |= LowR;
                if (g <= shadow)
                    f |= LowG;
                if (b <= shadow)
                    f |= LowB;
                target[x] = (byte)f;
            }
        }
    }
}
