using Darkraise.AotTests.Simd;
using Darkraise.Imaging.Pixels;
using Darkraise.Ocr.Network;

namespace Darkraise.AotTests.Modules;

internal static partial class SimdChecks
{
    private const string OcrModule = "Ocr";

    private static void RegisterOcr(List<Check> checks) => checks.Add(new(OcrModule, "simd DotProduct.Of", OcrProductsAgree));

    private static void OcrProductsAgree(CheckContext context)
    {
        OcrBytesAgree(context);
        OcrFloatsAgree(context);
    }

    private static void OcrBytesAgree(CheckContext context)
    {
        Random random = context.Random(73);
        foreach (int length in SimdHarness.Lengths(16))
        {
            sbyte[] a = SimdHarness.Integers<sbyte>(random, length),
                b = SimdHarness.Integers<sbyte>(random, length);
            foreach (SimdWidth width in SimdHarness.Widths)
                SimdHarness.Agree<int>(
                    context,
                    $"DotProduct.Of {length} bytes",
                    width,
                    [DotProduct.Of(a, b, SimdWidth.Scalar)],
                    [DotProduct.Of(a, b, width)],
                    NaNRule.BitExact
                );
        }
    }

    private static void OcrFloatsAgree(CheckContext context)
    {
        Random random = context.Random(74);
        foreach (int length in SimdHarness.Lengths(16))
        {
            foreach (bool mixed in (bool[])[false, true])
            {
                float[] a = SimdHarness.Floats(random, length, mixed),
                    b = SimdHarness.Floats(random, length, mixed);
                foreach (SimdWidth width in SimdHarness.Widths)
                    SimdHarness.Agree<float>(
                        context,
                        $"DotProduct.Of {length} floats",
                        width,
                        [DotProduct.Of(a, b, SimdWidth.Scalar)],
                        [DotProduct.Of(a, b, width)],
                        NaNRule.NaNWhereScalarIsNaN
                    );
            }
        }
    }
}
