using System.Runtime.Intrinsics;
using Darkraise.AotTests.Simd;
using Darkraise.Imaging.Codecs.Dct;
using Darkraise.Imaging.Codecs.Jpeg;
using Darkraise.Imaging.Kernels;
using Darkraise.Imaging.Pixels;
using Darkraise.Pdf.Rendering;

namespace Darkraise.AotTests.Modules;

internal static partial class SimdChecks
{
    private static void RegisterPrimitives(List<Check> checks)
    {
        checks.Add(new("Imaging/Codecs/Dct", "simd JpegIdct.Islow8x8", IdctIslow8x8));
        checks.Add(new("Imaging/Codecs/Dct", "simd JpegIdct.Islow4x4", IdctIslow4x4));
        checks.Add(new("Pdf", "simd StretchSimd.AddRow", StretchAddRow));
        checks.Add(new("Pdf", "simd StretchSimd.StoreRow", StretchStoreRow));
        checks.Add(new("Imaging/Codecs/Dct", "simd JpegFdct.Islow8x8", c => FdctAndQuantize(c, quantize: false)));
        checks.Add(new("Imaging/Codecs/Dct", "simd JpegFdct.Quantize", c => FdctAndQuantize(c, quantize: true)));
        checks.Add(new("Imaging/Kernels", "simd InvertKernel.ProcessRow", InvertRow));
        checks.Add(new("Imaging/Pixels", "simd YCbCrMatrix.Convert", YCbCrMatrixConvert));
        checks.Add(new("Imaging/Pixels", "simd PixelConverter.ConvertRows", ConvertRows));
        foreach (string kernel in JpegKernels)
            checks.Add(new("Imaging/Pixels", "simd " + kernel, c => JpegKernel(c, kernel)));
        checks.Add(new("Imaging/Codecs/Dct", "simd JpegFdct.Transform", FdctTransform));
        checks.Add(new("Imaging/Codecs/Jpeg", "simd HuffmanScanEncoder.NonZeroAc", NonZeroAc));
        checks.Add(new("Imaging/Pixels", "simd SimdOps.MultiplyEvenShift", MultiplyEvenShift));
        checks.Add(new("Imaging/Pixels", "simd SimdOps.MultiplyAddAdjacent", c => SimdOpsHelpers(c, shuffle: false)));
        checks.Add(new("Imaging/Pixels", "simd SimdOps.Shuffle", c => SimdOpsHelpers(c, shuffle: true)));
        checks.Add(new("Imaging/Pixels", "simd SimdOps.MultiplyHigh", MultiplyHigh));
    }

    private static void IdctIslow8x8(CheckContext context)
    {
        Random random = context.Random(8);
        short[] coefficients = new short[64];
        short[] multipliers = new short[64];
        for (int block = 0; block < 100_000 + 64; block++)
        {
            FillIdctBlock(block, random, coefficients, multipliers);
            IdctBlock(context, coefficients, multipliers, stride: 10);
        }

        Random modes = context.Random(1201);
        for (int block = 0; block < 100_000; block++)
        {
            FillCoefficients(modes, coefficients, multipliers, block % 4);
            if (block % 17 == 0)
            {
                Array.Fill(coefficients, (short)0);
                coefficients[0] = (short)modes.Next(-2047, 2048);
            }

            IdctBlock(context, coefficients, multipliers, stride: 8);
        }

        foreach (int magnitude in new[] { 1023, 2047 })
        {
            foreach (int multiplier in new[] { 1, 2, 17, 255, 1000, 32767 })
            {
                foreach (int sign in new[] { -1, 1 })
                {
                    Array.Fill(multipliers, (short)multiplier);
                    for (int pattern = 0; pattern < 4; pattern++)
                    {
                        for (int i = 0; i < 64; i++)
                        {
                            int factor = pattern switch
                            {
                                0 => i == 0 ? 1 : 0,
                                1 => 1,
                                2 => i % 2 == 0 ? 1 : -1,
                                _ => i < 8 ? 1 : 0,
                            };
                            coefficients[i] = (short)(sign * magnitude * factor);
                        }

                        IdctBlock(context, coefficients, multipliers, stride: 8);
                    }
                }
            }
        }
    }

    private static void IdctIslow4x4(CheckContext context)
    {
        const string label = "JpegIdct.Islow4x4";
        Random random = context.Random(2611);
        short[] coefficients = new short[64],
            multipliers = new short[64];
        for (int trial = 0; trial < 4_000; trial++)
        {
            FillCoefficients(random, coefficients, multipliers, trial % 4);
            Guarded<byte> scalar = Guarded<byte>.Zeroed(4 * 4),
                vectors = Guarded<byte>.Zeroed(4 * 4),
                detected = Guarded<byte>.Zeroed(4 * 4);
            JpegIdct.Islow4x4Scalar(coefficients, multipliers, scalar.Body, 4);
            JpegIdct.Islow4x4(coefficients, multipliers, detected.Body, 4);
            // A block of numbers no encoder makes is left to the scalar code.
            if (!JpegIdct.TryIslow4x4V128(coefficients, multipliers, vectors.Body, 4))
                scalar.Body.CopyTo(vectors.Body);
            SimdHarness.Intact(context, label, SimdWidth.V128, vectors);
            SimdHarness.Intact(context, label, SimdSupport.Detected, detected);
            AgreeAll<byte>(
                context,
                label,
                [scalar.Body.ToArray(), vectors.Body.ToArray(), vectors.Body.ToArray(), detected.Body.ToArray()]
            );
        }
    }

    private static void StretchAddRow(CheckContext context)
    {
        Random random = context.Random(2612);
        for (int length = 0; length < 70; length++)
        {
            byte[] row = new byte[length];
            random.NextBytes(row);
            int weight = random.Next(-65_536, 65_537);
            int[] before = Array.ConvertAll(new int[length], _ => random.Next(-(1 << 24), 1 << 24));
            int[][] results = new int[4][];
            for (int path = 0; path < 4; path++)
            {
                results[path] = (int[])before.Clone();
                StretchSimd.AddRow(row, weight, results[path], PathWidth(path));
            }

            AgreeAll<int>(context, "StretchSimd.AddRow", results);
        }
    }

