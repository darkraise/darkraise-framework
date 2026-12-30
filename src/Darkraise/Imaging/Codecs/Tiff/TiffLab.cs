namespace Darkraise.Imaging.Codecs.Tiff;

// D3's Lab encodings and D4's fallback to sRGB. The delivered encoding is the one ColorTransform reads: at 8 bits
// L = v x 100/255 and a, b = v - 128; at 16 bits L = v x 100/65535 and a, b = v/257 - 128. CIELab (8) stores a and b
// signed, in units of 1 at 8 bits and 1/256 at 16; ICCLab (9) stores the 8-bit encoding as delivered and, at 16 bits,
// the older ICC one, with L = 100 at 0xFF00 and a, b = v/256 - 128.
internal static class TiffLab
{
    // The ICC connection space's white (D50), and the matrix from its XYZ to linear sRGB: the inverse of the sRGB
    // primaries' matrix times the Bradford adaptation from D50 to D65, both as the colour module holds them, so the
    // fallback agrees with a conversion through ColorConvertingSink.
    private const double WhiteX = 0.9642;
    private const double WhiteZ = 0.8249;

    private static readonly double[] XyzToLinearSrgb =
    [
        3.1338567506,
        -1.6168668715,
        -0.4906149829,
        -0.9787686670,
        1.9161414765,
        0.0334541655,
        0.0719453035,
        -0.2289913167,
        1.4052426448,
    ];

    // A stored 8-bit sample of channel c (0 for L) as delivered.
    public static byte Eight(uint stored, int channel, bool icc) => (byte)(channel > 0 && !icc ? stored ^ 0x80 : stored);

    // A stored 16-bit sample as delivered, rounded and clamped.
    public static ushort Sixteen(uint stored, int channel, bool icc)
    {
        if (icc)
        {
            return (ushort)Math.Min(65535u, ((stored * 257u) + 128u) / 256u);
        }

        if (channel == 0)
        {
            return (ushort)stored;
        }

        long signed = (short)(ushort)stored;
        return (ushort)Math.Min(65535L, (((signed + 32768) * 257) + 128) / 256);
    }

    // One delivered Lab pixel, D50, to sRGB: Lab to XYZ, the matrix, clipped to the gamut, then the sRGB curve.
    public static void ToSrgb(double l, double a, double b, Span<double> rgb)
    {
        double fy = (l + 16.0) / 116.0;
        double x = InverseF(fy + (0.002 * a)) * WhiteX;
        double y = InverseF(fy);
        double z = InverseF(fy - (0.005 * b)) * WhiteZ;
        for (int c = 0; c < 3; c++)
        {
            double linear =
                (XyzToLinearSrgb[c * 3] * x) + (XyzToLinearSrgb[(c * 3) + 1] * y) + (XyzToLinearSrgb[(c * 3) + 2] * z);
            linear = Math.Clamp(linear, 0.0, 1.0);
            rgb[c] = linear <= 0.0031308 ? 12.92 * linear : (1.055 * Math.Pow(linear, 1.0 / 2.4)) - 0.055;
        }
    }

    private static double InverseF(double t) => t <= 24.0 / 116.0 ? 108.0 / 841.0 * (t - (16.0 / 116.0)) : t * t * t;
}
