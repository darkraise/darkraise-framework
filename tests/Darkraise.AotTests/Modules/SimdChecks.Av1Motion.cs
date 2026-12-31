using Darkraise.Imaging.Codecs.Avif.Av1.Simd;

namespace Darkraise.AotTests.Modules;

// The kernels of AV1's motion compensation, run and compared as those of the encoder.
internal static partial class SimdChecks
{
    // A filter of 128 a side, and the fractions of samples of twelve bits.
    private const int MotionSide = 128;

    private static void RegisterAv1Motion(List<Check> checks)
    {
        checks.Add(new(AvifModule, "simd MotionSimd.Filter", MotionFilter));
        checks.Add(new(AvifModule, "simd MotionSimd.Mix", MotionMix));
        checks.Add(new(AvifModule, "simd MotionSimd.Mask", MotionMask));
        checks.Add(new(AvifModule, "simd MotionSimd.WarpAcross", MotionWarpAcross));
        checks.Add(new(AvifModule, "simd MotionSimd.WarpDown", MotionWarpDown));
    }

    private static void MotionFilter(CheckContext context)
    {
        Random random = context.Random(3601);
        for (int trial = 0; trial < 240; trial++)
        {
            int width = 2 << random.Next(7);
            int height = 1 + random.Next(9);
            int most = (1 << (8 + 2 * random.Next(3))) - 1;
            int fromStride = width + 7 + random.Next(9);
            int step = random.Next(2) == 0 ? 1 : fromStride;
            short[] from = Shorts(random, fromStride * (height + 8), trial % 3 == 0 ? -most : 0, most);
            short[] taps = Taps(random, trial % 4);
            int toStride = width + random.Next(5);
            var rounding = new Rounding(random.Next(1 << 8), 3 + random.Next(5), trial % 2 == 0 ? 0 : short.MinValue, 1 << 14);
            AvifAgree(
                context,
                $"MotionSimd.Filter {width} x {height} step {step}",
                () =>
                {
                    short[] to = new short[toStride * height];
                    MotionSimd.Filter(from, fromStride, step, to, toStride, width, height, taps, rounding);
                    return Fingerprint(to);
                }
            );
        }
    }

    private static void MotionMix(CheckContext context)
    {
        Random random = context.Random(3602);
        for (int trial = 0; trial < 120; trial++)
        {
            int width = 2 << random.Next(7);
            const int Height = 5;
            short[] first = Shorts(random, width * Height, short.MinValue, short.MaxValue);
            short[] second = Shorts(random, width * Height, short.MinValue, short.MaxValue);
            int share = random.Next(17);
            var rounding = new Rounding(random.Next(1 << 10), 4 + random.Next(5), 0, 1023);
            AvifAgree(
                context,
                $"MotionSimd.Mix {width}",
                () =>
                {
                    short[] to = new short[MotionSide * Height];
                    MotionSimd.Mix(first, second, to, MotionSide, width, Height, share, 16, rounding);
                    return Fingerprint(to);
                }
            );
        }
    }

    private static void MotionMask(CheckContext context)
    {
        Random random = context.Random(3603);
        for (int trial = 0; trial < 120; trial++)
        {
            int width = 2 << random.Next(7);
            const int Height = 5;
            short[] first = Shorts(random, width * Height, short.MinValue, short.MaxValue);
            short[] second = Shorts(random, width * Height, short.MinValue, short.MaxValue);
            byte[] mask = new byte[width * Height];
            for (int i = 0; i < mask.Length; i++)
                mask[i] = (byte)random.Next(65);
            var rounding = new Rounding(random.Next(1 << 10), 6 + random.Next(5), 0, 4095);
            AvifAgree(
                context,
                $"MotionSimd.Mask {width}",
                () =>
                {
                    short[] to = new short[MotionSide * Height];
                    MotionSimd.Mask(first, second, mask, to, MotionSide, width, Height, rounding);
                    return Fingerprint(to);
                }
            );
        }
    }

    private static void MotionWarpAcross(CheckContext context)
    {
        Random random = context.Random(3604);
        for (int trial = 0; trial < 200; trial++)
        {
            short[] samples = Shorts(random, 15, 0, 4095);
            short[] filters = [.. Enumerable.Range(0, 8).SelectMany(_ => Taps(random, 0))];
            int shift = 3 + random.Next(3);
            AvifAgree(
                context,
                "MotionSimd.WarpAcross",
                () =>
                {
                    short[] to = new short[8];
                    MotionSimd.WarpAcross(samples, filters, to, shift);
                    return Fingerprint(to);
                }
            );
        }
    }

    private static void MotionWarpDown(CheckContext context)
    {
        Random random = context.Random(3605);
        for (int trial = 0; trial < 200; trial++)
        {
            short[] rows = Shorts(random, 64, short.MinValue, short.MaxValue);
            short[] filters = [.. Enumerable.Range(0, 8).SelectMany(_ => Taps(random, 0))];
            var rounding = new Rounding(random.Next(1 << 10), 7 + random.Next(5), trial % 2 == 0 ? 0 : -8192, 8191);
            AvifAgree(
                context,
                "MotionSimd.WarpDown",
                () =>
                {
                    short[] to = new short[8];
                    MotionSimd.WarpDown(rows, filters, to, rounding);
                    return Fingerprint(to);
                }
            );
        }
    }

    // Eight taps whose sum is 128, the outer ones zero for some.
    private static short[] Taps(Random random, int zeros)
    {
        short[] taps = new short[8];
        int left = 128;
        for (int i = zeros; i < 8 - zeros; i++)
        {
            taps[i] = (short)random.Next(-20, 40);
            left -= taps[i];
        }

        taps[3] += (short)left;
        return taps;
    }

    private static short[] Shorts(Random random, int count, int low, int high)
    {
        short[] values = new short[count];
        for (int i = 0; i < count; i++)
        {
            values[i] = random.Next(8) switch
            {
                0 => (short)low,
                1 => (short)high,
                _ => (short)random.Next(low, high + 1),
            };
        }

        return values;
    }
}
