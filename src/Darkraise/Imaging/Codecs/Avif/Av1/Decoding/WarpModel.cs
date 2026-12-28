// Origin: https://code.videolan.org/videolan/dav1d/-/tree/1.5.1 src/warpmv.c
// Version: dav1d 1.5.1, ported to C#.
// Licence: BSD 2-Clause (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using System.Numerics;

namespace Darkraise.Imaging.Codecs.Avif.Av1.Decoding;

// TransformationType.
internal enum WarpType
{
    Identity,
    Translation,
    RotZoom,
    Affine,
}

// A motion model of six parameters in 1/65536 (gm_params, and LocalWarpParams of a block): the sample at (x, y) comes
// from (m2 x + m3 y + m0, m4 x + m5 y + m1).
internal sealed class WarpModel
{
    internal const int Precision = 16;

    private const int One = 1 << Precision;

    private readonly int[] _matrix;

    internal WarpModel(WarpType type, int[] matrix)
    {
        Type = type;
        _matrix = matrix;
        IsShear = SetShear();
    }

    internal static WarpModel Identity { get; } = new(WarpType.Identity, [0, 0, One, 0, 0, One]);

    internal WarpType Type { get; }

    internal ReadOnlySpan<int> Matrix => _matrix;

    internal int Alpha { get; private set; }

    internal int Beta { get; private set; }

    internal int Gamma { get; private set; }

    internal int Delta { get; private set; }

    // warpValid: the model can be applied as two shears.
    internal bool IsShear { get; }

    // Div_Lut.
    // csharpier-ignore
    private static ReadOnlySpan<ushort> Reciprocals =>
    [
        16384, 16320, 16257, 16194, 16132, 16070, 16009, 15948, 15888, 15828, 15768, 15709, 15650, 15592, 15534, 15477,
        15420, 15364, 15308, 15252, 15197, 15142, 15087, 15033, 14980, 14926, 14873, 14821, 14769, 14717, 14665, 14614,
        14564, 14513, 14463, 14413, 14364, 14315, 14266, 14218, 14170, 14122, 14075, 14028, 13981, 13935, 13888, 13843,
        13797, 13752, 13707, 13662, 13618, 13574, 13530, 13487, 13443, 13400, 13358, 13315, 13273, 13231, 13190, 13148,
        13107, 13066, 13026, 12985, 12945, 12906, 12866, 12827, 12788, 12749, 12710, 12672, 12633, 12596, 12558, 12520,
        12483, 12446, 12409, 12373, 12336, 12300, 12264, 12228, 12193, 12157, 12122, 12087, 12053, 12018, 11984, 11950,
        11916, 11882, 11848, 11815, 11782, 11749, 11716, 11683, 11651, 11619, 11586, 11555, 11523, 11491, 11460, 11429,
        11398, 11367, 11336, 11305, 11275, 11245, 11215, 11185, 11155, 11125, 11096, 11067, 11038, 11009, 10980, 10951,
        10923, 10894, 10866, 10838, 10810, 10782, 10755, 10727, 10700, 10673, 10645, 10618, 10592, 10565, 10538, 10512,
        10486, 10460, 10434, 10408, 10382, 10356, 10331, 10305, 10280, 10255, 10230, 10205, 10180, 10156, 10131, 10107,
        10082, 10058, 10034, 10010, 9986, 9963, 9939, 9916, 9892, 9869, 9846, 9823, 9800, 9777, 9754, 9732,
        9709, 9687, 9664, 9642, 9620, 9598, 9576, 9554, 9533, 9511, 9489, 9468, 9447, 9425, 9404, 9383,
        9362, 9341, 9321, 9300, 9279, 9259, 9239, 9218, 9198, 9178, 9158, 9138, 9118, 9098, 9079, 9059,
        9039, 9020, 9001, 8981, 8962, 8943, 8924, 8905, 8886, 8867, 8849, 8830, 8812, 8793, 8775, 8756,
        8738, 8720, 8702, 8684, 8666, 8648, 8630, 8613, 8595, 8577, 8560, 8542, 8525, 8508, 8490, 8473,
        8456, 8439, 8422, 8405, 8389, 8372, 8355, 8339, 8322, 8306, 8289, 8273, 8257, 8240, 8224, 8208,
        8192,
    ];