    // Sums of a little less than 0 and a little more than 255 too, and of any size.
    private static void StretchStoreRow(CheckContext context)
    {
        Random random = context.Random(2613);
        for (int length = 0; length < 70; length++)
        {
            int[] sums = Array.ConvertAll(
                new int[length],
                _ => random.Next(4) == 0 ? random.Next(int.MinValue, int.MaxValue) : random.Next(-(10 << 16), 270 << 16)
            );
            byte[][] results = new byte[4][];
            for (int path = 0; path < 4; path++)
            {
                results[path] = new byte[length];
                StretchSimd.StoreRow(sums, results[path], PathWidth(path));
            }

            AgreeAll<byte>(context, "StretchSimd.StoreRow", results);
        }
    }

    private static void IdctBlock(CheckContext context, short[] coefficients, short[] multipliers, int stride)
    {
        const string label = "JpegIdct.Islow8x8";
        Guarded<short> c = Guarded<short>.Copy(coefficients);
        Guarded<short> m = Guarded<short>.Copy(multipliers);
        byte[][] outputs = new byte[4][];
        for (int path = 0; path < 4; path++)
        {
            Guarded<byte> output = Guarded<byte>.Zeroed(8 * stride);
            switch (path)
            {
                case 0:
                    JpegIdct.Islow8x8Scalar(c.Body, m.Body, output.Body, stride);
                    break;
                case 1:
                    JpegIdct.Islow8x8V128(c.Body, m.Body, output.Body, stride);
                    break;
                case 2:
                    JpegIdct.Islow8x8V256(c.Body, m.Body, output.Body, stride);
                    break;
                default:
                    JpegIdct.Islow8x8(c.Body, m.Body, output.Body, stride);
                    break;
            }

            SimdHarness.Intact(context, label, PathWidth(path), output);
            SimdHarness.Unchanged(context, label, PathWidth(path), c, coefficients);
            SimdHarness.Unchanged(context, label, PathWidth(path), m, multipliers);
            outputs[path] = output.Body.ToArray();
        }

        AgreeAll<byte>(context, label, outputs);
    }

    private static void FillCoefficients(Random random, short[] c, short[] q, int mode)
    {
        for (int i = 0; i < 64; i++)
        {
            q[i] = (short)(mode == 3 ? random.Next(1, 32768) : random.Next(1, 300));
            c[i] = mode switch
            {
                0 => (short)(random.Next(5) == 0 ? random.Next(-1023, 1024) : 0),
                1 => (short)random.Next(-2047, 2048),
                2 => (short)(i == 0 ? random.Next(-2047, 2048) : 0),
                _ => (short)random.Next(short.MinValue, short.MaxValue + 1),
            };
        }
    }

    private static void SimdOpsHelpers(CheckContext context, bool shuffle)
    {
        SimdOpsRounds(context, shuffle, context.Random(12), minimumEvery: 0);
        SimdOpsRounds(context, shuffle, context.Random(1207), minimumEvery: 50);
    }

    private static void MultiplyHigh(CheckContext context)
    {
        Random random = context.Random(1208);
        short[] ends = [short.MinValue, short.MaxValue, -1, 0, 1];
        short[] left = new short[8];
        short[] right = new short[8];
        for (int i = 0; i < 20_000; i++)
        {
            for (int k = 0; k < 8; k++)
            {
                left[k] = i % 4 == 0 ? ends[random.Next(ends.Length)] : (short)random.Next(short.MinValue, short.MaxValue + 1);
                right[k] = i % 4 == 0 ? ends[random.Next(ends.Length)] : (short)random.Next(short.MinValue, short.MaxValue + 1);
            }

            Vector128<short> a = Vector128.Create(left);
            Vector128<short> b = Vector128.Create(right);
            bool same =
                SimdOps.MultiplyHighPortable(a, b) == SimdOps.MultiplyHighIsa(a, b)
                && SimdOps.MultiplyHighPortable(a.AsUInt16(), b.AsUInt16())
                    == SimdOps.MultiplyHighIsa(a.AsUInt16(), b.AsUInt16());
            for (int k = 0; k < 8; k++)
                same &=
                    SimdOps.MultiplyHigh(a, b)[k] == (short)((left[k] * right[k]) >> 16)
                    && SimdOps.MultiplyHigh(a.AsUInt16(), b.AsUInt16())[k]
                        == (ushort)(((uint)(ushort)left[k] * (ushort)right[k]) >> 16);
            context.Require(same, "SimdOps.MultiplyHigh: Isa, Portable and plain code differ");
        }
    }

    private static void SimdOpsRounds(CheckContext context, bool shuffle, Random random, int minimumEvery)
    {
        short[] left = new short[16];
        short[] right = new short[16];
        byte[] bytes = new byte[32];
        byte[] indices = new byte[32];
        for (int i = 0; i < 100_000; i++)
        {
            for (int k = 0; k < 16; k++)
            {
                left[k] = (short)random.Next(short.MinValue, short.MaxValue + 1);
                right[k] = (short)random.Next(short.MinValue, short.MaxValue + 1);
            }

            if (minimumEvery > 0 && i % minimumEvery == 0)
            {
                Array.Fill(left, short.MinValue);
                Array.Fill(right, short.MinValue);
            }

            random.NextBytes(bytes);
            random.NextBytes(indices);
            if (shuffle)
            {
                Vector128<byte> x128 = Vector128.Create<byte>(bytes.AsSpan(0, 16));
                Vector128<byte> i128 = Vector128.Create<byte>(indices.AsSpan(0, 16));
                Vector256<byte> x256 = Vector256.Create<byte>(bytes);
                Vector256<byte> i256 = Vector256.Create<byte>(indices);
                context.Require(
                    SimdOps.ShufflePortable(x128, i128) == SimdOps.ShuffleIsa(x128, i128),
                    "SimdOps.Shuffle: V128 Isa differs from Portable"
                );
                context.Require(
                    SimdOps.ShufflePortable(x256, i256) == SimdOps.ShuffleIsa(x256, i256),
                    "SimdOps.Shuffle: V256 Isa differs from Portable"
                );
            }
            else
            {
                Vector128<short> a128 = Vector128.Create<short>(left.AsSpan(0, 8));
                Vector128<short> b128 = Vector128.Create<short>(right.AsSpan(0, 8));
                Vector256<short> a256 = Vector256.Create<short>(left);
                Vector256<short> b256 = Vector256.Create<short>(right);
                context.Require(
                    SimdOps.MultiplyAddAdjacentPortable(a128, b128) == SimdOps.MultiplyAddAdjacentIsa(a128, b128),
                    "SimdOps.MultiplyAddAdjacent: V128 Isa differs from Portable"
                );
                context.Require(
                    SimdOps.MultiplyAddAdjacentPortable(a256, b256) == SimdOps.MultiplyAddAdjacentIsa(a256, b256),
                    "SimdOps.MultiplyAddAdjacent: V256 Isa differs from Portable"
                );
            }
        }
    }

