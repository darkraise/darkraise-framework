using Darkraise.Imaging.Codecs.Avif.Av1.Coefficients;
using Darkraise.Imaging.Codecs.Avif.Av1.Decoding;
using Darkraise.Imaging.Codecs.Avif.Av1.Filters;
using Darkraise.Imaging.Codecs.Avif.Av1.Quant;
using Darkraise.Imaging.Codecs.Avif.Av1.Rd;
using Darkraise.Imaging.Codecs.Avif.Av1.Search;
using Darkraise.Imaging.Codecs.Avif.Av1.Simd;
using Darkraise.Imaging.Codecs.Avif.Av1.Transform;
using Darkraise.Imaging.Pixels;

namespace Darkraise.AotTests.Modules;

// The AV1 encoder's kernels: each runs its dispatcher forced to the scalar, 128-bit and 256-bit paths on seeded inputs
// and must give the scalar result, whole output buffers included (nothing written outside the block).
internal static partial class SimdChecks
{
    private const string AvifModule = "Imaging/Codecs/Avif/Av1/Simd";
    private static readonly SimdWidth[] AvifWidths = [SimdWidth.Scalar, SimdWidth.V128, SimdWidth.V256];
    private static readonly int[] AvifSides = [4, 8, 16, 32, 64];

    private static void RegisterAvif(List<Check> checks)
    {
        checks.Add(new(AvifModule, "simd TransformSimd.RoundShiftArray", AvifRoundShift));
        checks.Add(new(AvifModule, "simd TransformSimd.ClampBuffer", AvifClamp));
        checks.Add(new(AvifModule, "simd ForwardTransform.Apply", AvifForwardTransform));
        checks.Add(new(AvifModule, "simd InverseTransform.AddTo", AvifInverseTransform));
        checks.Add(new(AvifModule, "simd IntraSimd.Smooth", c => AvifPredictor(c, "Smooth", 3501)));
        checks.Add(new(AvifModule, "simd IntraSimd.SmoothV", c => AvifPredictor(c, "SmoothV", 3502)));
        checks.Add(new(AvifModule, "simd IntraSimd.SmoothH", c => AvifPredictor(c, "SmoothH", 3503)));
        checks.Add(new(AvifModule, "simd IntraSimd.Paeth", c => AvifPredictor(c, "Paeth", 3504)));
        checks.Add(new(AvifModule, "simd IntraSimd.Interpolate", AvifInterpolate));
        checks.Add(new(AvifModule, "simd DistortionSimd.Differences", c => AvifPixelPairs(c, sad: false)));
        checks.Add(new(AvifModule, "simd DistortionSimd.Sad", c => AvifPixelPairs(c, sad: true)));
        checks.Add(new(AvifModule, "simd DistortionSimd.Satd", AvifSatd));
        checks.Add(new(AvifModule, "simd DistortionSimd.BlockErrorLp", AvifBlockErrorLp));
        checks.Add(new(AvifModule, "simd DistortionSimd.BlockError8", AvifBlockError8));
        checks.Add(new(AvifModule, "simd DistortionSimd.BlockErrorHigh", AvifBlockErrorHigh));
        checks.Add(new(AvifModule, "simd DistortionSimd.Combine", AvifCombine));
        checks.Add(new(AvifModule, "simd CdefSimd.FindDirection", AvifCdefDirection));
        checks.Add(new(AvifModule, "simd CdefSimd.FilterBlock", AvifCdefFilter));
        checks.Add(new(AvifModule, "simd Dequantizer.Scale", AvifDequantize));
        checks.Add(new(AvifModule, "simd Quantizer.Quantize", AvifQuantize));
        checks.Add(new(AvifModule, "simd CoefficientWriter.InitLevels", AvifInitLevels));
        checks.Add(new(AvifModule, "simd DistortionSimd.Residual", AvifResidual));
        checks.Add(new(AvifModule, "simd Distortion.Hadamard", AvifHadamard));
        checks.Add(new(AvifModule, "simd IntraCnnPartition.Predict", AvifCnn));
        checks.Add(new(AvifModule, "simd LoopFilterSimd.Filter", AvifLoopFilter));
        checks.Add(new(AvifModule, "simd RestorationSimd.Wiener", AvifWiener));
        checks.Add(new(AvifModule, "simd RestorationSimd.SelfGuided", AvifSelfGuided));
        checks.Add(new(AvifModule, "simd FilmGrainSimd.BlendLuma", AvifGrainLuma));
        checks.Add(new(AvifModule, "simd FilmGrainSimd.BlendChroma", AvifGrainChroma));
        RegisterAv1Motion(checks);
    }

