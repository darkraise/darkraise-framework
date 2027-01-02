using Darkraise.AotTests.Simd;
using Darkraise.Imaging.Codecs.Heif;
using Darkraise.Imaging.Pixels;

namespace Darkraise.AotTests.Modules;

// The steps of the HEIF layer's YUV-to-RGB conversion against their scalar bodies: every width must give the scalar bits and keep to its
// rows, on rows of every length up to two 256-bit steps past a tail, at 8 and 16-bit output.
internal static partial class SimdChecks
{
    private const string HeifModule = "Imaging/Codecs/Heif";

    private static readonly SimdWidth[] HeifWidths = [SimdWidth.Scalar, SimdWidth.V128, SimdWidth.V256];

    private static void RegisterHeif(List<Check> checks)
    {
        checks.Add(new(HeifModule, "simd YuvToRgb.MatrixRow", HeifMatrixRow));
        checks.Add(new(HeifModule, "simd YuvToRgb.LoadSamples", HeifLoadSamples));
        checks.Add(new(HeifModule, "simd YuvToRgb.UpsampleRow", HeifUpsampleRow));
        checks.Add(new(HeifModule, "simd YuvToRgb.StoreBytes", HeifStoreBytes));
    }

    // Samples below, at and above the luma depth, some of them over its maximum.
    private static void HeifLoadSamples(CheckContext context)
    {
        Random random = context.Random(2602);
        for (int trial = 0; trial < 120; trial++)
        {
            int n = 1 + (trial % 40);
            var scale = new SampleScale((trial % 5) - 2, 255 << (trial % 3 * 2), 16 * (trial % 2), 219);
            ushort[] samples = new ushort[n + 3];
            for (int i = 0; i < samples.Length; i++)
                samples[i] = (ushort)random.Next(i % 5 == 0 ? 65536 : 300);
            HeifAgree<float>(context, "YuvToRgb.LoadSamples", n, (width, o) => YuvToRgb.LoadSamples(width, samples, o, scale));
        }
    }

    // Every start and length over images of an odd and an even width, so each edge falls everywhere in a step.
    private static void HeifUpsampleRow(CheckContext context)
    {
        Random random = context.Random(2603);
        foreach (int imageWidth in (int[])[1, 2, 37, 38, 52])
        {
            int chroma = (imageWidth + 1) / 2;
            float[] near = Floats(random, chroma, -0.6f, 0.6f);
            float[] next = Floats(random, chroma, -0.6f, 0.6f);
            for (int x0 = 0; x0 < imageWidth; x0++)
            {
                int start = x0;
                int first = Math.Max((x0 >> 1) - 1, 0);
                for (int n = 1; n <= imageWidth - x0; n++)
                {
                    int count = Math.Min(((x0 + n - 1) >> 1) + 2, chroma) - first;
                    HeifAgree<float>(
                        context,
                        "YuvToRgb.UpsampleRow",
                        n,
                        (width, o) =>
                            YuvToRgb.UpsampleRow(
                                width,
                                near.AsSpan(first, count),
                                next.AsSpan(first, count),
                                start,
                                imageWidth,
                                o
                            )
                    );
                }
            }
        }
    }

    private static void HeifStoreBytes(CheckContext context)
    {
        Random random = context.Random(2604);
        for (int n = 1; n <= 40; n++)
        {
            ushort[][] rows = new ushort[4][];
            for (int c = 0; c < 4; c++)
                rows[c] = Array.ConvertAll(new ushort[n], _ => (ushort)random.Next(256));
            foreach (bool alpha in (bool[])[false, true])
            {
                HeifAgree<byte>(
                    context,
                    "YuvToRgb.StoreBytes",
                    n * (alpha ? 4 : 3),
                    (width, o) => YuvToRgb.StoreBytes(width, rows[0], rows[1], rows[2], alpha ? rows[3] : [], o)
                );
            }
        }
    }

    private delegate void HeifRow<T>(SimdWidth width, Span<T> output);

    private static void HeifAgree<T>(CheckContext context, string name, int length, HeifRow<T> run)
        where T : unmanaged
    {
        T[]? scalar = null;
        foreach (SimdWidth width in HeifWidths)
        {
            Guarded<T> output = Guarded<T>.Zeroed(length);
            run(width, output.Body);
            SimdHarness.Intact(context, name, width, output);
            scalar ??= output.Body.ToArray();
            SimdHarness.Agree<T>(context, name, width, scalar, output.Body, NaNRule.BitExact);
        }
    }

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