    // The first 64 blocks are the edge set; the rest are random coefficients at random multipliers.
    private static void FillIdctBlock(int block, Random random, short[] coefficients, short[] multipliers)
    {
        int kind = block < 64 ? block / 8 : -1;
        for (int i = 0; i < 64; i++)
        {
            int sign = random.Next(2) == 0 ? 1 : -1;
            int q = random.Next(1, 256);
            (int c, int m) = kind switch
            {
                0 => (i == 0 ? random.Next(-2048, 2048) : 0, q),
                1 => (sign * 1023, 1 + (block % 8)),
                2 => (sign * 2047, 1 + (block % 8)),
                3 => (sign * random.Next(200, 401), random.Next(100, 256)),
                4 => (sign * 32767, 255),
                5 => (i == 0 ? sign * (5000 + (block % 8 * 3000)) : 0, 1 + (block % 4)),
                6 => (random.Next(4) == 0 ? random.Next(-2048, 2048) : 0, q),
                7 => (sign * random.Next(0, 32768), random.Next(1, 32768)),
                _ => (random.Next(3) == 0 ? 0 : random.Next(-1024, 1024) / (1 + random.Next(16)), random.Next(1, 256)),
            };
            coefficients[i] = (short)c;
            multipliers[i] = (short)m;
        }
    }

    private static void FdctAndQuantize(CheckContext context, bool quantize)
    {
        Random random = context.Random(10);
        ushort[] table = new ushort[64];
        int[] divisors = new int[256];
        int[] samples = new int[64];
        for (int block = 0; block < 100_000 + 64; block++)
        {
            FillFdctBlock(block, random, samples);
            FillFdctTable(block, random, table);
            JpegFdct.ComputeDivisors(table, divisors);
            FdctBlock(context, quantize, samples, divisors);
        }

        Random wide = context.Random(1202);
        for (int block = 0; block < 100_000; block++)
        {
            for (int i = 0; i < 64; i++)
                samples[i] = block % 5 == 0 ? wide.Next(-30000, 30001) : wide.Next(-128, 128);
            if (block % 11 == 0)
                Array.Fill(samples, wide.Next(-128, 128));
            for (int i = 0; i < 64; i++)
                table[i] = (ushort)wide.Next(1, 256);
            JpegFdct.ComputeDivisors(table, divisors);
            FdctBlock(context, quantize, samples, divisors);
        }
    }

    private static void FdctBlock(CheckContext context, bool quantize, int[] samples, int[] divisors)
    {
        string label = quantize ? "JpegFdct.Quantize" : "JpegFdct.Islow8x8";
        int[][] transformed = new int[4][];
        for (int path = 0; path < 4; path++)
        {
            Guarded<int> data = Guarded<int>.Copy(samples);
            switch (path)
            {
                case 0:
                    JpegFdct.Islow8x8Scalar(data.Body);
                    break;
                case 1:
                    JpegFdct.Islow8x8V128(data.Body);
                    break;
                case 2:
                    JpegFdct.Islow8x8V256(data.Body);
                    break;
                default:
                    JpegFdct.Islow8x8(data.Body);
                    break;
            }

            SimdHarness.Intact(context, label, PathWidth(path), data);
            transformed[path] = data.Body.ToArray();
        }

        if (!quantize)
        {
            AgreeAll<int>(context, label, transformed);
            return;
        }

        short[][] quantized = new short[4][];
        Guarded<int> input = Guarded<int>.Copy(transformed[0]);
        Guarded<int> divisor = Guarded<int>.Copy(divisors);
        for (int path = 0; path < 4; path++)
        {
            Guarded<short> output = Guarded<short>.Zeroed(64);
            switch (path)
            {
                case 0:
                    JpegFdct.QuantizeScalar(input.Body, divisor.Body, output.Body);
                    break;
                case 1:
                    JpegFdct.QuantizeV128(input.Body, divisor.Body, output.Body);
                    break;
                case 2:
                    JpegFdct.QuantizeV256(input.Body, divisor.Body, output.Body);
                    break;
                default:
                    JpegFdct.Quantize(input.Body, divisor.Body, output.Body);
                    break;
            }

            SimdHarness.Intact(context, label, PathWidth(path), output);
            SimdHarness.Unchanged(context, label, PathWidth(path), input, transformed[0]);
            SimdHarness.Unchanged(context, label, PathWidth(path), divisor, divisors);
            quantized[path] = output.Body.ToArray();
        }

        AgreeAll<short>(context, label, quantized);
    }

    private static void FdctTransform(CheckContext context)
    {
        const string label = "JpegFdct.Transform";
        const int stride = 11;
        Random random = context.Random(77);
        byte[] samples = new byte[(7 * stride) + 8];
        ushort[] table = new ushort[64];
        int[] divisors = new int[256];
        for (int block = 0; block < 50_000; block++)
        {
            for (int i = 0; i < samples.Length; i++)
                samples[i] = (byte)(block % 4 == 0 ? random.Next(2) * 255 : random.Next(256));
            FillFdctTable(block, random, table);
            JpegFdct.ComputeDivisors(table, divisors);
            short[][] results = new short[4][];
            Guarded<byte> input = Guarded<byte>.Copy(samples);
            for (int path = 0; path < 4; path++)
            {
                Guarded<short> output = Guarded<short>.Zeroed(64);
                switch (path)
                {
                    case 0:
                        JpegFdct.TransformScalar(input.Body, stride, divisors, output.Body);
                        break;
                    case 1:
                        JpegFdct.TransformV128(input.Body, stride, divisors, output.Body);
                        break;
                    case 2:
                        JpegFdct.TransformV256(input.Body, stride, divisors, output.Body);
                        break;
                    default:
                        JpegFdct.Transform(input.Body, stride, divisors, output.Body);
                        break;
                }
                SimdHarness.Intact(context, label, PathWidth(path), output);
                SimdHarness.Unchanged(context, label, PathWidth(path), input, samples);
                results[path] = output.Body.ToArray();
            }
            AgreeAll<short>(context, label, results);
        }
    }

