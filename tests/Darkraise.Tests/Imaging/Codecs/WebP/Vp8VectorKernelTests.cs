using Darkraise.Imaging.Codecs.WebP;
using Xunit;

namespace Darkraise.Imaging.Tests.Codecs.WebP;

public sealed class Vp8VectorKernelTests
{
    private const int Trials = 10_000;
    private const int Stride = 40;

    private static readonly string[] KernelNames =
    [
        "Transform",
        "SimpleVFilter16",
        "FilterLoop26",
        "FilterLoop24",
        "UpsampleLinePair",
    ];

    // Each kernel's 128-bit twin, and the dispatcher (which runs the twin on an accelerated host), against the scalar
    // body. No kernel has a 256-bit twin.
    public static TheoryData<string, string> Kernels()
    {
        var data = new TheoryData<string, string>();
        foreach (string kernel in KernelNames)
        {
            data.Add(kernel, "V128");
            data.Add(kernel, "dispatched");
        }
        return data;
    }

    [Theory]
    [MemberData(nameof(Kernels))]
    public void Kernel_agrees_with_scalar(string kernel, string path)
    {
        bool twin = path == "V128";
        var random = new Random(20261206 + Array.IndexOf(KernelNames, kernel));
        for (int trial = 0; trial < Trials; trial++)
        {
            (byte[] expected, byte[] actual) = kernel switch
            {
                "Transform" => Transform(random, twin),
                "SimpleVFilter16" => SimpleFilter(random, twin),
                "FilterLoop26" => ComplexFilter(random, twin, six: true),
                "FilterLoop24" => ComplexFilter(random, twin, six: false),
                _ => Upsample(random, twin),
            };
            if (!expected.AsSpan().SequenceEqual(actual))
            {
                int at = expected.AsSpan().CommonPrefixLength(actual);
                Assert.Fail($"{kernel} {path}, trial {trial}: byte {at} is {actual[at]}, scalar {expected[at]}");
            }
        }
    }

    // Coefficients over the whole short range (both paths wrap their 32-bit products alike) or the small values real
    // blocks hold, added to a random prediction.
    private static (byte[], byte[]) Transform(Random random, bool twin)
    {
        short[] input = new short[16];
        bool small = random.Next(2) == 0;
        for (int i = 0; i < 16; i++)
            input[i] = (short)(small ? random.Next(-2048, 2048) : random.Next(short.MinValue, short.MaxValue + 1));
        byte[] expected = new byte[4 * Vp8Dsp.Bps];
        random.NextBytes(expected);
        byte[] actual = (byte[])expected.Clone();
        int dst = random.Next(Vp8Dsp.Bps - 3);

        Vp8Dsp.TransformScalar(input, expected, dst);
        if (twin)
            Vp8Dsp.TransformV128(input, actual, dst);
        else
            Vp8Dsp.Transform(input, actual, dst);
        return (expected, actual);
    }

    // Eight rows of Stride bytes: a smooth surface with small steps (most lanes filter) or random bytes.
    private static byte[] Rows(Random random)
    {
        byte[] rows = new byte[8 * Stride];
        if (random.Next(4) == 0)
        {
            random.NextBytes(rows);
            return rows;
        }
        int spread = random.Next(1, 24);
        int level = random.Next(256);
        for (int i = 0; i < rows.Length; i++)
            rows[i] = (byte)Math.Clamp(level + random.Next(-spread, spread + 1), 0, 255);
        return rows;
    }

    private static (byte[], byte[]) SimpleFilter(Random random, bool twin)
    {
        byte[] expected = Rows(random);
        byte[] actual = (byte[])expected.Clone();
        int at = 4 * Stride + random.Next(Stride - 15);
        int thresh = random.Next(0, 130);

        Vp8Dsp.SimpleVFilter16Scalar(expected, at, Stride, thresh);
        if (twin)
            Vp8Dsp.SimpleVFilter16V128(actual, at, Stride, thresh);
        else
            Vp8Dsp.SimpleVFilter16(actual, at, Stride, thresh);
        return (expected, actual);
    }

    private static (byte[], byte[]) ComplexFilter(Random random, bool twin, bool six)
    {
        byte[] expected = Rows(random);
        byte[] actual = (byte[])expected.Clone();
        int size = random.Next(2) == 0 ? 8 : 16;
        int at = 4 * Stride + random.Next(Stride - size + 1);
        int thresh = random.Next(0, 130);
        int ithresh = random.Next(0, 64);
        int hevThresh = random.Next(0, 3);

        if (six)
        {
            Vp8Dsp.FilterLoop26Scalar(expected, at, Stride, 1, size, thresh, ithresh, hevThresh);
            if (twin)
                Vp8Dsp.FilterLoop26V128(actual, at, Stride, size, thresh, ithresh, hevThresh);
            else
                Vp8Dsp.FilterLoop26(actual, at, Stride, 1, size, thresh, ithresh, hevThresh);
        }
        else
        {
            Vp8Dsp.FilterLoop24Scalar(expected, at, Stride, 1, size, thresh, ithresh, hevThresh);
            if (twin)
                Vp8Dsp.FilterLoop24V128(actual, at, Stride, size, thresh, ithresh, hevThresh);
            else
                Vp8Dsp.FilterLoop24(actual, at, Stride, 1, size, thresh, ithresh, hevThresh);
        }
        return (expected, actual);
    }

    // A row pair (or a top row alone) of 1 to 40 pixels from random luma and chroma.
    private static (byte[], byte[]) Upsample(Random random, bool twin)
    {
        int len = random.Next(1, 41);
        int uvLen = (len + 1) / 2;
        bool bottom = random.Next(4) != 0;
        byte[] topY = Bytes(random, len);
        byte[] bottomY = bottom ? Bytes(random, len) : [];
        byte[] topU = Bytes(random, uvLen);
        byte[] topV = Bytes(random, uvLen);
        byte[] curU = Bytes(random, uvLen);
        byte[] curV = Bytes(random, uvLen);
        byte[] expected = new byte[8 * len];
        byte[] actual = new byte[8 * len];
        Span<byte> bottomExpected = bottom ? expected.AsSpan(4 * len) : default;
        Span<byte> bottomActual = bottom ? actual.AsSpan(4 * len) : default;

        Vp8Upsampler.UpsampleLinePairScalar(
            topY,
            bottomY,
            topU,
            topV,
            curU,
            curV,
            expected.AsSpan(0, 4 * len),
            bottomExpected,
            len
        );
        if (twin)
            Vp8Upsampler.UpsampleLinePairV128(
                topY,
                bottomY,
                topU,
                topV,
                curU,
                curV,
                actual.AsSpan(0, 4 * len),
                bottomActual,
                len
            );
        else
            Vp8Upsampler.UpsampleLinePair(topY, bottomY, topU, topV, curU, curV, actual.AsSpan(0, 4 * len), bottomActual, len);
        return (expected, actual);
    }

    private static byte[] Bytes(Random random, int length)
    {
        byte[] bytes = new byte[length];
        random.NextBytes(bytes);
        return bytes;
    }
}
