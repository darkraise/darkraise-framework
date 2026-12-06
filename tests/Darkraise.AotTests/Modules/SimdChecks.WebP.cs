using Darkraise.AotTests.Simd;
using Darkraise.Imaging.Codecs.WebP;
using Darkraise.Imaging.Pixels;

namespace Darkraise.AotTests.Modules;

// The VP8 decode kernels against their scalar bodies on fixed inputs. No kernel has a 256-bit twin, so each check runs
// the scalar body, the 128-bit twin and the dispatcher.
internal static partial class SimdChecks
{
    private const string WebPModule = "Imaging/Codecs/WebP";
    private const int WebPStride = 40;

    private static void RegisterWebP(List<Check> checks)
    {
        checks.Add(new(WebPModule, "simd Vp8Dsp.Transform", Vp8Transform));
        checks.Add(new(WebPModule, "simd Vp8Dsp.SimpleVFilter16", Vp8SimpleFilter));
        checks.Add(new(WebPModule, "simd Vp8Dsp.FilterLoop26", c => Vp8ComplexFilter(c, six: true)));
        checks.Add(new(WebPModule, "simd Vp8Dsp.FilterLoop24", c => Vp8ComplexFilter(c, six: false)));
        checks.Add(new(WebPModule, "simd Vp8Upsampler.UpsampleLinePair", Vp8Upsample));
    }

    // Path 0 is the scalar body, 1 the 128-bit twin, 2 the dispatcher; each runs on a guarded copy of start, must keep
    // inside it and give the scalar bytes.
    private static void WebPPaths(CheckContext context, string label, byte[] start, Action<int, Span<byte>> run)
    {
        byte[][] results = new byte[3][];
        for (int path = 0; path < 3; path++)
        {
            Guarded<byte> buffer = Guarded<byte>.Copy(start);
            run(path, buffer.Body);
            SimdWidth width = path switch
            {
                0 => SimdWidth.Scalar,
                1 => SimdWidth.V128,
                _ => SimdSupport.Detected,
            };
            SimdHarness.Intact(context, label, width, buffer);
            results[path] = buffer.Body.ToArray();
        }
        SimdHarness.Agree<byte>(context, label, SimdWidth.V128, results[0], results[1], NaNRule.BitExact);
        SimdHarness.Agree<byte>(context, label + " (dispatched)", SimdSupport.Detected, results[0], results[2], NaNRule.BitExact);
    }

    // The first blocks hold every coefficient at the short range's ends, the rest small or full-range values.
    private static void Vp8Transform(CheckContext context)
    {
        var random = new Random(1401);
        for (int block = 0; block < 64; block++)
        {
            short[] input = new short[16];
            for (int i = 0; i < 16; i++)
                input[i] = block switch
                {
                    0 => short.MaxValue,
                    1 => short.MinValue,
                    2 => (short)(i % 2 == 0 ? short.MaxValue : short.MinValue),
                    _ when block % 2 == 0 => (short)random.Next(-2048, 2048),
                    _ => (short)random.Next(short.MinValue, short.MaxValue + 1),
                };
            byte[] start = new byte[4 * Vp8Dsp.Bps];
            random.NextBytes(start);
            int dst = random.Next(Vp8Dsp.Bps - 3);
            WebPPaths(
                context,
                "Vp8Dsp.Transform",
                start,
                (path, buffer) =>
                {
                    if (path == 0)
                        Vp8Dsp.TransformScalar(input, buffer, dst);
                    else if (path == 1)
                        Vp8Dsp.TransformV128(input, buffer, dst);
                    else
                        Vp8Dsp.Transform(input, buffer, dst);
                }
            );
        }
    }

    // Eight rows: a smooth surface with small steps, where most columns filter, or random bytes.
    private static byte[] Vp8Rows(Random random, int trial)
    {
        byte[] rows = new byte[8 * WebPStride];
        if (trial % 4 == 0)
        {
            random.NextBytes(rows);
            return rows;
        }
        int spread = 1 + trial % 23;
        int level = random.Next(256);
        for (int i = 0; i < rows.Length; i++)
            rows[i] = (byte)Math.Clamp(level + random.Next(-spread, spread + 1), 0, 255);
        return rows;
    }