    private static void NonZeroAc(CheckContext context)
    {
        Random random = context.Random(79);
        short[] block = new short[64];
        for (int n = 0; n < 50_000; n++)
        {
            for (int i = 0; i < 64; i++)
                block[i] = random.Next(n % 5 + 1) == 0 ? (short)random.Next(-(1 << (n % 16)), 1 << (n % 16)) : (short)0;
            if (n % 16 == 0)
                block[random.Next(64)] = short.MinValue;
            int lowBits = random.Next(5);
            ulong expected = 0;
            for (int k = 1; k < 64; k++)
            {
                if (Math.Abs((int)block[HuffmanScanDecoder.NaturalOrder[k]]) >> lowBits != 0)
                    expected |= 1UL << k;
            }
            context.Require(
                HuffmanScanEncoder.NonZeroAc(block, lowBits) == expected,
                "HuffmanScanEncoder.NonZeroAc differs from plain code"
            );
        }
    }

    private static void MultiplyEvenShift(CheckContext context)
    {
        Random random = context.Random(78);
        byte[] a = new byte[32],
            b = new byte[32];
        ulong[] counts = new ulong[4];
        for (int n = 0; n < 100_000; n++)
        {
            random.NextBytes(a);
            random.NextBytes(b);
            if (n % 8 == 0)
                a.AsSpan().Fill(0xFF);
            for (int i = 0; i < 4; i++)
                counts[i] = (ulong)random.Next(64);
            Vector256<uint> x = Vector256.Create<byte>(a).AsUInt32(),
                y = Vector256.Create<byte>(b).AsUInt32();
            Vector256<ulong> count = Vector256.Create<ulong>(counts);
            context.Require(
                SimdOps.MultiplyEvenShiftPortable(x.GetLower(), y.GetLower(), count.GetLower())
                    == SimdOps.MultiplyEvenShiftIsa(x.GetLower(), y.GetLower(), count.GetLower()),
                "SimdOps.MultiplyEvenShift: V128 Isa differs from Portable"
            );
            context.Require(
                SimdOps.MultiplyEvenShiftPortable(x, y, count) == SimdOps.MultiplyEvenShiftIsa(x, y, count),
                "SimdOps.MultiplyEvenShift: V256 Isa differs from Portable"
            );
        }
    }

    private static SimdWidth PathWidth(int path) => path < 3 ? SimdHarness.Widths[path] : SimdSupport.Detected;

    private static void AgreeAll<T>(CheckContext context, string label, T[][] results)
        where T : unmanaged
    {
        SimdHarness.Agree<T>(context, label, SimdWidth.V128, results[0], results[1], NaNRule.BitExact);
        SimdHarness.Agree<T>(context, label, SimdWidth.V256, results[0], results[2], NaNRule.BitExact);
        SimdHarness.Agree<T>(context, label + " (dispatched)", SimdSupport.Detected, results[0], results[3], NaNRule.BitExact);
    }

    // The first 64 blocks are the edge set; the rest are level-shifted samples, every eighth any 32-bit value.
    private static void FillFdctBlock(int block, Random random, int[] samples)
    {
        int kind = block < 64 ? block / 8 : (block % 8 == 0 ? 4 : -1);
        int position = random.Next(64);
        for (int i = 0; i < 64; i++)
        {
            int sign = random.Next(2) == 0 ? 1 : -1;
            samples[i] = kind switch
            {
                0 => -128,
                1 => 127,
                2 => sign > 0 ? 127 : -128,
                3 => ((i / 8) + (i % 8) + block) % 2 == 0 ? 127 : -128,
                4 => random.Next(int.MinValue, int.MaxValue),
                5 => random.Next(-(1 << 20), 1 << 20),
                6 => i == position ? sign * 127 : 0,
                7 => sign > 0 ? int.MaxValue : int.MinValue,
                _ => random.Next(-128, 128),
            };
        }
    }

    private static void FillFdctTable(int block, Random random, ushort[] table)
    {
        ushort[] edges = [0, 1, 2, 255, 1024, 4097, 8191, 8192, 8193, 32768, 65535];
        for (int i = 0; i < 64; i++)
        {
            table[i] = (block % 4) switch
            {
                0 => (ushort)random.Next(1, 256),
                1 => (ushort)random.Next(0, 65536),
                2 => (ushort)random.Next(1, 32768),
                _ => edges[random.Next(edges.Length)],
            };
        }
    }

    private static void InvertRow(CheckContext context)
    {
        const string label = "InvertKernel.ProcessRow";
        List<byte[]> rows = [];
        foreach (int length in SimdHarness.Lengths(32))
            rows.Add(SimdHarness.Integers<byte>(context.Random(100 + length), length));
        foreach (int length in new[] { 1024, 1023, 15 })
            rows.Add(SeededBytes(42, length));
        rows.Add(SeededBytes(7, 4096));
        rows.Add(SimdHarness.Integers<byte>(context.Random(43), 10_000));

        foreach (byte[] row in rows)
        {
            byte[][] results = new byte[4][];
            for (int path = 0; path < 4; path++)
            {
                Guarded<byte> source = Guarded<byte>.Copy(row);
                Guarded<byte> destination = Guarded<byte>.Zeroed(row.Length);
                switch (path)
                {
                    case 0:
                        InvertKernel.ProcessRow(source.Body, destination.Body, new NoArgs());
                        break;
                    case 1:
                        InvertKernel.ProcessRowV128(source.Body, destination.Body, new NoArgs());
                        break;
                    case 2:
                        InvertKernel.ProcessRowV256(source.Body, destination.Body, new NoArgs());
                        break;
                    default:
                        KernelRunner<InvertKernel, NoArgs>.Run(source.Body, destination.Body, new NoArgs());
                        break;
                }

                SimdHarness.Intact(context, label, PathWidth(path), destination);
                SimdHarness.Unchanged(context, label, PathWidth(path), source, row);
                results[path] = destination.Body.ToArray();
            }

            AgreeAll<byte>(context, label, results);
        }
    }

