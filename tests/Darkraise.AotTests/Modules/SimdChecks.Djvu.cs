using Darkraise.AotTests.Simd;
using Darkraise.Documents.Djvu.Wavelets;

namespace Darkraise.AotTests.Modules;

// The wavelets of DjVu pictures: rows of samples side by side, which are taken eight at a time, give the bits of the same
// samples two apart, which are taken one by one.
internal static partial class SimdChecks
{
    private const string DjvuModule = "Documents/Djvu";

    private delegate void DjvuKernel(
        Span<short> row,
        ReadOnlySpan<short> before,
        ReadOnlySpan<short> after,
        ReadOnlySpan<short> before3,
        ReadOnlySpan<short> after3,
        int step
    );

    private static void RegisterDjvu(List<Check> checks)
    {
        checks.Add(new(DjvuModule, "simd WaveletTransform.Lift", context => DjvuAgree(context, "Lift", WaveletTransform.Lift)));
        checks.Add(
            new(DjvuModule, "simd WaveletTransform.Predict", context => DjvuAgree(context, "Predict", WaveletTransform.Predict))
        );
    }

    private static void DjvuAgree(CheckContext context, string label, DjvuKernel kernel)
    {
        Random random = context.Random(72);
        for (int length = 0; length <= 34; length++)
        {
            for (int trial = 0; trial < 8; trial++)
            {
                short[][] rows = [.. Enumerable.Range(0, 5).Select(_ => SimdHarness.Integers<short>(random, length))];
                short[][] apart = [.. rows.Select(Spread)];
                kernel(apart[0], apart[1], apart[2], apart[3], apart[4], 2);
                kernel(rows[0], rows[1], rows[2], rows[3], rows[4], 1);
                context.Require(Spread(rows[0]).AsSpan().SequenceEqual(apart[0]), $"{label}: a row of {length} differs");
            }
        }
    }

    private static short[] Spread(short[] row)
    {
        short[] apart = new short[row.Length * 2];
        for (int i = 0; i < row.Length; i++)
            apart[i * 2] = row[i];
        return apart;
    }
}
