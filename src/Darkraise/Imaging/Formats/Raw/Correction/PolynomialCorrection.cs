using Darkraise.IO;

namespace Darkraise.Imaging.Formats.Raw.Correction;

/// <summary>MapPolynomial: a sample goes through a polynomial, evaluated once for each of the 65,536 values.</summary>
/// <param name="area">The samples touched.</param>
/// <param name="coefficients">The coefficients, the constant term first.</param>
/// <param name="top">What the polynomial's 1.0 is in samples: 65535, or 1 for stored samples.</param>
internal sealed class PolynomialCorrection(RawArea area, double[] coefficients, double top) : AreaCorrection(area)
{
    private const int Values = ushort.MaxValue + 1;

    public override long ExtraBytes(int width, int height, int channels) => Values * sizeof(ushort);

    public override RawPicture Apply(RawPicture picture, RawDecodeContext context)
    {
        ushort[] table = AllocationHook.Allocate<ushort>(Values);
        for (int value = 0; value < table.Length; value++)
        {
            double x = value / top;
            double sum = 0;
            for (int i = coefficients.Length - 1; i >= 0; i--)
                sum = sum * x + coefficients[i];
            table[value] = CorrectionRows.Clip((float)(sum * top));
        }

        TableCorrection.Map(picture, Area.Inside(picture), table, context);
        return picture;
    }
}