    private static byte[] SeededBytes(int seed, int length)
    {
        byte[] row = new byte[length];
        new Random(seed).NextBytes(row);
        return row;
    }

    private static readonly string[] JpegKernels =
    [
        "JpegColor.YCbCrToRgb",
        "JpegColor.RgbToYCbCr",
        "JpegResample.UpsampleH2V1Fancy",
        "JpegResample.UpsampleH2V2Fancy",
        "JpegResample.DownsampleH2V1",
        "JpegResample.DownsampleH2V2",
    ];

    private static void JpegKernel(CheckContext context, string kernel)
    {
        bool colour = kernel.StartsWith("JpegColor.", StringComparison.Ordinal);
        RgbLayout[] layouts = colour ? [RgbLayout.Rgb, RgbLayout.Rgba, RgbLayout.Bgra] : [RgbLayout.Rgb];
        foreach (RgbLayout layout in layouts)
        {
            int pixel = layout == RgbLayout.Rgb ? 3 : 4;
            Random random = context.Random(11);
            List<int> widths = [.. SimdHarness.Lengths(64).Where(w => w > 0)];
            for (int row = 0; row < 100_000; row++)
                widths.Add(random.Next(1, 132));

            foreach (int width in widths)
            {
                byte[][] inputs;
                int outputLength;
                switch (kernel)
                {
                    case "JpegColor.YCbCrToRgb":
                        inputs = [JpegRow(random, width), JpegRow(random, width), JpegRow(random, width)];
                        outputLength = width * pixel;
                        break;
                    case "JpegColor.RgbToYCbCr":
                        inputs = [JpegRow(random, width * pixel)];
                        outputLength = width * 3;
                        break;
                    case "JpegResample.UpsampleH2V1Fancy":
                        inputs = [JpegRow(random, width)];
                        outputLength = 2 * width;
                        break;
                    case "JpegResample.UpsampleH2V2Fancy":
                        inputs = [JpegRow(random, width), JpegRow(random, width)];
                        outputLength = 2 * width;
                        break;
                    case "JpegResample.DownsampleH2V1":
                        inputs = [JpegRow(random, random.Next(1, (2 * width) + 3))];
                        outputLength = width;
                        break;
                    default:
                        int length = random.Next(1, (2 * width) + 3);
                        inputs = [JpegRow(random, length), JpegRow(random, length)];
                        outputLength = width;
                        break;
                }

                JpegRun(context, kernel, layout, width, inputs, outputLength);
            }
        }

        if (colour)
            JpegColourSweep(context, kernel);
        else
            JpegResampleSweep(context, kernel);
    }

    private static void RunJpegKernel(string kernel, int path, RgbLayout layout, int width, Guarded<byte>[] s, Span<byte> output)
    {
        switch (kernel, path)
        {
            case ("JpegColor.YCbCrToRgb", 0):
                JpegColor.YCbCrToRgbScalar(s[0].Body, s[1].Body, s[2].Body, output, width, layout);
                break;
            case ("JpegColor.YCbCrToRgb", 1):
                JpegColor.YCbCrToRgbV128(s[0].Body, s[1].Body, s[2].Body, output, width, layout);
                break;
            case ("JpegColor.YCbCrToRgb", 2):
                JpegColor.YCbCrToRgbV256(s[0].Body, s[1].Body, s[2].Body, output, width, layout);
                break;
            case ("JpegColor.YCbCrToRgb", _):
                JpegColor.YCbCrToRgb(s[0].Body, s[1].Body, s[2].Body, output, width, layout);
                break;
            case ("JpegColor.RgbToYCbCr", _):
                Span<byte> y = output[..width];
                Span<byte> cb = output.Slice(width, width);
                Span<byte> cr = output.Slice(2 * width, width);
                if (path == 0)
                    JpegColor.RgbToYCbCrScalar(s[0].Body, width, layout, y, cb, cr);
                else if (path == 1)
                    JpegColor.RgbToYCbCrV128(s[0].Body, width, layout, y, cb, cr);
                else if (path == 2)
                    JpegColor.RgbToYCbCrV256(s[0].Body, width, layout, y, cb, cr);
                else
                    JpegColor.RgbToYCbCr(s[0].Body, width, layout, y, cb, cr);
                break;
            case ("JpegResample.UpsampleH2V1Fancy", 0):
                JpegResample.UpsampleH2V1FancyScalar(s[0].Body, width, output);
                break;
            case ("JpegResample.UpsampleH2V1Fancy", 1):
                JpegResample.UpsampleH2V1FancyV128(s[0].Body, width, output);
                break;
            case ("JpegResample.UpsampleH2V1Fancy", 2):
                JpegResample.UpsampleH2V1FancyV256(s[0].Body, width, output);
                break;
            case ("JpegResample.UpsampleH2V1Fancy", _):
                JpegResample.UpsampleH2V1Fancy(s[0].Body, width, output);
                break;
            case ("JpegResample.UpsampleH2V2Fancy", 0):
                JpegResample.UpsampleH2V2FancyScalar(s[0].Body, s[1].Body, width, output);
                break;
            case ("JpegResample.UpsampleH2V2Fancy", 1):
                JpegResample.UpsampleH2V2FancyV128(s[0].Body, s[1].Body, width, output);
                break;
            case ("JpegResample.UpsampleH2V2Fancy", 2):
                JpegResample.UpsampleH2V2FancyV256(s[0].Body, s[1].Body, width, output);
                break;
            case ("JpegResample.UpsampleH2V2Fancy", _):
                JpegResample.UpsampleH2V2Fancy(s[0].Body, s[1].Body, width, output);
                break;
            case ("JpegResample.DownsampleH2V1", 0):
                JpegResample.DownsampleH2V1Scalar(s[0].Body, width, output);
                break;
            case ("JpegResample.DownsampleH2V1", 1):
                JpegResample.DownsampleH2V1V128(s[0].Body, width, output);
                break;
            case ("JpegResample.DownsampleH2V1", 2):
                JpegResample.DownsampleH2V1V256(s[0].Body, width, output);
                break;
            case ("JpegResample.DownsampleH2V1", _):
                JpegResample.DownsampleH2V1(s[0].Body, width, output);
                break;
            case (_, 0):
                JpegResample.DownsampleH2V2Scalar(s[0].Body, s[1].Body, width, output);
                break;
            case (_, 1):
                JpegResample.DownsampleH2V2V128(s[0].Body, s[1].Body, width, output);
                break;
            case (_, 2):
                JpegResample.DownsampleH2V2V256(s[0].Body, s[1].Body, width, output);
                break;
            default:
                JpegResample.DownsampleH2V2(s[0].Body, s[1].Body, width, output);
                break;
        }
    }

