// Origin: https://dechifro.org/dcraw/dcraw.c (cielab)
// Version: 9.28, ported to C#.
// Licence: Copyright 1997-2018 Dave Coffin, free for all uses (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using System.Runtime.CompilerServices;

namespace Darkraise.Imaging.Formats.Raw.Demosaic;

// The distances AHD and the X-Trans method measure are in CIELab, 64 units to one, as 16-bit samples of a camera colour give
// it through a table. The matrix, the white point and the single-precision power are LibRaw 0.22.1's, not dcraw's, so that
// the output can be compared with LibRaw's sample by sample.
internal sealed class CameraLab
{
    // Far above any camera's matrix. Below it a row's sum stays inside an int.
    private const float MostCoefficient = 10_000;

    private static readonly Lazy<float[]> s_roots = new(CreateRoots);

    // The C library LibRaw's output was made with (glibc 2.41) gives a neighbour of the nearest float for these entries, a
    // greater one for the first and a smaller one for the others. A few samples in ten million depend on them.
    private static readonly int[] s_raised =
    [
        643,
        6055,
        7856,
        8390,
        9235,
        10098,
        10433,
        11585,
        13425,
        13725,
        16885,
        18082,
        19456,
        22509,
        24099,
        26825,
        34720,
        34909,
        37340,
        38492,
        38512,
        39713,
        40622,
        40701,
        42043,
        44979,
        45477,
        46361,
        47974,
        48084,
        48491,
        49393,
        52528,
        54846,
        54957,
        58332,
        58356,
        58691,
        58903,
        60042,
        62409,
        64288,
        64319,
        64731,
    ];
    private static readonly int[] s_lowered = [23960, 29136, 35329, 45799];

    // From linear sRGB to XYZ, and the white of D65.
    private static readonly double[] s_xyzRgb =
    [
        0.4124564,
        0.3575761,
        0.1804375,
        0.2126729,
        0.7151522,
        0.0721750,
        0.0193339,
        0.1191920,
        0.9503041,
    ];
    private static readonly float[] s_white = [0.95047f, 1f, 1.08883f];

    // rgbCam has three rows of four, as RawCameraColor.RgbCam.
    public CameraLab(ReadOnlySpan<float> rgbCam)
    {
        for (int row = 0; row < 3; row++)
        {
            for (int column = 0; column < 3; column++)
            {
                float sum = 0;
                for (int k = 0; k < 3; k++)
                    sum += (float)(s_xyzRgb[row * 3 + k] * rgbCam[k * 4 + column] / s_white[row]);
                Matrix[row * 3 + column] = float.IsNaN(sum) ? 0 : Math.Clamp(sum, -MostCoefficient, MostCoefficient);
            }
        }
    }

    // From camera colour to XYZ over white, row by row.
    public float[] Matrix { get; } = new float[9];

    // f(t) of CIELab for t = index / 65535.
    public static float[] Roots => s_roots.Value;

    // The C library's powf differs in the last bit between platforms, and the distances must not: the power is computed with
    // plain arithmetic in double precision. One third as a float is not a third, hence the correction.
    private static float[] CreateRoots()
    {
        float[] roots = new float[0x10000];
        const double Excess = (double)(1f / 3f) - 1.0 / 3;
        double root = 1;
        for (int i = roots.Length - 1; i >= 0; i--)
        {
            float t = i / 65535.0f;
            if (t > 0.008856f)
            {
                // Newton's steps from the neighbour's root; three are enough from a relative distance under 1e-3.
                for (int step = 0; step < 3; step++)
                    root -= (root * root * root - t) / (3 * root * root);
                roots[i] = (float)(root * (1 + Excess * Logarithm(t)));
            }
            else
            {
                roots[i] = 7.787f * t + 16f / 116f;
            }
        }

        foreach (int i in s_raised)
            roots[i] = MathF.BitIncrement(roots[i]);
        foreach (int i in s_lowered)
            roots[i] = MathF.BitDecrement(roots[i]);
        return roots;
    }

    // The natural logarithm of a value in (0, 1], to about nine digits.
    private static double Logarithm(double value)
    {
        const double Ln2 = 0.693147180559945309;
        int halvings = 0;
        for (; value < 0.70710678; halvings++)
            value *= 2;
        double s = (value - 1) / (value + 1);
        double square = s * s;
        return 2 * s * (1 + square * (1.0 / 3 + square * (1.0 / 5 + square * (1.0 / 7 + square * (1.0 / 9))))) - halvings * Ln2;
    }
}

internal static unsafe class LabLanes<TInt, TFloat>
    where TInt : unmanaged, IIntLane<TInt, TFloat>
    where TFloat : unmanaged, IFloatLane<TInt, TFloat>
{
    // The values fit 16 bits, as the origin stores them.
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void Convert(
        TFloat red,
        TFloat green,
        TFloat blue,
        float* roots,
        float* matrix,
        out TInt l,
        out TInt a,
        out TInt b
    )
    {
        TFloat x = Root(red, green, blue, roots, matrix);
        TFloat y = Root(red, green, blue, roots, matrix + 3);
        TFloat z = Root(red, green, blue, roots, matrix + 6);
        l = TFloat.Truncate(TFloat.Splat(64) * (TFloat.Splat(116) * y - TFloat.Splat(16)));
        a = TFloat.Truncate(TFloat.Splat(64 * 500) * (x - y));
        b = TFloat.Truncate(TFloat.Splat(64 * 200) * (y - z));
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static TFloat Root(TFloat red, TFloat green, TFloat blue, float* roots, float* row)
    {
        TFloat sum = TFloat.Splat(0.5f) + TFloat.Splat(row[0]) * red + TFloat.Splat(row[1]) * green + TFloat.Splat(row[2]) * blue;
        TInt index = TInt.Max(TInt.Splat(0), TInt.Min(TFloat.Truncate(sum), TInt.Splat(65535)));
        return TInt.Lookup(roots, index);
    }
}