    // Runs one trial at every width and requires the scalar fingerprint.
    // Magnitudes around the least one a step keeps, and up to where 16 bits cap them, over every size and scan.
    private static void AvifQuantize(CheckContext context)
    {
        Random random = context.Random(2606);
        foreach ((TxSize size, TxType type) in AvifTransforms())
        {
            var quantizer = Quantizer.For(random.Next(1, 256), 8);
            int[] coeffs = new int[TxSizes.CodedArea(size)];
            int end = random.Next(coeffs.Length + 1);
            ReadOnlySpan<short> scan = TxSizes.Scan(size, type);
            for (int i = 0; i < end; i++)
            {
                int top = random.Next(8) == 0 ? 1 << 20 : 2 * quantizer.AcDequant;
                coeffs[scan[i]] = random.Next(-top, top + 1);
            }

            AvifAgree(
                context,
                $"Quantizer.Quantize {size} {type}",
                () =>
                {
                    int[] q = new int[coeffs.Length];
                    int[] dq = new int[coeffs.Length];
                    int eob = quantizer.Quantize(coeffs, q, dq, size, type, QuantizerKind.Fp);
                    return Fingerprint((int[])[eob, .. q, .. dq]);
                }
            );
        }
    }

    private static void AvifInitLevels(CheckContext context)
    {
        Random random = context.Random(2607);
        foreach ((TxSize size, _) in AvifTransforms())
        {
            int width = TxSizes.CodedWidth(size);
            int height = TxSizes.CodedHeight(size);
            int[] coeffs = Array.ConvertAll(
                new int[width * height],
                _ => random.Next(6) == 0 ? random.Next(-(1 << 21), 1 << 21) : random.Next(-5, 6)
            );
            AvifAgree(
                context,
                $"CoefficientWriter.InitLevels {size}",
                () =>
                {
                    ushort[] levels = new ushort[CoefficientWriter.LevelsSize];
                    CoefficientWriter.InitLevels(coeffs, width, height, levels);
                    return Fingerprint(levels);
                }
            );
        }
    }

    private static void AvifResidual(CheckContext context)
    {
        Random random = context.Random(2608);
        for (int trial = 0; trial < 60; trial++)
        {
            int width = 4 << (trial % 5);
            int height = 4 << (trial / 5 % 5);
            int stride = width + random.Next(9);
            int top = 1 << (8 + (trial % 3 * 2));
            ushort[] source = Array.ConvertAll(new ushort[stride * height], _ => (ushort)random.Next(top));
            ushort[] prediction = Array.ConvertAll(new ushort[stride * height], _ => (ushort)random.Next(top));
            AvifAgree(
                context,
                $"DistortionSimd.Residual {width}x{height}",
                () =>
                {
                    short[] residual = new short[width * height];
                    DistortionSimd.Residual(source, prediction, stride, width, height, residual);
                    return Fingerprint(Array.ConvertAll(residual, value => (int)value));
                }
            );
        }
    }

    // Residuals over all 16 bits, so that the 8-bit form's sums wrap.
    private static void AvifHadamard(CheckContext context)
    {
        Random random = context.Random(2609);
        for (int trial = 0; trial < 48; trial++)
        {
            TxSize size = (TxSize)((int)TxSize.Tx4x4 + (trial % 4));
            int side = TxSizes.Width(size);
            int stride = side + random.Next(5);
            int top = trial % 3 == 0 ? short.MaxValue : 255;
            short[] residual = Array.ConvertAll(new short[stride * side], _ => (short)random.Next(-top - 1, top + 1));
            AvifAgree(
                context,
                $"Distortion.Hadamard {size}",
                () =>
                {
                    int[] coeffs = new int[side * side];
                    Distortion.Hadamard(size, residual, stride, coeffs, 8);
                    return Fingerprint(coeffs);
                }
            );
        }
    }

    private static void AvifCnn(CheckContext context)
    {
        Random random = context.Random(2610);
        foreach (int bitDepth in (int[])[8, 10, 12])
        {
            ushort[] samples = Array.ConvertAll(new ushort[128 * 128], _ => (ushort)random.Next(1 << bitDepth));
            AvifAgree(
                context,
                $"IntraCnnPartition.Predict at {bitDepth} bits",
                () =>
                {
                    float[] output = new float[IntraCnnPartition.OutputSize];
                    IntraCnnPartition.Predict(samples, 128, 128, 128, 0, 64, bitDepth, output);
                    return Fingerprint(Array.ConvertAll(output, BitConverter.SingleToInt32Bits));
                }
            );
        }
    }

    private static void AvifDequantize(CheckContext context)
    {
        Random random = context.Random(2605);
        for (int trial = 0; trial < 60; trial++)
        {
            int[] levels = new int[16 << (trial % 7)];
            for (int i = 0; i < levels.Length; i++)
                levels[i] = random.Next(4) == 0 ? random.Next(-(1 << 21), 1 << 21) : random.Next(-3, 4);
            int step = random.Next(4, 21388);
            int top = 1 << (15 + (trial % 3 * 2));
            AvifAgree(
                context,
                "Dequantizer.Scale",
                () =>
                {
                    int[] output = new int[levels.Length];
                    Dequantizer.Scale(levels, output, step, trial % 3, -top, top - 1);
                    return Fingerprint(output);
                }
            );
        }
    }