    // A quarter of the samples saturate at 0 or 255.
    private static byte[] JpegRow(Random random, int length)
    {
        byte[] row = new byte[length];
        for (int i = 0; i < length; i++)
            row[i] = (byte)(random.Next(4) == 0 ? (random.Next(2) == 0 ? 0 : 255) : random.Next(256));
        return row;
    }

    private static void YCbCrMatrixConvert(CheckContext context)
    {
        foreach (int outputBits in new[] { 8, 16 })
        {
            Random random = context.Random(12);
            for (int row = 0; row < 100_000; row++)
            {
                int width = random.Next(1, 68);
                YCbCrStandard standard = (YCbCrStandard)random.Next(3);
                bool fullRange = random.Next(2) == 0;
                bool alpha = random.Next(2) == 0;
                int bits = random.Next(8, 17);
                // One row in eight carries samples above the depth's maximum, which every path masks alike.
                int max = random.Next(8) == 0 ? ushort.MaxValue : (1 << bits) - 1;
                ushort[] y = MatrixSamples(random, width, max);
                ushort[] cb = MatrixSamples(random, width, max);
                ushort[] cr = MatrixSamples(random, width, max);
                MatrixRow(context, y, cb, cr, bits, standard, fullRange, alpha, outputBits);
            }
        }

        Random configurations = context.Random(1205);
        foreach (int bits in new[] { 8, 10, 12, 16 })
        {
            foreach (YCbCrStandard standard in Enum.GetValues<YCbCrStandard>())
            {
                foreach (bool full in new[] { false, true })
                {
                    foreach (bool alpha in new[] { false, true })
                    {
                        int width = configurations.Next(900, 1100);
                        ushort[] y = new ushort[width];
                        ushort[] cb = new ushort[width];
                        ushort[] cr = new ushort[width];
                        for (int i = 0; i < width; i++)
                        {
                            y[i] = (ushort)configurations.Next(1 << bits);
                            cb[i] = (ushort)configurations.Next(1 << bits);
                            cr[i] = (ushort)configurations.Next(1 << bits);
                        }

                        MatrixRow(context, y, cb, cr, bits, standard, full, alpha, outputBits: 8);
                        MatrixRow(context, y, cb, cr, bits, standard, full, alpha, outputBits: 16);
                    }
                }
            }
        }
    }

    // An eighth of the samples sit at 0 or the maximum.
    private static ushort[] MatrixSamples(Random random, int length, int max)
    {
        ushort[] samples = new ushort[length];
        for (int i = 0; i < length; i++)
            samples[i] = (ushort)(random.Next(8) == 0 ? (random.Next(2) == 0 ? 0 : max) : random.Next(max + 1));
        return samples;
    }

    private static readonly string[] ConverterColour = ["Rgb", "Rgba", "Bgra", "Argb", "Abgr"];

    private static IEnumerable<(string From, string To)> ConverterPairs()
    {
        foreach (string from in ConverterColour)
        {
            foreach (string to in ConverterColour)
                yield return (from + "8", to + "8");
        }

        foreach (string gray in new[] { "Gray8", "GrayAlpha8" })
        {
            foreach (string to in ConverterColour)
                yield return (gray, to + "8");
        }

        foreach (string layout in (string[])["Gray", "GrayAlpha", .. ConverterColour])
        {
            yield return (layout + "8", layout + "16");
            yield return (layout + "16", layout + "8");
        }
    }

    private static void ConvertRows(CheckContext context)
    {
        const byte untouched = 0xCD;
        const int rowsPerCall = 4;
        const int maxWidth = 131;
        const int maxPadding = 7;
        int pairs = 0;
        foreach ((string fromName, string toName) in ConverterPairs())
        {
            pairs++;
            PixelFormat from = ConverterFormat(fromName);
            PixelFormat to = ConverterFormat(toName);
            string label = $"PixelConverter.ConvertRows ({fromName} to {toName})";
            Random random = context.Random(14);
            for (int call = 0; call < 100_000 / rowsPerCall; call++)
            {
                int width = call < 2 * 32 ? (call % maxWidth) + 1 : random.Next(1, maxWidth + 1);
                int sourceStride = from.MinStride(0, width) + random.Next(maxPadding + 1);
                int destinationStride = to.MinStride(0, width) + random.Next(maxPadding + 1);
                int sourceLength = (sourceStride * (rowsPerCall - 1)) + from.MinStride(0, width);
                int destinationLength = (destinationStride * (rowsPerCall - 1)) + to.MinStride(0, width);
                byte[] source = new byte[sourceLength];
                random.NextBytes(source);
                Guarded<byte> rows = Guarded<byte>.Copy(source);
                byte[][] results = new byte[4][];
                for (int path = 0; path < 4; path++)
                {
                    byte[] filled = new byte[destinationLength];
                    Array.Fill(filled, untouched);
                    Guarded<byte> output = Guarded<byte>.Copy(filled);
                    Span<byte> o = output.Body;
                    if (path == 0)
                        PixelConverter.ConvertRowsScalar(
                            from,
                            rows.Body,
                            sourceStride,
                            to,
                            o,
                            destinationStride,
                            width,
                            rowsPerCall
                        );
                    else if (path == 1)
                        PixelConverter.ConvertRowsV128(
                            from,
                            rows.Body,
                            sourceStride,
                            to,
                            o,
                            destinationStride,
                            width,
                            rowsPerCall
                        );
                    else if (path == 2)
                        PixelConverter.ConvertRowsV256(
                            from,
                            rows.Body,
                            sourceStride,
                            to,
                            o,
                            destinationStride,
                            width,
                            rowsPerCall
                        );
                    else
                        PixelConverter.ConvertRows(from, rows.Body, sourceStride, to, o, destinationStride, width, rowsPerCall);
                    SimdHarness.Intact(context, label, PathWidth(path), output);
                    SimdHarness.Unchanged(context, label, PathWidth(path), rows, source);
                    results[path] = output.Body.ToArray();
                }

                int rowBytes = to.MinStride(0, width);
                for (int row = 0; row < rowsPerCall - 1; row++)
                {
                    ReadOnlySpan<byte> padding = results[0]
                        .AsSpan((row * destinationStride) + rowBytes, destinationStride - rowBytes);
                    context.Require(!padding.ContainsAnyExcept(untouched), $"{label}: Scalar wrote into the row padding");
                }

                AgreeAll<byte>(context, $"{label}, width {width}, strides {sourceStride}/{destinationStride}", results);
            }
        }

        context.Require(pairs == 49, $"{pairs} conversion pairs, expected 49");
        ConvertSweep(context);
    }

