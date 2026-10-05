namespace Darkraise.Imaging.Testing;

/// <summary>
/// Deterministic, seed-free procedural generator for the blend-mode golden inputs
/// (doc 14 §Golden-image pipeline). Both images are 256x256 8-bit RGBA and are designed to
/// exercise blend-mode math: the backdrop sweeps the full tonal range, the source carries
/// colour variety, an alpha-coverage ramp, and the pure black / white / mid-grey patches that
/// hit the dodge/burn singularities and the soft-light pivot. Output is a pure function of the
/// pixel coordinate, so re-running overwrites byte-identical PNGs.
/// </summary>
public static class GoldenInputs
{
    public const int Size = 256;

    /// <summary>Writes backdrop.png and source.png into <paramref name="inputsDir"/>.</summary>
    public static (string Backdrop, string Source) Generate(string inputsDir)
    {
        Directory.CreateDirectory(inputsDir);
        string backdrop = Path.Combine(inputsDir, "backdrop.png");
        string source = Path.Combine(inputsDir, "source.png");
        Png.Encode(BuildBackdrop(), backdrop);
        Png.Encode(BuildSource(), source);
        return (backdrop, source);
    }

    /// <summary>
    /// Smooth full-range sweep: value ramps 0..1 left->right, hue sweeps 0..360 top->bottom,
    /// saturation fixed at 1. Fully opaque. Each channel therefore reaches both 0 and 255 across
    /// the frame, so the backdrop side of every blend formula is exercised at its extremes.
    /// </summary>
    public static PixelBuffer BuildBackdrop()
    {
        var img = PixelBuffer.Allocate(Size, Size, 4, BitDepth.Eight);
        for (int y = 0; y < Size; y++)
        {
            float hue = y * (360f / Size);
            for (int x = 0; x < Size; x++)
            {
                float value = x / (float)(Size - 1);
                HsvToRgb(hue, 1f, value, out int r, out int g, out int b);
                img.SetSample(x, y, 0, r);
                img.SetSample(x, y, 1, g);
                img.SetSample(x, y, 2, b);
                img.SetSample(x, y, 3, 255);
            }
        }
        return img;
    }

    /// <summary>
    /// A different pattern from the backdrop: hue sweeps horizontally, saturation ramps
    /// vertically (0 = white at the top). Three 64x64 patches along the top band supply the
    /// blend singularities/pivot, and the bottom quarter carries a left->right alpha ramp so
    /// partial-coverage compositing is exercised.
    /// </summary>
    public static PixelBuffer BuildSource()
    {
        var img = PixelBuffer.Allocate(Size, Size, 4, BitDepth.Eight);
        for (int y = 0; y < Size; y++)
        {
            float sat = y / (float)(Size - 1);
            for (int x = 0; x < Size; x++)
            {
                float hue = x * (360f / Size);
                HsvToRgb(hue, sat, 1f, out int r, out int g, out int b);
                int a = 255;

                // Top band, rows 0..63: singularity/pivot patches (the last quarter stays gradient).
                if (y < 64)
                {
                    if (x < 64)
                        r = g = b = 0; // pure black  -> ColorDodge base=0, ColorBurn source=0
                    else if (x < 128)
                        r = g = b = 255; // pure white  -> ColorBurn base=1, ColorDodge source=1
                    else if (x < 192)
                        r = g = b = 128; // mid grey    -> SoftLight / HardLight pivot
                }

                // Bottom quarter, rows 192..255: alpha ramps 0 (left) -> 255 (right).
                if (y >= 192)
                    a = (int)MathF.Round(x * 255f / (Size - 1));

                img.SetSample(x, y, 0, r);
                img.SetSample(x, y, 1, g);
                img.SetSample(x, y, 2, b);
                img.SetSample(x, y, 3, a);
            }
        }
        return img;
    }

    private static void HsvToRgb(float h, float s, float v, out int r, out int g, out int b)
    {
        h = ((h % 360f) + 360f) % 360f;
        float c = v * s;
        float hp = h / 60f;
        float xx = c * (1f - MathF.Abs((hp % 2f) - 1f));
        float r1,
            g1,
            b1;
        if (hp < 1f)
            (r1, g1, b1) = (c, xx, 0f);
        else if (hp < 2f)
            (r1, g1, b1) = (xx, c, 0f);
        else if (hp < 3f)
            (r1, g1, b1) = (0f, c, xx);
        else if (hp < 4f)
            (r1, g1, b1) = (0f, xx, c);
        else if (hp < 5f)
            (r1, g1, b1) = (xx, 0f, c);
        else
            (r1, g1, b1) = (c, 0f, xx);
        float m = v - c;
        r = (int)MathF.Round((r1 + m) * 255f);
        g = (int)MathF.Round((g1 + m) * 255f);
        b = (int)MathF.Round((b1 + m) * 255f);
    }
}