    private static void AvifAgree(CheckContext context, string label, Func<long[]> run)
    {
        long[]? scalar = null;
        foreach (SimdWidth width in AvifWidths)
        {
            long[] result;
            using (Av1Simd.Force(width))
                result = run();
            scalar ??= result;
            context.Require(result.AsSpan().SequenceEqual(scalar), $"{label}: the {width} path differs from the scalar one.");
        }
    }

    private static long[] Fingerprint(ReadOnlySpan<int> values)
    {
        long[] result = new long[values.Length];
        for (int i = 0; i < values.Length; i++)
            result[i] = values[i];
        return result;
    }

    private static long[] Fingerprint(ReadOnlySpan<ushort> values)
    {
        long[] result = new long[values.Length];
        for (int i = 0; i < values.Length; i++)
            result[i] = values[i];
        return result;
    }

    // The first trials hold the int32 ends, where the left shift saturates and the right shift's 64-bit sum would wrap.
    private static int[] AvifInts(Random random, int length, int trial)
    {
        int[] values = new int[length];
        for (int i = 0; i < length; i++)
            values[i] = trial switch
            {
                0 => int.MaxValue,
                1 => int.MinValue,
                2 => i % 2 == 0 ? int.MaxValue : int.MinValue,
                _ when trial % 3 == 0 => random.Next(-4096, 4096),
                _ => random.Next(int.MinValue, int.MaxValue),
            };
        return values;
    }

    private static void AvifRoundShift(CheckContext context)
    {
        Random random = context.Random(3401);
        for (int trial = 0; trial < 96; trial++)
        {
            int[] start = AvifInts(random, random.Next(1, 72), trial);
            int bit = random.Next(-6, 18);
            AvifAgree(
                context,
                "TransformSimd.RoundShiftArray",
                () =>
                {
                    int[] values = (int[])start.Clone();
                    TransformSimd.RoundShiftArray(values, bit);
                    return Fingerprint(values);
                }
            );
        }
    }

    // Every intra transform size and type at depths 8 to 12: the lanes run the 1-D butterflies over 4 or 8 columns
    // and rows at a time.
    private static void AvifForwardTransform(CheckContext context)
    {
        Random random = context.Random(3422);
        foreach ((TxSize size, TxType type) in AvifTransforms())
        {
            int w = TxSizes.Width(size);
            int h = TxSizes.Height(size);
            int depth = 8 + 2 * random.Next(3);
            short[] residual = new short[w * h];
            for (int i = 0; i < residual.Length; i++)
                residual[i] = (short)random.Next(-(1 << depth) + 1, 1 << depth);
            AvifAgree(
                context,
                $"ForwardTransform.Apply {size} {type}",
                () =>
                {
                    int[] coeffs = new int[TxSizes.CodedArea(size)];
                    ForwardTransform.Apply(residual, w, coeffs, size, type, depth);
                    return Fingerprint(coeffs);
                }
            );
        }
    }

    private static void AvifInverseTransform(CheckContext context)
    {
        Random random = context.Random(3423);
        foreach ((TxSize size, TxType type) in AvifTransforms())
        {
            int w = TxSizes.Width(size);
            int h = TxSizes.Height(size);
            int depth = 8 + 2 * random.Next(3);
            int[] dq = new int[TxSizes.CodedArea(size)];
            for (int i = 0; i < dq.Length; i++)
                dq[i] = random.Next(4) == 0 ? random.Next(-(1 << (depth + 8)), 1 << (depth + 8)) : random.Next(-64, 65);
            ushort[] start = new ushort[w * h];
            for (int i = 0; i < start.Length; i++)
                start[i] = (ushort)random.Next(1 << depth);
            AvifAgree(
                context,
                $"InverseTransform.AddTo {size} {type}",
                () =>
                {
                    ushort[] dest = (ushort[])start.Clone();
                    InverseTransform.AddTo(dq, dest, w, size, type, depth, dq.Length);
                    return Fingerprint(dest);
                }
            );
            if (type != TxType.DctDct)
                continue;

            // The first coefficient alone takes a way of its own, which must end where the long one does.
            int[] flat = new int[dq.Length];
            flat[0] = random.Next(-(1 << (depth + 7)), 1 << (depth + 7));
            AvifAgree(
                context,
                $"InverseTransform.AddTo {size} of one coefficient",
                () =>
                {
                    ushort[] dest = (ushort[])start.Clone();
                    InverseTransform.AddTo(flat, dest, w, size, type, depth, 1);
                    ushort[] whole = (ushort[])start.Clone();
                    InverseTransform.AddTo(flat, whole, w, size, type, depth, flat.Length);
                    context.Require(dest.AsSpan().SequenceEqual(whole), $"{size}: one coefficient alone differs.");
                    return Fingerprint(dest);
                }
            );
        }
    }

    private static IEnumerable<(TxSize Size, TxType Type)> AvifTransforms()
    {
        foreach (TxSize size in Enum.GetValues<TxSize>())
        foreach (TxType type in Enum.GetValues<TxType>())
            if (TxSizes.Allows(TxSizes.IntraSet(size), type))
                yield return (size, type);
    }

