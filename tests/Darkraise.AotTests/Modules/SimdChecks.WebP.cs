using System.Runtime.InteropServices;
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
        checks.Add(new(WebPModule, "simd Vp8EncDsp.ITransform", Vp8EncInverse));
        checks.Add(new(WebPModule, "simd Vp8EncDsp.FTransform", Vp8EncForward));
        checks.Add(new(WebPModule, "simd Vp8EncDsp.TDisto4x4", Vp8EncTexture));
        checks.Add(new(WebPModule, "simd Vp8EncDsp.GetSSE", Vp8EncSquaredError));
        checks.Add(new(WebPModule, "simd Vp8EncDsp.NonZero", Vp8EncNonZero));
        checks.Add(new(WebPModule, "simd Vp8EncDsp.QuantizeBlock", Vp8EncQuantize));
        checks.Add(new(WebPModule, "simd Vp8LTransforms.PredictRun", Vp8LPredict));
        checks.Add(new(WebPModule, "simd Vp8LTransforms.AddGreenToBlueAndRed", Vp8LAddGreen));
        checks.Add(new(WebPModule, "simd Vp8LTransforms.ColorRun", Vp8LColor));
        checks.Add(new(WebPModule, "simd Vp8Upsampler.UpsampleLinePair", Vp8Upsample));
        checks.Add(new(WebPModule, "simd Vp8EncDsp.FTransform2", Vp8EncForwardPair));
        checks.Add(new(WebPModule, "simd Vp8EncDsp.ITransform2", Vp8EncInversePair));
        checks.Add(new(WebPModule, "simd Vp8EncDsp.TryPair", Vp8EncTwoModes));
        checks.Add(new(WebPModule, "simd Vp8EncDsp.Texture", Vp8EncWeightedTexture));
        checks.Add(new(WebPModule, "simd Vp8EncDsp.ClippedLevels", Vp8EncClippedLevels));
        checks.Add(new(WebPModule, "simd Vp8EncDsp.TrueMotion", Vp8EncTrueMotion));
        checks.Add(new(WebPModule, "simd Vp8LPredictorEncoder.PredictorSub", Vp8LResiduals));
        checks.Add(new(WebPModule, "simd Vp8LPredictorEncoder.CountTransformed", Vp8LColorCounts));
        checks.Add(new(WebPModule, "simd Vp8LEntropy.CombinedShannonEntropy", Vp8LCombinedEntropy));
        checks.Add(new(WebPModule, "simd Vp8LEntropy.GetEntropyUnrefined", Vp8LRuns));
        checks.Add(new(WebPModule, "simd Vp8LEntropy.AddVector", Vp8LAddedCounts));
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

    private static void Vp8FilterRows(CheckContext context, bool six)
    {
        var random = new Random(six ? 1405 : 1410);
        for (int trial = 0; trial < 256; trial++)
        {
            int size = trial % 2 == 0 ? 8 : 16;
            byte[] start = new byte[((size - 1) * WebPStride) + 8];
            for (int i = 0; i < start.Length; i++)
                start[i] = (byte)(trial % 8 == 7 ? random.Next(256) : 120 + random.Next(1 + (trial % 40)));
            int thresh = random.Next(0, 130);
            int ithresh = random.Next(0, 64);
            int hevThresh = trial % 3;
            WebPPaths(
                context,
                "Vp8Dsp.FilterRows",
                start,
                (path, buffer) =>
                {
                    if (path == 1)
                        Vp8Dsp.FilterRowsV128(buffer, default, 4, WebPStride, size, thresh, ithresh, hevThresh, six);
                    else if (path == 0 && six)
                        Vp8Dsp.FilterLoop26Scalar(buffer, 4, 1, WebPStride, size, thresh, ithresh, hevThresh);
                    else if (path == 0)
                        Vp8Dsp.FilterLoop24Scalar(buffer, 4, 1, WebPStride, size, thresh, ithresh, hevThresh);
                    else if (six)
                        Vp8Dsp.FilterLoop26(buffer, 4, 1, WebPStride, size, thresh, ithresh, hevThresh);
                    else
                        Vp8Dsp.FilterLoop24(buffer, 4, 1, WebPStride, size, thresh, ithresh, hevThresh);
                }
            );
        }
    }

    private static short[] Vp8Coefficients(Random random, int trial)
    {
        short[] input = new short[16];
        for (int i = 0; i < 16; i++)
            input[i] = (trial % 4) switch
            {
                0 => (short)random.Next(short.MinValue, short.MaxValue + 1),
                1 => (short)(random.Next(3) == 0 ? random.Next(-60, 61) : 0),
                2 => random.Next(2) == 0 ? short.MinValue : short.MaxValue,
                _ => (short)random.Next(-2048, 2048),
            };
        return input;
    }

    private static byte[] Vp8Block(Random random, int trial)
    {
        byte[] block = new byte[(3 * Vp8EncDsp.Bps) + 4];
        for (int i = 0; i < block.Length; i++)
            block[i] = (byte)(trial % 3 == 0 ? random.Next(2) * 255 : random.Next(256));
        return block;
    }

    private static void Vp8EncInverse(CheckContext context)
    {
        var random = new Random(1406);
        for (int trial = 0; trial < 2_000; trial++)
        {
            short[] input = Vp8Coefficients(random, trial);
            byte[] reference = Vp8Block(random, trial);
            WebPPaths(
                context,
                "Vp8EncDsp.ITransform",
                new byte[reference.Length],
                (path, buffer) =>
                {
                    if (path == 0)
                        Vp8EncDsp.ITransformOneScalar(reference, input, buffer);
                    else if (path == 1)
                        Vp8EncDsp.ITransformOneV128(reference, input, buffer);
                    else
                        Vp8EncDsp.ITransform(reference, input, buffer, doTwo: false);
                }
            );
        }
    }

    private static void Vp8EncForward(CheckContext context)
    {
        var random = new Random(1407);
        for (int trial = 0; trial < 2_000; trial++)
        {
            byte[] source = Vp8Block(random, trial);
            byte[] reference = Vp8Block(random, trial);
            WebPPaths(
                context,
                "Vp8EncDsp.FTransform",
                new byte[32],
                (path, buffer) =>
                {
                    Span<short> output = MemoryMarshal.Cast<byte, short>(buffer);
                    if (path == 0)
                        Vp8EncDsp.FTransformScalar(source, reference, output);
                    else if (path == 1)
                        Vp8EncDsp.FTransformV128(source, reference, output);
                    else
                        Vp8EncDsp.FTransform(source, reference, output);
                }
            );
        }
    }

    private static void Vp8EncTexture(CheckContext context)
    {
        var random = new Random(1408);
        ushort[] weights = [38, 32, 20, 9, 32, 28, 17, 7, 20, 17, 10, 4, 9, 7, 4, 2];
        for (int trial = 0; trial < 2_000; trial++)
        {
            byte[] a = Vp8Block(random, trial);
            byte[] b = Vp8Block(random, trial + 1);
            int expected = Vp8EncDsp.TDisto4x4Scalar(a, b, weights);
            context.Require(
                Vp8EncDsp.TDisto4x4V128(a, b, weights) == expected && Vp8EncDsp.TDisto4x4(a, b, weights) == expected,
                "Vp8EncDsp.TDisto4x4 differs from Scalar"
            );
        }
    }

    private static void Vp8EncSquaredError(CheckContext context)
    {
        var random = new Random(1411);
        byte[] a = new byte[16 * Vp8EncDsp.Bps];
        byte[] b = new byte[a.Length];
        for (int trial = 0; trial < 500; trial++)
        {
            random.NextBytes(a);
            random.NextBytes(b);
            if (trial == 0)
            {
                Array.Clear(a);
                Array.Fill(b, (byte)255);
            }
            foreach ((int w, int h) in new[] { (16, 16), (16, 8), (8, 8), (4, 4) })
            {
                int expected = Vp8EncDsp.GetSSEScalar(a, b, w, h);
                context.Require(
                    Vp8EncDsp.GetSSEV128(a, b, w, h) == expected && Vp8EncDsp.GetSSE(a, b, w, h) == expected,
                    $"Vp8EncDsp.GetSSE differs from Scalar at {w}x{h}"
                );
            }
        }
    }

    private static void Vp8EncNonZero(CheckContext context)
    {
        var random = new Random(1412);
        for (int trial = 0; trial < 2_000; trial++)
        {
            short[] levels = Vp8Coefficients(random, trial);
            uint expected = 0;
            for (int i = 0; i < 16; i++)
                expected |= levels[i] != 0 ? 1u << i : 0;
            context.Require(Vp8EncDsp.NonZero(levels) == expected, "Vp8EncDsp.NonZero differs from plain code");
        }
    }

    private static void Vp8EncQuantize(CheckContext context)
    {
        var random = new Random(1409);
        for (int trial = 0; trial < 4_000; trial++)
        {
            Vp8Matrix matrix = Vp8EncMatrix(random, trial);
            short[] input = Vp8Coefficients(random, trial);
            byte[] start = new byte[66];
            MemoryMarshal.AsBytes(input.AsSpan()).CopyTo(start);
            WebPPaths(
                context,
                "Vp8EncDsp.QuantizeBlock",
                start,
                (path, buffer) =>
                {
                    Span<short> both = MemoryMarshal.Cast<byte, short>(buffer);
                    int any = path switch
                    {
                        0 => Vp8EncDsp.QuantizeBlockScalar(both[..16], both.Slice(16, 16), matrix),
                        1 => Vp8EncDsp.QuantizeBlockV128(both[..16], both.Slice(16, 16), matrix),
                        _ => Vp8EncDsp.QuantizeBlock(both[..16], both.Slice(16, 16), matrix),
                    };
                    both[32] = (short)any;
                }
            );
        }
    }

    private static Vp8Matrix Vp8EncMatrix(Random random, int trial)
    {
        var matrix = new Vp8Matrix();
        for (int i = 0; i < 16; i++)
        {
            int q = random.Next(4, trial % 2 == 0 ? 158 : 40);
            matrix.Q[i] = (ushort)q;
            matrix.IQ[i] = (ushort)((1 << Vp8EncDsp.QFix) / q);
            matrix.Bias[i] = (uint)random.Next(96, 128) << (Vp8EncDsp.QFix - 8);
            matrix.ZThresh[i] = ((1u << Vp8EncDsp.QFix) - 1 - matrix.Bias[i]) / matrix.IQ[i];
            matrix.Sharpen[i] = (ushort)random.Next(0, 30);
        }
        return matrix;
    }

    // Two blocks beside one another, and room for the eight samples of their last row.
    private static byte[] Vp8TwoBlocks(Random random, int trial) => [.. Vp8Block(random, trial), 1, 2, 3, 4];

    private static void Vp8EncForwardPair(CheckContext context)
    {
        var random = new Random(1416);
        for (int trial = 0; trial < 2_000; trial++)
        {
            byte[] source = Vp8TwoBlocks(random, trial);
            byte[] reference = Vp8TwoBlocks(random, trial / 2);
            WebPPaths(
                context,
                "Vp8EncDsp.FTransform2",
                new byte[64],
                (path, buffer) =>
                {
                    Span<short> output = MemoryMarshal.Cast<byte, short>(buffer);
                    if (path == 1)
                        Vp8EncDsp.FTransform2V128(source, reference, output);
                    else if (path == 2)
                        Vp8EncDsp.FTransform2(source, reference, output);
                    else
                    {
                        Vp8EncDsp.FTransformScalar(source, reference, output);
                        Vp8EncDsp.FTransformScalar(source.AsSpan(4), reference.AsSpan(4), output[16..]);
                    }
                }
            );
        }
    }

    // The coefficients are those an encoder makes, which are all that 16 bits are enough for.
    private static void Vp8EncInversePair(CheckContext context)
    {
        var random = new Random(1417);
        for (int trial = 0; trial < 2_000; trial++)
        {
            byte[] reference = Vp8TwoBlocks(random, trial);
            byte[] source = Vp8TwoBlocks(random, trial / 2);
            Vp8Matrix matrix = Vp8EncMatrix(random, trial);
            short[] input = new short[32];
            short[] levels = new short[16];
            for (int side = 0; side < 2; side++)
            {
                Span<short> block = input.AsSpan(16 * side, 16);
                Vp8EncDsp.FTransformScalar(source.AsSpan(4 * side), reference.AsSpan(4 * side), block);
                Vp8EncDsp.QuantizeBlockScalar(block, levels, matrix);
            }

            WebPPaths(
                context,
                "Vp8EncDsp.ITransform2",
                new byte[reference.Length],
                (path, buffer) =>
                {
                    if (path == 1)
                        Vp8EncDsp.ITransform2V128(reference, input, buffer);
                    else if (path == 2)
                        Vp8EncDsp.ITransform(reference, input, buffer, doTwo: true);
                    else
                    {
                        Vp8EncDsp.ITransformOneScalar(reference, input, buffer);
                        Vp8EncDsp.ITransformOneScalar(reference.AsSpan(4), input.AsSpan(16), buffer[4..]);
                    }
                }
            );
        }
    }

    // A flat block has the texture of its first coefficient alone, 16 times the sample at the first weight.
    private static void Vp8EncWeightedTexture(CheckContext context)
    {
        var random = new Random(1426);
        ushort[] weights = [38, 32, 20, 9, 32, 28, 17, 7, 20, 17, 10, 4, 9, 7, 4, 2];
        for (int trial = 0; trial < 1_000; trial++)
        {
            byte[] a = Vp8Block(random, trial);
            byte[] b = Vp8Block(random, trial + 1);
            byte[] flat = new byte[a.Length];
            Array.Fill(flat, (byte)trial);
            context.Require(
                Vp8EncDsp.Texture(flat, weights) == 16 * 38 * (byte)trial
                    && Math.Abs(Vp8EncDsp.Texture(a, weights) - Vp8EncDsp.Texture(b, weights)) >> 5
                        == Vp8EncDsp.TDisto4x4Scalar(a, b, weights),
                "Vp8EncDsp.Texture differs from Scalar"
            );
        }
    }

    private static void Vp8EncTwoModes(CheckContext context)
    {
        var random = new Random(1418);
        ushort[] weights = [38, 32, 20, 9, 32, 28, 17, 7, 20, 17, 10, 4, 9, 7, 4, 2];
        short[] levels = new short[32];
        short[] coefficients = new short[16];
        short[] expectedLevels = new short[16];
        byte[] rebuilt = new byte[(3 * Vp8EncDsp.Bps) + 8];
        byte[] expected = new byte[(3 * Vp8EncDsp.Bps) + 4];
        for (int trial = 0; trial < 2_000; trial++)
        {
            byte[] source = Vp8Block(random, trial);
            byte[][] predictions = [Vp8Block(random, trial / 2), Vp8Block(random, trial + 1)];
            Vp8Matrix matrix = Vp8EncMatrix(random, trial);
            bool texture = trial % 4 != 0;
            Vp8EncDsp.TryPair(
                source,
                predictions[0],
                predictions[1],
                matrix,
                texture ? Vp8EncDsp.Texture(source, weights) : 0,
                texture ? weights : default,
                levels,
                rebuilt,
                out Vp8EncDsp.Trial first,
                out Vp8EncDsp.Trial second
            );
            for (int side = 0; side < 2; side++)
            {
                Vp8EncDsp.FTransformScalar(source, predictions[side], coefficients);
                int any = Vp8EncDsp.QuantizeBlockScalar(coefficients, expectedLevels, matrix);
                Vp8EncDsp.ITransformOneScalar(predictions[side], coefficients, expected);
                bool same = levels.AsSpan(16 * side, 16).SequenceEqual(expectedLevels);
                for (int y = 0; y < 4; y++)
                    same &= rebuilt
                        .AsSpan((y * Vp8EncDsp.Bps) + (4 * side), 4)
                        .SequenceEqual(expected.AsSpan(y * Vp8EncDsp.Bps, 4));
                var trialExpected = new Vp8EncDsp.Trial(
                    any,
                    Vp8EncDsp.GetSSEScalar(source, expected, 4, 4),
                    texture ? Vp8EncDsp.TDisto4x4Scalar(source, expected, weights) : 0
                );
                context.Require(
                    same && (side == 0 ? first : second) == trialExpected,
                    "Vp8EncDsp.TryPair differs from one mode at a time"
                );
            }
        }
    }

    private static void Vp8EncClippedLevels(CheckContext context)
    {
        var random = new Random(1419);
        for (int trial = 0; trial < 2_000; trial++)
        {
            byte[] start = MemoryMarshal.AsBytes(Vp8Coefficients(random, trial).AsSpan()).ToArray();
            WebPPaths(
                context,
                "Vp8EncDsp.ClippedLevels",
                start,
                (path, buffer) =>
                {
                    Span<short> levels = MemoryMarshal.Cast<byte, short>(buffer);
                    if (path == 0)
                        Vp8EncDsp.ClippedLevelsScalar(levels);
                    else
                        Vp8EncDsp.ClippedLevelsV128(levels);
                }
            );
        }
    }

    private static void Vp8EncTrueMotion(CheckContext context)
    {
        var random = new Random(1420);
        for (int trial = 0; trial < 1_000; trial++)
        {
            int size = trial % 2 == 0 ? 8 : 16;
            byte[] left = new byte[size + 1];
            byte[] top = new byte[size];
            random.NextBytes(left);
            random.NextBytes(top);
            WebPPaths(
                context,
                "Vp8EncDsp.TrueMotion",
                new byte[((size - 1) * Vp8EncDsp.Bps) + size],
                (path, buffer) =>
                {
                    if (path != 0)
                    {
                        Vp8EncDsp.TrueMotionV128(buffer, left, top);
                        return;
                    }

                    for (int y = 0; y < size; y++)
                    for (int x = 0; x < size; x++)
                        buffer[(y * Vp8EncDsp.Bps) + x] = (byte)Math.Clamp(top[x] + left[y + 1] - left[0], 0, 255);
                }
            );
        }
    }

    // One pixel at a time is the scalar body.
    private static void Vp8LResiduals(CheckContext context)
    {
        var random = new Random(1421);
        const int width = 40;
        for (int trial = 0; trial < 1_400; trial++)
        {
            int mode = trial % 14;
            int from = random.Next(1, width - 1);
            int count = random.Next(1, width - from);
            uint[] rows = Vp8LPixels(random, trial / 14, 2 * width);
            WebPPaths(
                context,
                "Vp8LPredictorEncoder.PredictorSub",
                new byte[4 * count],
                (path, buffer) =>
                {
                    Span<uint> output = MemoryMarshal.Cast<byte, uint>(buffer);
                    if (path != 0)
                        Vp8LPredictorEncoder.PredictorSub(mode, rows, width + from, from, count, output);
                    else
                        for (int x = 0; x < count; x++)
                            Vp8LPredictorEncoder.PredictorSub(mode, rows, width + from + x, from + x, 1, output[x..]);
                }
            );
        }
    }

    private static void Vp8LColorCounts(CheckContext context)
    {
        var random = new Random(1422);
        for (int trial = 0; trial < 1_000; trial++)
        {
            uint[] pixels = Vp8LPixels(random, trial, trial % 40);
            var multipliers = new Vp8LPredictorEncoder.Multipliers(
                (byte)random.Next(256),
                (byte)random.Next(256),
                (byte)(trial % 5 == 0 ? 128 : random.Next(256))
            );
            WebPPaths(
                context,
                "Vp8LPredictorEncoder.CountTransformed",
                new byte[4 * 256],
                (path, buffer) =>
                {
                    Span<uint> counts = MemoryMarshal.Cast<byte, uint>(buffer);
                    if (path != 0)
                        Vp8LPredictorEncoder.CountTransformed(pixels, multipliers, trial % 2 == 0, counts);
                    else
                        for (int x = 0; x < pixels.Length; x++)
                            Vp8LPredictorEncoder.CountTransformed(pixels.AsSpan(x, 1), multipliers, trial % 2 == 0, counts);
                }
            );
        }
    }

    // Counts with runs of one value and many zeros, as histograms have.
    private static uint[] Vp8LCounts(Random random, int length)
    {
        uint[] counts = new uint[length];
        for (int i = 0; i < length; )
        {
            uint value = random.Next(3) == 0 ? 0 : (uint)random.Next(1, 1 << random.Next(1, 18));
            for (int end = Math.Min(length, i + random.Next(1, 24)); i < end; i++)
                counts[i] = value;
        }
        return counts;
    }

    private static void Vp8LCombinedEntropy(CheckContext context)
    {
        var random = new Random(1423);
        for (int trial = 0; trial < 1_000; trial++)
        {
            uint[] x = Vp8LCounts(random, 256);
            uint[] y = Vp8LCounts(random, 256);
            uint[] sum = new uint[256];
            for (int i = 0; i < sum.Length; i++)
                sum[i] = x[i] + y[i];
            context.Require(
                Vp8LEntropy.CombinedShannonEntropy(x, y)
                    == Vp8LEntropy.ShannonEntropy(x, 256) + Vp8LEntropy.ShannonEntropy(sum, 256),
                "Vp8LEntropy.CombinedShannonEntropy differs from plain code"
            );
        }
    }

    private static void Vp8LRuns(CheckContext context)
    {
        var random = new Random(1424);
        for (int trial = 0; trial < 2_000; trial++)
        {
            int length = random.Next(1, 300);
            uint[] x = Vp8LCounts(random, length);
            Vp8LEntropy.BitsEntropyUnrefined(x, length, out Vp8LBitEntropy entropy);
            var streaks = default(Vp8LStreaks);
            for (int start = 0; start < length; )
            {
                int end = start;
                while (end < length && x[end] == x[start])
                    end++;
                int run = end - start;
                bool isLong = run > 3;
                if (x[start] != 0)
                {
                    entropy.NonzeroCode = (uint)start;
                    streaks.Counts1 += isLong ? 1 : 0;
                    streaks.Streaks10 += isLong ? 0 : run;
                    streaks.Streaks11 += isLong ? run : 0;
                }
                else
                {
                    streaks.Counts0 += isLong ? 1 : 0;
                    streaks.Streaks00 += isLong ? 0 : run;
                    streaks.Streaks01 += isLong ? run : 0;
                }
                start = end;
            }

            Vp8LEntropy.GetEntropyUnrefined(x, length, out Vp8LBitEntropy actual, out Vp8LStreaks actualStreaks);
            context.Require(
                (actual.Entropy, actual.Sum, actual.Nonzeros, actual.MaxVal, actual.NonzeroCode)
                    == (entropy.Entropy, entropy.Sum, entropy.Nonzeros, entropy.MaxVal, entropy.NonzeroCode)
                    && (actualStreaks.Counts0, actualStreaks.Counts1, actualStreaks.Streaks00, actualStreaks.Streaks01)
                        == (streaks.Counts0, streaks.Counts1, streaks.Streaks00, streaks.Streaks01)
                    && (actualStreaks.Streaks10, actualStreaks.Streaks11) == (streaks.Streaks10, streaks.Streaks11),
                "Vp8LEntropy.GetEntropyUnrefined differs from plain code"
            );
        }
    }

    private static void Vp8LAddedCounts(CheckContext context)
    {
        var random = new Random(1425);
        for (int length = 0; length < 300; length++)
        {
            uint[] a = Vp8LCounts(random, length);
            uint[] b = Vp8LCounts(random, length);
            WebPPaths(
                context,
                "Vp8LEntropy.AddVector",
                new byte[4 * length],
                (path, buffer) =>
                {
                    Span<uint> sums = MemoryMarshal.Cast<byte, uint>(buffer);
                    if (path != 0)
                        Vp8LEntropy.AddVector(a, b, sums, length);
                    else
                        for (int i = 0; i < length; i++)
                            sums[i] = a[i] + b[i];
                }
            );
        }
    }

    private static uint[] Vp8LPixels(Random random, int trial, int count)
    {
        uint[] pixels = new uint[count];
        random.NextBytes(MemoryMarshal.AsBytes(pixels.AsSpan()));
        if (trial % 3 == 0)
            for (int i = 0; i < count; i++)
                pixels[i] &= 0x03030303;
        return pixels;
    }

    private static void Vp8LPredict(CheckContext context)
    {
        var random = new Random(1413);
        const int width = 40;
        for (int trial = 0; trial < 1_600; trial++)
        {
            int mode = trial % 16;
            int from = random.Next(1, width);
            int count = random.Next(1, width - from + 1);
            uint[] input = Vp8LPixels(random, trial / 16, count);
            WebPPaths(
                context,
                "Vp8LTransforms.PredictRun",
                MemoryMarshal.AsBytes(Vp8LPixels(random, trial / 16, 2 * width).AsSpan()).ToArray(),
                (path, buffer) =>
                {
                    uint[] rows = MemoryMarshal.Cast<byte, uint>(buffer).ToArray();
                    if (path == 0)
                        Vp8LTransforms.PredictRunScalar(mode, input, 0, rows, width + from, width, count);
                    else if (path == 1)
                        Vp8LTransforms.PredictRunV128(mode, input, 0, rows, width + from, width, count);
                    else
                        Vp8LTransforms.PredictRun(mode, input, 0, rows, width + from, width, count);
                    MemoryMarshal.AsBytes(rows.AsSpan()).CopyTo(buffer);
                }
            );
        }
    }

    private static void Vp8LAddGreen(CheckContext context)
    {
        var random = new Random(1414);
        for (int count = 0; count < 40; count++)
        {
            uint[] input = Vp8LPixels(random, count, count);
            WebPPaths(
                context,
                "Vp8LTransforms.AddGreenToBlueAndRed",
                new byte[4 * count],
                (path, buffer) =>
                {
                    uint[] output = new uint[count];
                    if (path == 0)
                        Vp8LTransforms.AddGreenToBlueAndRedScalar(input, 0, count, output, 0);
                    else if (path == 1)
                        Vp8LTransforms.AddGreenToBlueAndRedV128(input, 0, count, output, 0);
                    else
                        Vp8LTransforms.AddGreenToBlueAndRed(input, 0, count, output, 0);
                    MemoryMarshal.AsBytes(output.AsSpan()).CopyTo(buffer);
                }
            );
        }
    }

    private static void Vp8LColor(CheckContext context)
    {
        var random = new Random(1415);
        for (int trial = 0; trial < 1_000; trial++)
        {
            int count = trial % 40;
            uint[] input = Vp8LPixels(random, trial, count);
            uint code = trial % 5 == 0 ? 0x00808080 : (uint)random.Next(1 << 24);
            WebPPaths(
                context,
                "Vp8LTransforms.ColorRun",
                new byte[4 * count],
                (path, buffer) =>
                {
                    uint[] output = new uint[count];
                    if (path == 0)
                        Vp8LTransforms.ColorRunScalar(code, input, 0, output, 0, count);
                    else if (path == 1)
                        Vp8LTransforms.ColorRunV128(code, input, 0, output, 0, count);
                    else
                        Vp8LTransforms.ColorRun(code, input, 0, output, 0, count);
                    MemoryMarshal.AsBytes(output.AsSpan()).CopyTo(buffer);
                }
            );
        }
    }

    private static void Vp8ComplexFilter(CheckContext context, bool six)
    {
        Vp8FilterRows(context, six);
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