    // warp_estimation: the model that takes a block's samples to where its neighbours' vectors take them, the least
    // squares over points (each: x and y in this frame, x and y in the reference, in 1/8 sample from the block's
    // origin); null when there is none.
    internal static WarpModel? Estimate(
        ReadOnlySpan<int> points,
        int width4,
        int height4,
        MotionVector vector,
        int miCol,
        int miRow
    )
    {
        int middleX = 2 * width4 - 1;
        int middleY = 2 * height4 - 1;
        int sourceX = middleX * 8;
        int sourceY = middleY * 8;
        int targetX = sourceX + vector.Col;
        int targetY = sourceY + vector.Row;
        int a00 = 0;
        int a01 = 0;
        int a11 = 0;
        int bx0 = 0;
        int bx1 = 0;
        int by0 = 0;
        int by1 = 0;
        for (int i = 0; i + 3 < points.Length; i += 4)
        {
            int sx = points[i] - sourceX;
            int sy = points[i + 1] - sourceY;
            int dx = points[i + 2] - targetX;
            int dy = points[i + 3] - targetY;
            if (Math.Abs(sx - dx) >= 256 || Math.Abs(sy - dy) >= 256)
                continue;
            a00 += ((sx * sx) >> 2) + sx * 2 + 8;
            a01 += ((sx * sy) >> 2) + sx + sy + 4;
            a11 += ((sy * sy) >> 2) + sy * 2 + 8;
            bx0 += ((sx * dx) >> 2) + sx + dx + 8;
            bx1 += ((sy * dx) >> 2) + sy + dx + 4;
            by0 += ((sx * dy) >> 2) + sx + dy + 4;
            by1 += ((sy * dy) >> 2) + sy + dy + 8;
        }

        long determinant = (long)a00 * a11 - (long)a01 * a01;
        if (determinant == 0)
            return null;
        (int inverse, int shift) = ResolveDivisor((ulong)Math.Abs(determinant));
        if (determinant < 0)
            inverse = -inverse;
        shift -= Precision;
        if (shift < 0)
        {
            inverse <<= -shift;
            shift = 0;
        }

        int m2 = Diagonal((long)a11 * bx0 - (long)a01 * bx1, inverse, shift);
        int m3 = OffDiagonal((long)a00 * bx1 - (long)a01 * bx0, inverse, shift);
        int m4 = OffDiagonal((long)a11 * by0 - (long)a01 * by1, inverse, shift);
        int m5 = Diagonal((long)a00 * by1 - (long)a01 * by0, inverse, shift);
        int x = miCol * 4 + middleX;
        int y = miRow * 4 + middleY;
        int m0 = Math.Clamp(vector.Col * 0x2000 - (x * (m2 - One) + y * m3), -0x800000, 0x7fffff);
        int m1 = Math.Clamp(vector.Row * 0x2000 - (x * m4 + y * (m5 - One)), -0x800000, 0x7fffff);
        return new WarpModel(WarpType.Affine, [m0, m1, m2, m3, m4, m5]);
    }

    private static int Diagonal(long value, int inverse, int shift) =>
        Math.Clamp(RoundShift(value * inverse, shift), 0xe001, 0x11fff);

    private static int OffDiagonal(long value, int inverse, int shift) =>
        Math.Clamp(RoundShift(value * inverse, shift), -0x1fff, 0x1fff);

    // setupShear.
    private bool SetShear()
    {
        if (_matrix[2] <= 0)
            return false;
        Alpha = Reduce(_matrix[2] - One);
        Beta = Reduce(_matrix[3]);
        (int inverse, int shift) = ResolveDivisor((ulong)_matrix[2]);
        Gamma = Reduce(RoundShift((long)_matrix[4] * One * inverse, shift));
        Delta = Reduce(_matrix[5] - RoundShift((long)_matrix[3] * _matrix[4] * inverse, shift) - One);
        return 4 * Math.Abs(Alpha) + 7 * Math.Abs(Beta) < One && 4 * Math.Abs(Gamma) + 4 * Math.Abs(Delta) < One;
    }

    private static int Reduce(int value)
    {
        int clamped = Math.Clamp(value, short.MinValue, short.MaxValue);
        int rounded = (Math.Abs(clamped) + 32) >> 6;
        return (clamped < 0 ? -rounded : rounded) * 64;
    }

    // Rounds half away from zero.
    private static int RoundShift(long value, int shift)
    {
        long half = (1L << shift) >> 1;
        return value < 0 ? -(int)((-value + half) >> shift) : (int)((value + half) >> shift);
    }

    private static (int Factor, int Shift) ResolveDivisor(ulong divisor)
    {
        int shift = BitOperations.Log2(divisor);
        long rest = (long)divisor - (1L << shift);
        long index = shift > 8 ? (rest + (1L << (shift - 9))) >> (shift - 8) : rest << (8 - shift);
        return (Reciprocals[(int)index], shift + 14);
    }
}