    // The directional step at every shift over 12-bit edges, lengths across the 16- and 8-sample steps and their tails.
    private static void AvifInterpolate(CheckContext context)
    {
        Random random = context.Random(3424);
        for (int trial = 0; trial < 160; trial++)
        {
            int depth = 8 + 2 * (trial % 3);
            ushort[] edge = new ushort[200];
            for (int i = 0; i < edge.Length; i++)
                edge[i] = (ushort)(trial < 3 ? (1 << depth) - 1 : random.Next(1 << depth));
            int length = random.Next(0, 131);
            int start = random.Next(0, edge.Length - length);
            int shift = trial % 32;
            AvifAgree(
                context,
                "IntraSimd.Interpolate",
                () =>
                {
                    ushort[] dest = new ushort[length + 4];
                    IntraSimd.Interpolate(edge, start, shift, dest.AsSpan(0, length));
                    return Fingerprint(dest);
                }
            );
        }
    }

    private static void AvifClamp(CheckContext context)
    {
        Random random = context.Random(3402);
        for (int trial = 0; trial < 96; trial++)
        {
            int[] start = AvifInts(random, random.Next(1, 72), trial);
            int bit = random.Next(0, 40);
            AvifAgree(
                context,
                "TransformSimd.ClampBuffer",
                () =>
                {
                    int[] values = (int[])start.Clone();
                    TransformSimd.ClampBuffer(values, bit);
                    return Fingerprint(values);
                }
            );
        }
    }

    // Every block size at depths 8, 10 and 12, into a padded plane of random samples.
    private static void AvifPredictor(CheckContext context, string kernel, int seed)
    {
        Random random = context.Random(seed);
        foreach (int w in AvifSides)
        {
            foreach (int h in AvifSides)
            {
                foreach (int depth in new[] { 8, 10, 12 })
                {
                    int max = (1 << depth) - 1;
                    ushort[] above = Samples(random, 64, max);
                    ushort[] left = Samples(random, 64, max);
                    byte[] weights = new byte[64];
                    byte[] rowWeights = new byte[64];
                    random.NextBytes(weights);
                    random.NextBytes(rowWeights);
                    int topLeft = random.Next(max + 1);
                    int stride = w + random.Next(0, 9);
                    int offset = random.Next(0, 5);
                    ushort[] start = Samples(random, offset + stride * h + 8, max);
                    AvifAgree(
                        context,
                        $"IntraSimd.{kernel} {w}x{h} at {depth} bits",
                        () =>
                        {
                            ushort[] plane = (ushort[])start.Clone();
                            switch (kernel)
                            {
                                case "Smooth":
                                    IntraSimd.Smooth(plane, offset, stride, w, h, above, left, weights, rowWeights);
                                    break;
                                case "SmoothV":
                                    IntraSimd.SmoothV(plane, offset, stride, w, h, above, left[h - 1], rowWeights);
                                    break;
                                case "SmoothH":
                                    IntraSimd.SmoothH(plane, offset, stride, w, h, left, above[w - 1], weights);
                                    break;
                                default:
                                    IntraSimd.Paeth(plane, offset, stride, w, h, topLeft, above, left);
                                    break;
                            }
                            return Fingerprint(plane);
                        }
                    );
                }
            }
        }
    }

    private static ushort[] Samples(Random random, int length, int max)
    {
        ushort[] values = new ushort[length];
        for (int i = 0; i < length; i++)
            values[i] = (ushort)random.Next(max + 1);
        return values;
    }

    // Widths with and without a vector tail; the first trials put 12-bit extremes in every lane (the largest squares).
    private static void AvifPixelPairs(CheckContext context, bool sad)
    {
        Random random = context.Random(sad ? 3404 : 3403);
        for (int trial = 0; trial < 64; trial++)
        {
            int depth = 8 + 2 * (trial % 3);
            int max = (1 << depth) - 1;
            int width = trial < 2 ? 128 : random.Next(1, 140);
            int height = random.Next(1, 24);
            int aStride = width + random.Next(0, 8);
            int bStride = width + random.Next(0, 8);
            ushort[] a = trial < 2 ? Filled(aStride * height, trial == 0 ? 4095 : 0) : Samples(random, aStride * height, max);
            ushort[] b = trial < 2 ? Filled(bStride * height, trial == 0 ? 0 : 4095) : Samples(random, bStride * height, max);
            AvifAgree(
                context,
                $"DistortionSimd.{(sad ? "Sad" : "Differences")} {width}x{height}",
                () =>
                {
                    if (sad)
                        return [DistortionSimd.Sad(a, aStride, b, bStride, width, height)];
                    ulong squares = DistortionSimd.Differences(a, aStride, b, bStride, width, height, out long sum);
                    return [(long)squares, sum];
                }
            );
        }
    }

    private static ushort[] Filled(int length, int value)
    {
        ushort[] values = new ushort[length];
        Array.Fill(values, (ushort)value);
        return values;
    }