    private static PixelFormat ConverterFormat(string name)
    {
        SampleType sample = name.EndsWith("16", StringComparison.Ordinal) ? SampleType.UInt16 : SampleType.UInt8;
        string layout = name.TrimEnd('8', '1', '6');
        return layout switch
        {
            "Gray" => new PixelFormat(ColorModel.Gray, sample),
            "GrayAlpha" => new PixelFormat(ColorModel.Gray, sample, AlphaMode.Straight),
            "Rgb" => new PixelFormat(ColorModel.Rgb, sample, channelOrder: ChannelOrder.Rgb),
            "Rgba" => new PixelFormat(ColorModel.Rgb, sample, AlphaMode.Straight, ChannelOrder.Rgb),
            "Bgra" => new PixelFormat(ColorModel.Rgb, sample, AlphaMode.Straight, ChannelOrder.Bgr),
            "Argb" => new PixelFormat(ColorModel.Rgb, sample, AlphaMode.Straight, ChannelOrder.Rgb, alphaFirst: true),
            _ => new PixelFormat(ColorModel.Rgb, sample, AlphaMode.Straight, ChannelOrder.Bgr, alphaFirst: true),
        };
    }

    private static byte[] JpegRun(
        CheckContext context,
        string kernel,
        RgbLayout layout,
        int width,
        byte[][] inputs,
        int outputLength
    )
    {
        byte[][] results = new byte[4][];
        for (int path = 0; path < 4; path++)
        {
            Guarded<byte>[] sources = [.. inputs.Select(i => Guarded<byte>.Copy(i))];
            Guarded<byte> output = Guarded<byte>.Zeroed(outputLength);
            RunJpegKernel(kernel, path, layout, width, sources, output.Body);
            SimdHarness.Intact(context, kernel, PathWidth(path), output);
            for (int i = 0; i < inputs.Length; i++)
                SimdHarness.Unchanged(context, kernel, PathWidth(path), sources[i], inputs[i]);
            results[path] = output.Body.ToArray();
        }

        AgreeAll<byte>(context, $"{kernel} ({layout}, width {width})", results);
        return results[0];
    }

    private static void JpegColourSweep(CheckContext context, string kernel)
    {
        Random random = context.Random(1203);
        long pixels = 0;
        while (pixels < 100_000)
        {
            int width = random.Next(1, 71);
            pixels += width;
            byte[] y = SeededBytes(random.Next(), width);
            byte[] cb = SeededBytes(random.Next(), width);
            byte[] cr = SeededBytes(random.Next(), width);
            if (random.Next(7) == 0)
            {
                Array.Fill(y, (byte)255);
                Array.Fill(cb, (byte)random.Next(256));
            }

            foreach (RgbLayout layout in new[] { RgbLayout.Rgb, RgbLayout.Rgba, RgbLayout.Bgra })
            {
                int pixel = layout == RgbLayout.Rgb ? 3 : 4;
                byte[] rgb = new byte[width * pixel];
                JpegColor.YCbCrToRgbScalar(y, cb, cr, rgb, width, layout);
                if (kernel == "JpegColor.YCbCrToRgb")
                {
                    rgb = JpegRun(context, kernel, layout, width, [y, cb, cr], width * pixel);
                    for (int i = 0; layout != RgbLayout.Rgb && i < width; i++)
                        context.Require(rgb[(i * 4) + 3] == 255, $"{kernel} ({layout}): pixel {i} is not opaque");
                }
                else
                {
                    JpegRun(context, kernel, layout, width, [rgb], width * 3);
                }
            }
        }
    }

    private static void JpegResampleSweep(CheckContext context, string kernel)
    {
        Random random = context.Random(1204);
        long samples = 0;
        while (samples < 100_000)
        {
            int width = random.Next(2, 90);
            samples += width * 4L;
            byte[] a = SeededBytes(random.Next(), width);
            byte[] b = SeededBytes(random.Next(), width);
            if (random.Next(9) == 0)
            {
                Array.Fill(a, (byte)255);
                Array.Fill(b, (byte)0);
            }

            byte[] wide = SeededBytes(random.Next(), width * 2);
            byte[] wide2 = SeededBytes(random.Next(), width * 2);
            switch (kernel)
            {
                case "JpegResample.UpsampleH2V1Fancy":
                    JpegRun(context, kernel, RgbLayout.Rgb, width, [a], width * 2);
                    break;
                case "JpegResample.UpsampleH2V2Fancy":
                    JpegRun(context, kernel, RgbLayout.Rgb, width, [a, b], width * 2);
                    break;
                case "JpegResample.DownsampleH2V1":
                    JpegRun(context, kernel, RgbLayout.Rgb, width, [wide], width);
                    break;
                default:
                    JpegRun(context, kernel, RgbLayout.Rgb, width, [wide, wide2], width);
                    break;
            }
        }
    }

