using System.Runtime.Intrinsics;

namespace Darkraise.Imaging.Color.Icc;

/// <summary>
/// The conversion between two matrix RGB profiles at 8 bits, as tables: each source level's share of the target's
/// linear channels, and the target curves' levels. It gives the samples the curves and the matrix themselves give.
/// </summary>
internal sealed class MatrixTable8
{
    private readonly Vector128<float>[] _shares; // 256 for red, then green, then blue
    private readonly CurveLevels8 _red;
    private readonly CurveLevels8 _green;
    private readonly CurveLevels8 _blue;

    private MatrixTable8(Vector128<float>[] shares, CurveLevels8 red, CurveLevels8 green, CurveLevels8 blue)
    {
        _shares = shares;
        _red = red;
        _green = green;
        _blue = blue;
    }

    /// <summary>Null when a target curve has no table.</summary>
    public static MatrixTable8? Build(ToneCurveSet source, Matrix3 matrix, ToneCurveSet target)
    {
        if (
            CurveTables.Levels(target.Red) is not { } red
            || CurveTables.Levels(target.Green) is not { } green
            || CurveTables.Levels(target.Blue) is not { } blue
        )
            return null;

        var shares = new Vector128<float>[768];
        matrix.Apply(1f, 0f, 0f, out float rr, out float gr, out float br);
        matrix.Apply(0f, 1f, 0f, out float rg, out float gg, out float bg);
        matrix.Apply(0f, 0f, 1f, out float rb, out float gb, out float bb);
        for (int level = 0; level < 256; level++)
        {
            float unit = level / 255f;
            float r = source.Red.ToLinear(unit),
                g = source.Green.ToLinear(unit),
                b = source.Blue.ToLinear(unit);
            shares[level] = Vector128.Create(rr * r, gr * r, br * r, 0f);
            shares[256 + level] = Vector128.Create(rg * g, gg * g, bg * g, 0f);
            shares[512 + level] = Vector128.Create(rb * b, gb * b, bb * b, 0f);
        }
        return new MatrixTable8(shares, red, green, blue);
    }

    /// <summary>Converts the colour of 8-bit pixels; a byte that no order names is left alone.</summary>
    public void Transform(
        ReadOnlySpan<byte> source,
        int sourceStride,
        ReadOnlySpan<int> sourceOrder,
        Span<byte> destination,
        int targetStride,
        ReadOnlySpan<int> targetOrder,
        int pixelCount
    )
    {
        (int sr, int sg, int sb) = (sourceOrder[0], sourceOrder[1], sourceOrder[2]);
        (int tr, int tg, int tb) = (targetOrder[0], targetOrder[1], targetOrder[2]);
        ReadOnlySpan<Vector128<float>> shares = _shares;
        CurveLevels8 red = _red,
            green = _green,
            blue = _blue;
        for (int pixel = 0; pixel < pixelCount; pixel++)
        {
            ReadOnlySpan<byte> from = source.Slice(pixel * sourceStride, sourceStride);
            Vector128<float> linear = shares[from[sr]] + shares[256 + from[sg]] + shares[512 + from[sb]];
            Span<byte> to = destination.Slice(pixel * targetStride, targetStride);
            (to[tr], to[tg], to[tb]) = CurveLevels8.At(red, green, blue, linear);
        }
    }
}