    private static void AvifSatd(CheckContext context)
    {
        Random random = context.Random(3405);
        for (int trial = 0; trial < 64; trial++)
        {
            int length = random.Next(0, 1100);
            int[] wide = new int[length];
            short[] narrow = new short[length];
            for (int i = 0; i < length; i++)
            {
                wide[i] = trial % 2 == 0 ? random.Next(-(1 << 20), 1 << 20) : random.Next(int.MinValue + 1, int.MaxValue);
                narrow[i] = (short)random.Next(short.MinValue, short.MaxValue + 1);
            }
            AvifAgree(context, "DistortionSimd.Satd", () => [DistortionSimd.Satd(wide), DistortionSimd.Satd(narrow)]);
        }
    }

    // Full-range coefficients: the 32-bit squares wrap and every path must wrap them alike.
    private static void AvifBlockErrorLp(CheckContext context)
    {
        Random random = context.Random(3406);
        for (int trial = 0; trial < 64; trial++)
        {
            int length = random.Next(0, 1100);
            short[] coeff = new short[length];
            short[] dq = new short[length];
            for (int i = 0; i < length; i++)
            {
                coeff[i] = (short)random.Next(short.MinValue, short.MaxValue + 1);
                dq[i] =
                    trial % 2 == 0
                        ? (short)(coeff[i] + random.Next(-64, 65))
                        : (short)random.Next(short.MinValue, short.MaxValue + 1);
            }
            AvifAgree(context, "DistortionSimd.BlockErrorLp", () => [DistortionSimd.BlockErrorLp(coeff, dq)]);
        }
    }

    private static void AvifBlockError8(CheckContext context)
    {
        Random random = context.Random(3407);
        for (int trial = 0; trial < 64; trial++)
        {
            int length = random.Next(0, 1100);
            int[] coeff = AvifInts(random, length, trial);
            int[] dq = AvifInts(random, length, trial + 3);
            AvifAgree(
                context,
                "DistortionSimd.BlockError8",
                () =>
                {
                    long error = DistortionSimd.BlockError8(coeff, dq, out long ssz);
                    return [error, ssz];
                }
            );
        }
    }

    private static void AvifBlockErrorHigh(CheckContext context)
    {
        Random random = context.Random(3421);
        for (int trial = 0; trial < 64; trial++)
        {
            int length = random.Next(0, 1100);
            int[] coeff = AvifInts(random, length, trial);
            int[] dq = AvifInts(random, length, trial + 3);
            AvifAgree(
                context,
                "DistortionSimd.BlockErrorHigh",
                () =>
                {
                    long error = DistortionSimd.BlockErrorHigh(coeff, dq, out long ssz);
                    return [error, ssz];
                }
            );
        }
    }

    private static void AvifCombine(CheckContext context)
    {
        Random random = context.Random(3408);
        for (int trial = 0; trial < 32; trial++)
        {
            int quarter = trial % 2 == 0 ? 64 : 256;
            int shift = 1 + trial % 2;
            int[] start = AvifInts(random, 4 * quarter, trial);
            AvifAgree(
                context,
                "DistortionSimd.Combine",
                () =>
                {
                    int[] coeff = (int[])start.Clone();
                    DistortionSimd.Combine(coeff, quarter, shift);
                    return Fingerprint(coeff);
                }
            );
        }
    }

    // Noisy, flat, extreme and directional 8x8 blocks at depths 8 to 12, at an offset into a padded image.
    private static void AvifCdefDirection(CheckContext context)
    {
        Random random = context.Random(3601);
        for (int trial = 0; trial < 192; trial++)
        {
            int depth = 8 + 2 * (trial % 3);
            int max = (1 << depth) - 1;
            int stride = 8 + random.Next(0, 9);
            int offset = random.Next(0, 5);
            ushort[] image = new ushort[offset + 8 * stride];
            int kind = trial / 3 % 4;
            int slope = random.Next(-3, 4);
            for (int i = 0; i < 8; i++)
            {
                for (int j = 0; j < 8; j++)
                {
                    image[offset + i * stride + j] = kind switch
                    {
                        0 => (ushort)random.Next(max + 1),
                        1 => (ushort)((i + j) % 2 == 0 ? max : 0),
                        2 => (ushort)(trial % 2 == 0 ? max : 0),
                        _ => (ushort)Math.Clamp((i * slope + j * (3 - slope)) * (max / 24) + random.Next(-8, 9), 0, max),
                    };
                }
            }
            AvifAgree(
                context,
                $"CdefSimd.FindDirection kind {kind} at {depth} bits",
                () =>
                {
                    int dir = CdefSimd.FindDirection(image, offset, stride, out int variance, depth - 8);
                    return [dir, variance];
                }
            );
        }
    }