    private static void Vp8SimpleFilter(CheckContext context)
    {
        var random = new Random(1402);
        for (int trial = 0; trial < 128; trial++)
        {
            byte[] start = Vp8Rows(random, trial);
            int at = 4 * WebPStride + random.Next(WebPStride - 15);
            int thresh = random.Next(0, 130);
            WebPPaths(
                context,
                "Vp8Dsp.SimpleVFilter16",
                start,
                (path, buffer) =>
                {
                    if (path == 0)
                        Vp8Dsp.SimpleVFilter16Scalar(buffer, at, WebPStride, thresh);
                    else if (path == 1)
                        Vp8Dsp.SimpleVFilter16V128(buffer, at, WebPStride, thresh);
                    else
                        Vp8Dsp.SimpleVFilter16(buffer, at, WebPStride, thresh);
                }
            );
        }
    }

    private static void Vp8ComplexFilter(CheckContext context, bool six)
    {
        var random = new Random(six ? 1403 : 1404);
        string label = six ? "Vp8Dsp.FilterLoop26" : "Vp8Dsp.FilterLoop24";
        for (int trial = 0; trial < 128; trial++)
        {
            byte[] start = Vp8Rows(random, trial);
            int size = trial % 2 == 0 ? 8 : 16;
            int at = 4 * WebPStride + random.Next(WebPStride - size + 1);
            int thresh = random.Next(0, 130);
            int ithresh = random.Next(0, 64);
            int hevThresh = trial % 3;
            WebPPaths(
                context,
                label,
                start,
                (path, buffer) =>
                {
                    if (six)
                    {
                        if (path == 0)
                            Vp8Dsp.FilterLoop26Scalar(buffer, at, WebPStride, 1, size, thresh, ithresh, hevThresh);
                        else if (path == 1)
                            Vp8Dsp.FilterLoop26V128(buffer, at, WebPStride, size, thresh, ithresh, hevThresh);
                        else
                            Vp8Dsp.FilterLoop26(buffer, at, WebPStride, 1, size, thresh, ithresh, hevThresh);
                    }
                    else if (path == 0)
                        Vp8Dsp.FilterLoop24Scalar(buffer, at, WebPStride, 1, size, thresh, ithresh, hevThresh);
                    else if (path == 1)
                        Vp8Dsp.FilterLoop24V128(buffer, at, WebPStride, size, thresh, ithresh, hevThresh);
                    else
                        Vp8Dsp.FilterLoop24(buffer, at, WebPStride, 1, size, thresh, ithresh, hevThresh);
                }
            );
        }
    }

    // Row pairs and lone top rows of 1 to 40 pixels: the top row's RGBA, then the bottom row's.
    private static void Vp8Upsample(CheckContext context)
    {
        var random = new Random(1405);
        for (int trial = 0; trial < 160; trial++)
        {
            int len = 1 + trial % 40;
            int uvLen = (len + 1) / 2;
            bool bottom = trial % 4 != 0;
            byte[] topY = new byte[len];
            byte[] bottomY = bottom ? new byte[len] : [];
            byte[] topU = new byte[uvLen];
            byte[] topV = new byte[uvLen];
            byte[] curU = new byte[uvLen];
            byte[] curV = new byte[uvLen];
            foreach (byte[] plane in new[] { topY, bottomY, topU, topV, curU, curV })
                random.NextBytes(plane);
            WebPPaths(
                context,
                "Vp8Upsampler.UpsampleLinePair",
                new byte[8 * len],
                (path, buffer) =>
                {
                    Span<byte> topDst = buffer[..(4 * len)];
                    Span<byte> bottomDst = bottom ? buffer[(4 * len)..] : default;
                    if (path == 0)
                        Vp8Upsampler.UpsampleLinePairScalar(topY, bottomY, topU, topV, curU, curV, topDst, bottomDst, len);
                    else if (path == 1)
                        Vp8Upsampler.UpsampleLinePairV128(topY, bottomY, topU, topV, curU, curV, topDst, bottomDst, len);
                    else
                        Vp8Upsampler.UpsampleLinePair(topY, bottomY, topU, topV, curU, curV, topDst, bottomDst, len);
                }
            );
        }
    }
}