    private static void MatrixRow(
        CheckContext context,
        ushort[] y,
        ushort[] cb,
        ushort[] cr,
        int bits,
        YCbCrStandard standard,
        bool fullRange,
        bool alpha,
        int outputBits
    )
    {
        const string label = "YCbCrMatrix.Convert";
        int width = y.Length;
        int length = width * (alpha ? 4 : 3);
        string config =
            $"{label} ({standard}, full range {fullRange}, {bits} to {outputBits} bits, width {width}, alpha {alpha})";
        Guarded<ushort> gy = Guarded<ushort>.Copy(y);
        Guarded<ushort> gcb = Guarded<ushort>.Copy(cb);
        Guarded<ushort> gcr = Guarded<ushort>.Copy(cr);
        if (outputBits == 8)
        {
            byte[][] results = new byte[4][];
            for (int path = 0; path < 4; path++)
            {
                Guarded<byte> output = Guarded<byte>.Zeroed(length);
                Span<byte> o = output.Body;
                if (path == 0)
                    YCbCrMatrix.ConvertScalar(gy.Body, gcb.Body, gcr.Body, bits, standard, fullRange, o, width, alpha);
                else if (path == 1)
                    YCbCrMatrix.ConvertV128(gy.Body, gcb.Body, gcr.Body, bits, standard, fullRange, o, width, alpha);
                else if (path == 2)
                    YCbCrMatrix.ConvertV256(gy.Body, gcb.Body, gcr.Body, bits, standard, fullRange, o, width, alpha);
                else
                    YCbCrMatrix.Convert(gy.Body, gcb.Body, gcr.Body, bits, standard, fullRange, o, width, alpha);
                SimdHarness.Intact(context, label, PathWidth(path), output);
                results[path] = output.Body.ToArray();
            }

            AgreeAll<byte>(context, config, results);
        }
        else
        {
            ushort[][] results = new ushort[4][];
            for (int path = 0; path < 4; path++)
            {
                Guarded<ushort> output = Guarded<ushort>.Zeroed(length);
                Span<ushort> o = output.Body;
                if (path == 0)
                    YCbCrMatrix.ConvertScalar(gy.Body, gcb.Body, gcr.Body, bits, standard, fullRange, o, width, alpha);
                else if (path == 1)
                    YCbCrMatrix.ConvertV128(gy.Body, gcb.Body, gcr.Body, bits, standard, fullRange, o, width, alpha);
                else if (path == 2)
                    YCbCrMatrix.ConvertV256(gy.Body, gcb.Body, gcr.Body, bits, standard, fullRange, o, width, alpha);
                else
                    YCbCrMatrix.Convert(gy.Body, gcb.Body, gcr.Body, bits, standard, fullRange, o, width, alpha);
                SimdHarness.Intact(context, label, PathWidth(path), output);
                results[path] = output.Body.ToArray();
            }

            AgreeAll<ushort>(context, config, results);
        }

        SimdHarness.Unchanged(context, label, SimdWidth.V256, gy, y);
        SimdHarness.Unchanged(context, label, SimdWidth.V256, gcb, cb);
        SimdHarness.Unchanged(context, label, SimdWidth.V256, gcr, cr);
    }

    private static readonly (PixelFormat From, PixelFormat To)[] ConverterSweepPairs = BuildConverterSweepPairs();

    private static (PixelFormat From, PixelFormat To)[] BuildConverterSweepPairs()
    {
        PixelFormat rgb8 = PixelFormat.Rgb8;
        PixelFormat rgba8 = PixelFormat.Rgba8;
        PixelFormat bgra8 = PixelFormat.Bgra8;
        PixelFormat argb8 = new(ColorModel.Rgb, SampleType.UInt8, AlphaMode.Straight, ChannelOrder.Rgb, true);
        PixelFormat abgr8 = new(ColorModel.Rgb, SampleType.UInt8, AlphaMode.Straight, ChannelOrder.Bgr, true);
        PixelFormat bgr8 = new(ColorModel.Rgb, SampleType.UInt8, AlphaMode.None, ChannelOrder.Bgr);
        return
        [
            (rgb8, bgra8),
            (rgb8, rgba8),
            (rgba8, bgra8),
            (bgra8, rgba8),
            (bgra8, rgb8),
            (rgba8, argb8),
            (argb8, abgr8),
            (abgr8, bgr8),
            (bgr8, rgb8),
            (PixelFormat.Gray8, rgb8),
            (PixelFormat.Gray8, bgra8),
            (PixelFormat.GrayAlpha8, rgba8),
            (rgb8, PixelFormat.Rgb16),
            (PixelFormat.Rgb16, rgb8),
            (PixelFormat.Gray8, PixelFormat.Gray16),
            (PixelFormat.Gray16, PixelFormat.Gray8),
            (rgba8, PixelFormat.Rgba16),
            (PixelFormat.Bgra16, bgra8),
        ];
    }

    private static void ConvertSweep(CheckContext context)
    {
        Random random = context.Random(1206);
        foreach ((PixelFormat from, PixelFormat to) in ConverterSweepPairs)
        {
            string label = $"PixelConverter.ConvertRows ({from} to {to})";
            context.Require(PixelConverter.CanConvert(from, to), $"{label}: CanConvert is false");
            long total = 0;
            while (total < 100_000)
            {
                int width = random.Next(1, 98);
                const int rows = 20;
                total += (long)width * rows;
                int sourceStride = (width * from.BytesPerPixel(0)) + random.Next(0, 5);
                int targetStride = (width * to.BytesPerPixel(0)) + random.Next(0, 5);
                byte[] source = SeededBytes(random.Next(), sourceStride * rows);
                Guarded<byte> rowsIn = Guarded<byte>.Copy(source);
                byte[] filled = new byte[targetStride * rows];
                Array.Fill(filled, (byte)0x5A);
                byte[][] results = new byte[4][];
                for (int path = 0; path < 4; path++)
                {
                    Guarded<byte> output = Guarded<byte>.Copy(filled);
                    Span<byte> o = output.Body;
                    if (path == 0)
                        PixelConverter.ConvertRowsScalar(from, rowsIn.Body, sourceStride, to, o, targetStride, width, rows);
                    else if (path == 1)
                        PixelConverter.ConvertRowsV128(from, rowsIn.Body, sourceStride, to, o, targetStride, width, rows);
                    else if (path == 2)
                        PixelConverter.ConvertRowsV256(from, rowsIn.Body, sourceStride, to, o, targetStride, width, rows);
                    else
                        PixelConverter.ConvertRows(from, rowsIn.Body, sourceStride, to, o, targetStride, width, rows);
                    SimdHarness.Intact(context, label, PathWidth(path), output);
                    SimdHarness.Unchanged(context, label, PathWidth(path), rowsIn, source);
                    results[path] = output.Body.ToArray();
                }

                AgreeAll<byte>(context, $"{label}, width {width}", results);
            }
        }
    }
}