    // Every block shape at a random place in a unit buffer, VeryLarge borders on some trials, every strength mix and
    // direction; the destination is padded and checked whole.
    private static void AvifCdefFilter(CheckContext context)
    {
        Random random = context.Random(3602);
        (int Width, int Height)[] shapes = [(8, 8), (4, 4), (4, 8), (8, 4)];
        int[] secondaries = [0, 1, 2, 4];
        for (int trial = 0; trial < 384; trial++)
        {
            int depth = 8 + 2 * (trial % 3);
            int shift = depth - 8;
            int max = (1 << depth) - 1;
            (int bw, int bh) = shapes[trial / 3 % 4];
            ushort[] input = new ushort[Cdef.BufferSize];
            int baseline = random.Next(max + 1);
            int noise = trial % 2 == 0 ? max : 6 << shift;
            for (int i = 0; i < input.Length; i++)
                input[i] = (ushort)Math.Clamp(baseline + random.Next(-noise, noise + 1), 0, max);
            if (trial % 5 == 0)
            {
                for (int y = 0; y < 64 + 2 * Cdef.VBorder; y++)
                {
                    for (int x = 0; x < Cdef.Stride; x++)
                    {
                        bool border =
                            y < Cdef.VBorder || x < Cdef.HBorder || (trial % 10 == 0 && x >= Cdef.Stride - Cdef.HBorder);
                        if (border)
                            input[y * Cdef.Stride + x] = Cdef.VeryLarge;
                    }
                }
            }
            int at = Cdef.Origin + random.Next(0, 64 / bh) * bh * Cdef.Stride + random.Next(0, 64 / bw) * bw;
            int primary = (trial / 12 % 4) switch
            {
                0 => 0,
                1 => random.Next(1, 16) << shift,
                _ => random.Next(1, 16 << shift),
            };
            int secondary = secondaries[random.Next(4)] << shift;
            if (primary == 0 && secondary == 0)
                secondary = 1 << shift;
            int dir = random.Next(8);
            int damping = random.Next(3, 7) + shift - random.Next(0, 2);
            int dstride = bw + random.Next(0, 5);
            ushort[] start = Samples(random, dstride * bh + 8, max);
            AvifAgree(
                context,
                $"CdefSimd.FilterBlock {bw}x{bh} at {depth} bits",
                () =>
                {
                    ushort[] dst = (ushort[])start.Clone();
                    CdefSimd.FilterBlock(dst, 2, dstride, input, at, primary, secondary, dir, damping, shift, bw, bh);
                    return Fingerprint(dst);
                }
            );
        }
    }

    // Each filter length over 4 and 8 lines of vertical and horizontal edges at depths 8 to 12. The noise per sample
    // makes lines of one call take different branches (filter4, flat, flat2, unmasked), and a step at the edge
    // exercises the masks.
    private static void AvifLoopFilter(CheckContext context)
    {
        Random random = context.Random(3603);
        const int Side = 32;
        int[] lengths = [4, 6, 8, 14];
        for (int trial = 0; trial < 768; trial++)
        {
            int depth = 8 + 2 * (trial % 3);
            int shift = depth - 8;
            int max = (1 << depth) - 1;
            int length = lengths[trial / 3 % 4];
            int lines = trial / 12 % 2 == 0 ? 4 : 8;
            bool vertical = trial / 24 % 2 == 0;
            int noise = (trial / 48 % 4) switch
            {
                0 => 0,
                1 => 1 << shift,
                2 => 4 << shift,
                _ => max,
            };
            int step = random.Next(-(12 << shift), (12 << shift) + 1);
            int baseline = random.Next(max + 1);
            ushort[] start = new ushort[Side * Side];
            for (int y = 0; y < Side; y++)
            {
                for (int x = 0; x < Side; x++)
                {
                    int across = vertical ? x : y;
                    int value = baseline + (across >= Side / 2 ? step : 0) + random.Next(-noise, noise + 1);
                    start[y * Side + x] = (ushort)Math.Clamp(value, 0, max);
                }
            }
            int first = random.Next(0, Side - lines + 1);
            int position = vertical ? first * Side + Side / 2 : Side / 2 * Side + first;
            (int mblim, int lim, int hevThr) = Deblock.Limits(random.Next(1, 64), random.Next(0, 8));
            AvifAgree(
                context,
                $"LoopFilterSimd.Filter {length}-tap over {lines} {(vertical ? "vertical" : "horizontal")} lines at {depth} bits",
                () =>
                {
                    ushort[] s = (ushort[])start.Clone();
                    LoopFilterSimd.Filter(
                        s,
                        position,
                        vertical ? 1 : Side,
                        vertical ? Side : 1,
                        lines,
                        length,
                        mblim,
                        lim,
                        hevThr,
                        depth
                    );
                    return Fingerprint(s);
                }
            );
        }
    }

