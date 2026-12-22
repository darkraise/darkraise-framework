using Darkraise.AotTests.Simd;
using Darkraise.Imaging.Codecs.Heif;
using Darkraise.Imaging.Pixels;

namespace Darkraise.AotTests.Modules;

// The HEIF layer's YUV-to-RGB matrix row against its scalar body: every width must give the scalar bits and keep to its
// rows, on rows of every length up to two 256-bit steps past a tail, at 8 and 16-bit output.
internal static partial class SimdChecks
{
    private const string HeifModule = "Imaging/Codecs/Heif";

    private static void RegisterHeif(List<Check> checks) => checks.Add(new(HeifModule, "simd YuvToRgb.MatrixRow", HeifMatrixRow));

    private static void HeifMatrixRow(CheckContext context)
    {
        var random = new Random(2601);
        MatrixCoefficients[] coefficients =
        [
            new(2 * (1 - 0.2126f), 2 * (1 - 0.0722f), 0.2126f * (1 - 0.2126f), 0.0722f * (1 - 0.0722f), 1 - 0.2126f - 0.0722f),
            new(2 * (1 - 0.299f), 2 * (1 - 0.114f), 0.299f * (1 - 0.299f), 0.114f * (1 - 0.114f), 1 - 0.299f - 0.114f),
            new(2 * (1 - 0.2627f), 2 * (1 - 0.0593f), 0.2627f * (1 - 0.2627f), 0.0593f * (1 - 0.0593f), 1 - 0.2627f - 0.0593f),
        ];
        for (int trial = 0; trial < 96; trial++)
        {
            int n = 1 + (trial % 40);
            MatrixCoefficients k = coefficients[trial % 3];
            float max = trial % 2 == 0 ? 255f : 65535f;
            float[] y = Floats(random, n, -0.1f, 1.1f);
            float[] cb = Floats(random, n, -0.6f, 0.6f);
            float[] cr = Floats(random, n, -0.6f, 0.6f);
            ushort[][] results = new ushort[4][];
            for (int path = 0; path < 4; path++)
            {
                Guarded<ushort> r = Guarded<ushort>.Zeroed(n);
                Guarded<ushort> g = Guarded<ushort>.Zeroed(n);
                Guarded<ushort> b = Guarded<ushort>.Zeroed(n);
                switch (path)
                {
                    case 0:
                        YuvToRgb.MatrixRowScalar(y, cb, cr, k, max, r.Body, g.Body, b.Body, 0);
                        break;
                    case 1:
                        YuvToRgb.MatrixRowV128(y, cb, cr, k, max, r.Body, g.Body, b.Body);
                        break;
                    case 2:
                        YuvToRgb.MatrixRowV256(y, cb, cr, k, max, r.Body, g.Body, b.Body);
                        break;
                    default:
                        YuvToRgb.MatrixRow(y, cb, cr, k, max, r.Body, g.Body, b.Body);
                        break;
                }

                SimdWidth width = path switch
                {
                    0 => SimdWidth.Scalar,
                    1 => SimdWidth.V128,
                    2 => SimdWidth.V256,
                    _ => SimdSupport.Detected,
                };
                SimdHarness.Intact(context, "YuvToRgb.MatrixRow R", width, r);
                SimdHarness.Intact(context, "YuvToRgb.MatrixRow G", width, g);
                SimdHarness.Intact(context, "YuvToRgb.MatrixRow B", width, b);
                results[path] = [.. r.Body, .. g.Body, .. b.Body];
            }

            SimdHarness.Agree<ushort>(context, "YuvToRgb.MatrixRow", SimdWidth.V128, results[0], results[1], NaNRule.BitExact);
            SimdHarness.Agree<ushort>(context, "YuvToRgb.MatrixRow", SimdWidth.V256, results[0], results[2], NaNRule.BitExact);
            SimdHarness.Agree<ushort>(
                context,
                "YuvToRgb.MatrixRow (dispatched)",
                SimdSupport.Detected,
                results[0],
                results[3],
                NaNRule.BitExact
            );
        }
    }

    private static float[] Floats(Random random, int count, float low, float high)
    {
        float[] values = new float[count];
        for (int i = 0; i < count; i++)
            values[i] = i % 7 == 0 ? (i % 2 == 0 ? low : high) : low + ((float)random.NextDouble() * (high - low));
        return values;
    }
}