    // Luma (seven taps) and chroma (outer taps 0) filters, random within the coded tap ranges or at their ends, over
    // seeded stripes of widths that are not all multiples of 8 or 16, at depths 8 to 12; the padded output and the
    // intermediate rows are checked whole.
    private static void AvifWiener(CheckContext context)
    {
        Random random = context.Random(3604);
        int[] widths = [1, 3, 7, 8, 13, 16, 21, 31, 32, 45, 64, 67];
        for (int trial = 0; trial < 288; trial++)
        {
            int depth = 8 + 2 * (trial % 3);
            int max = (1 << depth) - 1;
            int width = widths[trial / 3 % widths.Length];
            int height = random.Next(1, 65);
            bool chroma = trial / 36 % 2 == 1;
            short[] horizontal = WienerTaps(random, chroma, trial / 72 % 4);
            short[] vertical = WienerTaps(random, chroma, random.Next(4));
            int inputStride = width + 6 + random.Next(0, 4);
            ushort[] input = RestorationInput(random, inputStride * (height + 6), max, random.Next(4));
            int outputStride = width + random.Next(0, 5);
            int outputOffset = random.Next(0, 4);
            ushort[] start = Samples(random, outputOffset + outputStride * height + 4, max);
            AvifAgree(
                context,
                $"RestorationSimd.Wiener {(chroma ? "chroma" : "luma")} {width}x{height} at {depth} bits",
                () =>
                {
                    ushort[] temp = new ushort[width * (height + 6)];
                    ushort[] output = (ushort[])start.Clone();
                    RestorationSimd.Wiener(
                        input,
                        inputStride,
                        width,
                        height,
                        horizontal,
                        vertical,
                        temp,
                        output,
                        outputOffset,
                        outputStride,
                        depth
                    );
                    return [.. Fingerprint(output), .. Fingerprint(temp)];
                }
            );
        }
    }

    // The coded taps (WIENER_FILT_TAP0 to TAP2, mirrored, the centre their sum's complement and an eighth tap of 0):
    // random, all at their minimums or all at their maximums.
    private static short[] WienerTaps(Random random, bool chroma, int ends)
    {
        int t0 = chroma
            ? 0
            : ends switch
            {
                2 => -5,
                3 => 10,
                _ => random.Next(-5, 11),
            };
        int t1 = ends switch
        {
            2 => -23,
            3 => 8,
            _ => random.Next(-23, 9),
        };
        int t2 = ends switch
        {
            2 => -17,
            3 => 46,
            _ => random.Next(-17, 47),
        };
        return [(short)t0, (short)t1, (short)t2, (short)(-2 * (t0 + t1 + t2)), (short)t2, (short)t1, (short)t0, 0];
    }

    // Every parameter set at depths 8 to 12 over seeded stripes of widths that are not all multiples of 8 or 16, the
    // projection random within its coded ranges or at their ends; the scratch starts with noise, as a reused one does,
    // so a skipped filter's stale buffer must add nothing.
    private static void AvifSelfGuided(CheckContext context)
    {
        Random random = context.Random(3605);
        int[] widths = [1, 2, 7, 8, 9, 15, 16, 17, 30, 33, 64, 70];
        for (int trial = 0; trial < 576; trial++)
        {
            int depth = 8 + 2 * (trial % 3);
            int max = (1 << depth) - 1;
            int set = trial / 3 % 16;
            int width = widths[random.Next(widths.Length)];
            int height = random.Next(1, 41);
            int ends = trial / 48 % 4;
            int xqd0 = ends switch
            {
                2 => -96,
                3 => 31,
                _ => random.Next(-96, 32),
            };
            int xqd1 = ends switch
            {
                2 => -32,
                3 => 95,
                _ => random.Next(-32, 96),
            };
            int inputStride = width + 6 + random.Next(0, 4);
            ushort[] input = RestorationInput(random, inputStride * (height + 6), max, random.Next(4));
            int outputStride = width + random.Next(0, 5);
            int outputOffset = random.Next(0, 4);
            ushort[] start = Samples(random, outputOffset + outputStride * height + 4, max);
            int[] stale = new int[2 * width * height + 2 * (width + 2) * (height + 2)];
            for (int i = 0; i < stale.Length; i++)
                stale[i] = random.Next(int.MinValue, int.MaxValue);
            AvifAgree(
                context,
                $"RestorationSimd.SelfGuided set {set} {width}x{height} at {depth} bits",
                () =>
                {
                    var scratch = new LoopRestoration.Scratch();
                    stale.CopyTo(scratch.Ints(stale.Length));
                    ushort[] output = (ushort[])start.Clone();
                    RestorationSimd.SelfGuided(
                        input,
                        inputStride,
                        width,
                        height,
                        set,
                        xqd0,
                        xqd1,
                        scratch,
                        output,
                        outputOffset,
                        outputStride,
                        depth
                    );
                    return Fingerprint(output);
                }
            );
        }
    }

    // Rows of widths with and without a vector tail at depths 8 to 12: a random scaling table, noise across the grain
    // range or at its ends, every scaling shift, full and restricted clipping; the row sits inside a larger buffer that
    // is checked whole.
    private static void AvifGrainLuma(CheckContext context)
    {
        Random random = context.Random(3606);
        int[] widths = [1, 7, 8, 9, 15, 16, 17, 31, 33, 64, 70];
        for (int trial = 0; trial < 264; trial++)
        {
            int depth = 8 + 2 * (trial % 3);
            int max = (1 << depth) - 1;
            int width = widths[trial / 3 % widths.Length];
            int shift = 8 + trial / 33 % 4;
            bool restricted = trial / 132 == 1;
            int[] scaling = GrainScaling(random, depth);
            int[] noise = GrainNoise(random, width, depth, random.Next(3));
            ushort[] source = RestorationInput(random, width, max, random.Next(4));
            int offset = random.Next(0, 4);
            ushort[] start = Samples(random, offset + width + 4, max);
            int low = restricted ? 16 << (depth - 8) : 0;
            int high = restricted ? 235 << (depth - 8) : max;
            AvifAgree(
                context,
                $"FilmGrainSimd.BlendLuma width {width} shift {shift} at {depth} bits",
                () =>
                {
                    ushort[] output = (ushort[])start.Clone();
                    FilmGrainSimd.BlendLuma(source, noise, output.AsSpan(offset, width), scaling, shift, low, high);
                    return Fingerprint(output);
                }
            );
        }
    }

    // Chroma rows at and without subsampling, the luma row as wide as the chroma or twice as wide (one less when odd),
    // chroma scaled from luma or by random multipliers and offsets at their coded ends, every scaling shift.
    private static void AvifGrainChroma(CheckContext context)
    {
        Random random = context.Random(3607);
        int[] widths = [1, 3, 7, 8, 9, 15, 16, 17, 31, 33, 64, 70];
        for (int trial = 0; trial < 288; trial++)
        {
            int depth = 8 + 2 * (trial % 3);
            int max = (1 << depth) - 1;
            int width = widths[trial / 3 % widths.Length];
            int subX = trial / 36 % 2;
            int lumaWidth = subX == 0 ? width : 2 * width - random.Next(2);
            int ends = trial / 72 % 4;
            int shift = 8 + random.Next(4);
            int mult = ends switch
            {
                2 => -128,
                3 => 127,
                _ => random.Next(-128, 128),
            };
            int lumaMult = ends switch
            {
                2 => -128,
                3 => 127,
                _ => random.Next(-128, 128),
            };
            int coded = ends switch
            {
                2 => 0,
                3 => 511,
                _ => random.Next(512),
            };
            bool fromLuma = random.Next(4) == 0;
            bool restricted = random.Next(2) == 1;
            var blend = fromLuma
                ? new FilmGrainSimd.ChromaBlend(
                    64,
                    0,
                    0,
                    shift,
                    restricted ? 16 << (depth - 8) : 0,
                    restricted ? 240 << (depth - 8) : max,
                    max
                )
                : new FilmGrainSimd.ChromaBlend(
                    lumaMult,
                    mult,
                    (coded - 256) << (depth - 8),
                    shift,
                    restricted ? 16 << (depth - 8) : 0,
                    restricted ? 240 << (depth - 8) : max,
                    max
                );
            int[] scaling = GrainScaling(random, depth);
            int[] noise = GrainNoise(random, width, depth, random.Next(3));
            ushort[] luma = RestorationInput(random, lumaWidth, max, random.Next(4));
            ushort[] source = RestorationInput(random, width, max, random.Next(4));
            int offset = random.Next(0, 4);
            ushort[] start = Samples(random, offset + width + 4, max);
            AvifAgree(
                context,
                $"FilmGrainSimd.BlendChroma width {width} subX {subX} at {depth} bits",
                () =>
                {
                    ushort[] output = (ushort[])start.Clone();
                    FilmGrainSimd.BlendChroma(luma, source, noise, output.AsSpan(offset, width), subX, scaling, blend);
                    return Fingerprint(output);
                }
            );
        }
    }

    private static int[] GrainScaling(Random random, int depth)
    {
        int[] table = new int[1 << depth];
        for (int i = 0; i < table.Length; i++)
            table[i] = random.Next(256);
        return table;
    }

    // Noise across the grain range, at its two ends, or near zero.
    private static int[] GrainNoise(Random random, int length, int depth, int kind)
    {
        int low = -(1 << (depth - 1));
        int high = (1 << (depth - 1)) - 1;
        int[] noise = new int[length];
        for (int i = 0; i < length; i++)
        {
            noise[i] = kind switch
            {
                0 => random.Next(low, high + 1),
                1 => random.Next(2) == 0 ? low : high,
                _ => random.Next(-4, 5),
            };
        }
        return noise;
    }

    // Noise across the range, low noise around a level, the two ends at random, or the maximum throughout.
    private static ushort[] RestorationInput(Random random, int length, int max, int kind)
    {
        int level = random.Next(max + 1);
        ushort[] samples = new ushort[length];
        for (int i = 0; i < length; i++)
        {
            samples[i] = kind switch
            {
                0 => (ushort)random.Next(max + 1),
                1 => (ushort)Math.Clamp(level + random.Next(-8, 9), 0, max),
                2 => (ushort)(random.Next(2) == 0 ? 0 : max),
                _ => (ushort)max,
            };
        }
        return samples;
    }
}
