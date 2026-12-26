using System.Buffers.Binary;
using System.Globalization;
using System.Runtime.InteropServices;
using Darkraise.Imaging.Codecs.JpegXl.Bitstream;
using Darkraise.Imaging.Codecs.JpegXl.Color;
using Darkraise.Imaging.Codecs.JpegXl.Encoding.Modular;
using Darkraise.Imaging.Codecs.JpegXl.Encoding.VarDct;
using Darkraise.Imaging.Codecs.JpegXl.VarDct;
using Darkraise.IO;
using Xunit;

namespace Darkraise.Imaging.Tests.Codecs.JpegXl.Encoding;

public sealed class JxlXybTests
{
    private const int NoiseStride = 264;

    // The colorants of sRGB and Display P3 and the D65 to D50 adaptation, as ICC profiles hold them.
    private static readonly double[] SrgbColorants =
    [
        0.4360747,
        0.2225045,
        0.0139322,
        0.3850649,
        0.7168786,
        0.0971045,
        0.1430804,
        0.0606169,
        0.7141733,
    ];

    private static readonly double[] P3Colorants =
    [
        0.5151187,
        0.2411892,
        -0.0010505,
        0.2919778,
        0.6922441,
        0.0418782,
        0.1571035,
        0.0665668,
        0.7840713,
    ];

    private static readonly double[] Bt2020Colorants =
    [
        0.6734241,
        0.2790177,
        -0.0019300,
        0.1656411,
        0.6753402,
        0.0299784,
        0.1251286,
        0.0456377,
        0.7973330,
    ];

    private static readonly double[] D65ToD50 =
    [
        1.0478112,
        0.0228866,
        -0.0501270,
        0.0295424,
        0.9904844,
        -0.0170491,
        -0.0092345,
        0.0150436,
        0.7521316,
    ];

    private static readonly double[] D50 = [0.9642, 1, 0.8249];

    // Conversion

    // Bit for bit. The trace is taken after libjxl has cleared the invisible samples, which JxlLossyPipeline does, so a
    // picture with alpha is compared where it is visible.
    [Theory]
    [InlineData("lossy-photo-d1-e7")]
    [InlineData("lossy-graphic-d1-e7")]
    [InlineData("lossy-odd-d1-e7")]
    [InlineData("lossy-gray8-d1-e7")]
    [InlineData("lossy-gradient-d1-e7")]
    [InlineData("lossy-gray16-d1-e7")]
    [InlineData("lossy-rgb16-d1-e7")]
    [InlineData("lossy-alpha-d1-e7")]
    [InlineData("lossy-alpha16-d1-e7")]
    [InlineData("lossy-tiny-d1-e7")]
    [InlineData("lossy-row-d1-e7")]
    [InlineData("lossy-wide-d1-e7")]
    public void A_picture_in_srgb_becomes_the_reference_xyb(string id)
    {
        JxlEncodeImage source = JxlForwardTransformTests.ReadPnm(JxlEncodeCorpus.Source(id));
        int[]? alpha = source.Channels.Count is 2 or 4 ? source.Channels[^1].Samples : null;

        JxlXybImage image = Convert(source, JxlInputProfile.Srgb(gray: source.Channels.Count < 3));

        JxlEncodeTrace trace = JxlEncodeCorpus.Trace(id);
        for (int c = 0; c < 3; c++)
        {
            Assert.Equal<int[]>(trace.Dims($"xyb/{c}"), [image.PaddedHeight, image.Stride]);
            float[] expected = trace.Values<float>($"xyb/{c}");
            Assert.Empty(
                Enumerable
                    .Range(0, expected.Length)
                    .Where(i => alpha is null || alpha[SampleOf(image, i)] != 0)
                    .Where(i => BitConverter.SingleToInt32Bits(expected[i]) != BitConverter.SingleToInt32Bits(image.Planes[c][i]))
                    .Select(i => $"{i}: {expected[i]:R}, ours {image.Planes[c][i]:R}")
            );
        }
    }

    // 2^-12, not equality: skcms, which gives the reference its linear light here, approximates the power function and is
    // off by up to 2.86e-4, where ours is exact (A_profile_is_followed_by_the_exact_function_of_its_curve). X is half the
    // difference of the two values whose half sum is Y, so Y is the measure of its error.
    [Theory]
    [InlineData("lossy-odd-p3-d1-e7")]
    [InlineData("lossy-odd-adobe-d1-e7")]
    [InlineData("lossy-gray8-profile-d1-e7")]
    public void A_picture_with_a_profile_becomes_the_reference_xyb(string id)
    {
        const double tolerance = 1.0 / (1 << 12);
        JxlInputProfile profile = JxlInputProfile.Read(JxlEncodeCorpus.Profile(id))!;

        JxlXybImage image = Convert(JxlForwardTransformTests.ReadPnm(JxlEncodeCorpus.Source(id)), profile);

        JxlEncodeTrace trace = JxlEncodeCorpus.Trace(id);
        float[] luma = trace.Values<float>("xyb/1");
        for (int c = 0; c < 3; c++)
        {
            float[] expected = trace.Values<float>($"xyb/{c}");
            float[] scale = c == 0 ? luma : expected;
            double largest = Enumerable
                .Range(0, expected.Length)
                .Max(i => Math.Abs((double)expected[i] - image.Planes[c][i]) / Math.Abs(scale[i]));
            Assert.True(largest <= tolerance, $"xyb/{c} differs by {largest:E2} of its value.");
        }
    }

    [Fact]
    public void Samples_past_the_picture_repeat_its_last_column_and_row()
    {
        var image = new JxlXybImage(9, 2);
        float[] row = [0, 0.125f, 0.25f, 0.375f, 0.5f, 0.625f, 0.75f, 0.875f, 1];

        JxlXybConverter.ConvertRow(row, row, row, image, 0);
        JxlXybConverter.ConvertRow(row, row, row, image, 1);
        JxlXybConverter.Pad(image);

        // A gray's Y is the cube root of its light and the bias, less the root of the bias.
        Assert.Equal(16, image.Stride);
        Assert.Equal(8, image.PaddedHeight);
        Assert.Equal(0.8453086, image.Planes[1][8], 1e-6);
        Assert.Equal(0.6397483, image.Planes[1][4], 1e-6);
        Assert.All(image.Planes, plane => Assert.All(plane[8..16], value => Assert.Equal(plane[8], value)));
        Assert.All(
            image.Planes,
            plane => Assert.All(Enumerable.Range(1, 7), y => Assert.Equal(plane[..16], plane[(y * 16)..((y + 1) * 16)]))
        );
    }

    // Transforms

    // CRC-32 over the bits of the reference's coefficients and of the DC it takes from them, for the same noise.
    [Theory]
    [InlineData(nameof(JxlAcStrategyType.Dct), 0x40C2F97Du, 0xB75D3E4Fu)]
    [InlineData(nameof(JxlAcStrategyType.Identity), 0x8678675Du, 0xEF3E2E19u)]
    [InlineData(nameof(JxlAcStrategyType.Dct2X2), 0x9FD2EB14u, 0xB75D3E4Fu)]
    [InlineData(nameof(JxlAcStrategyType.Dct4X4), 0x5422BD70u, 0xB75D3E4Fu)]
    [InlineData(nameof(JxlAcStrategyType.Dct16X16), 0x85ECFF76u, 0x67F79005u)]
    [InlineData(nameof(JxlAcStrategyType.Dct32X32), 0x3D830B56u, 0xE7C74A5Eu)]
    [InlineData(nameof(JxlAcStrategyType.Dct16X8), 0x3B7AEF60u, 0xA8DE0332u)]
    [InlineData(nameof(JxlAcStrategyType.Dct8X16), 0x2AF87993u, 0x993438FFu)]
    [InlineData(nameof(JxlAcStrategyType.Dct32X8), 0x72CD7FD1u, 0x5CE65B07u)]
    [InlineData(nameof(JxlAcStrategyType.Dct8X32), 0x89C4810Bu, 0x5CA70914u)]
    [InlineData(nameof(JxlAcStrategyType.Dct32X16), 0x6E73F766u, 0x9369D1CDu)]
    [InlineData(nameof(JxlAcStrategyType.Dct16X32), 0xACB04764u, 0xD1C77785u)]
    [InlineData(nameof(JxlAcStrategyType.Dct4X8), 0x26B0C0A7u, 0xB75D3E4Fu)]
    [InlineData(nameof(JxlAcStrategyType.Dct8X4), 0x6C0A2C35u, 0xB75D3E4Fu)]
    [InlineData(nameof(JxlAcStrategyType.Afv0), 0x3CCD7444u, 0xB75D3E4Fu)]
    [InlineData(nameof(JxlAcStrategyType.Afv1), 0xE704B69Du, 0xB75D3E4Fu)]
    [InlineData(nameof(JxlAcStrategyType.Afv2), 0xB62D22CAu, 0xB75D3E4Fu)]
    [InlineData(nameof(JxlAcStrategyType.Afv3), 0xFEBA9DB2u, 0xB75D3E4Fu)]
    [InlineData(nameof(JxlAcStrategyType.Dct64X64), 0x391D3577u, 0x3B57F3F8u)]
    [InlineData(nameof(JxlAcStrategyType.Dct64X32), 0x7E810190u, 0xD7E00699u)]
    [InlineData(nameof(JxlAcStrategyType.Dct32X64), 0xDF294F8Eu, 0x0F1D71B7u)]
    [InlineData(nameof(JxlAcStrategyType.Dct128X128), 0xCD59BB91u, 0xDE06D2E0u)]
    [InlineData(nameof(JxlAcStrategyType.Dct128X64), 0xA3929C0Du, 0xA13DAB4Eu)]
    [InlineData(nameof(JxlAcStrategyType.Dct64X128), 0x23599601u, 0x32BF190Fu)]
    [InlineData(nameof(JxlAcStrategyType.Dct256X256), 0xD209AA91u, 0x5FE07751u)]
    [InlineData(nameof(JxlAcStrategyType.Dct256X128), 0x35994321u, 0xA470FEDAu)]
    [InlineData(nameof(JxlAcStrategyType.Dct128X256), 0xC6A72EC6u, 0x5DFA09B9u)]
    public void A_strategy_gives_the_reference_coefficients(string name, uint coefficients, uint dc)
    {
        JxlAcStrategyType strategy = Enum.Parse<JxlAcStrategyType>(name);
        int columns = JxlAcStrategy.CoveredBlocksX(strategy);
        int rows = JxlAcStrategy.CoveredBlocksY(strategy);
        var transforms = new JxlForwardTransforms();
        float[] actual = new float[rows * columns * 64];
        float[] actualDc = new float[rows * columns];

        transforms.FromPixels(strategy, Noise(), 0, NoiseStride, actual);
        transforms.DcFromLowestFrequencies(strategy, actual, actualDc, 0, columns);

        Assert.Equal(coefficients, Crc32.Compute(MemoryMarshal.AsBytes(actual.AsSpan())));
        Assert.Equal(dc, Crc32.Compute(MemoryMarshal.AsBytes(actualDc.AsSpan())));
    }

    // The expected values are the products of the cosines, and of the AFV basis, in double precision.
    [Theory]
    [InlineData(
        nameof(JxlAcStrategyType.Dct),
        5,
        2,
        new[] { 0, 1, 8, 9, 19 },
        new[] { 0.015625, 0.0122764837, -0.0122764837, -0.00964557137, 0.0117290712 }
    )]
    [InlineData(nameof(JxlAcStrategyType.Identity), 5, 2, new[] { 0, 1, 8, 35 }, new[] { 0.015625, 0.015625, -0.015625, 1.0 })]
    [InlineData(
        nameof(JxlAcStrategyType.Dct2X2),
        5,
        2,
        new[] { 0, 1, 8, 14, 17 },
        new[] { 0.015625, 0.015625, -0.015625, 0.25, 0.0625 }
    )]
    [InlineData(
        nameof(JxlAcStrategyType.Dct4X4),
        5,
        2,
        new[] { 0, 1, 8, 17, 19 },
        new[] { 0.015625, 0.015625, -0.015625, 0.0338247563, -0.0183058262 }
    )]
    [InlineData(
        nameof(JxlAcStrategyType.Dct16X16),
        11,
        5,
        new[] { 0, 1, 16, 17, 35 },
        new[] { 0.00390625, 0.00260412367, -0.00350456088, -0.00233633534, 0.00151680397 }
    )]
    [InlineData(
        nameof(JxlAcStrategyType.Dct32X32),
        19,
        9,
        new[] { 0, 1, 32, 33, 67 },
        new[] { 0.0009765625, 0.000822701207, -0.000465267773, -0.000391962991, 0.00142153009 }
    )]
    [InlineData(
        nameof(JxlAcStrategyType.Dct16X8),
        7,
        5,
        new[] { 0, 1, 16, 17, 35 },
        new[] { 0.0078125, 0.00520824733, -0.0108362488, -0.00722404657, -0.0143661063 }
    )]
    [InlineData(
        nameof(JxlAcStrategyType.Dct8X16),
        11,
        3,
        new[] { 0, 1, 16, 17, 35 },
        new[] { 0.0078125, -0.00700912177, 0.0021554639, -0.00193381235, -0.0127310782 }
    )]
    [InlineData(
        nameof(JxlAcStrategyType.Dct32X8),
        7,
        9,
        new[] { 0, 1, 32, 33, 67 },
        new[] { 0.00390625, 0.00329080483, -0.0054181244, -0.00456447742, -0.00679588508 }
    )]
    [InlineData(
        nameof(JxlAcStrategyType.Dct8X32),
        19,
        3,
        new[] { 0, 1, 32, 33, 67 },
        new[] { 0.00390625, -0.00186107109, 0.00107773195, -0.000513468359, -0.00619092115 }
    )]
    [InlineData(
        nameof(JxlAcStrategyType.Dct32X16),
        11,
        9,
        new[] { 0, 1, 32, 33, 67 },
        new[] { 0.001953125, 0.00164540241, -0.00175228044, -0.00147620171, 0.000717523964 }
    )]
    [InlineData(
        nameof(JxlAcStrategyType.Dct16X32),
        19,
        5,
        new[] { 0, 1, 32, 33, 67 },
        new[] { 0.001953125, -0.000930535546, 0.00130206183, -0.000620346787, -0.00186143939 }
    )]
    [InlineData(
        nameof(JxlAcStrategyType.Dct4X8),
        5,
        2,
        new[] { 0, 1, 8, 16, 17 },
        new[] { 0.015625, -0.0245529674, 0.015625, -0.0169123781, 0.0132879702 }
    )]
    [InlineData(
        nameof(JxlAcStrategyType.Dct8X4),
        5,
        2,
        new[] { 0, 1, 8, 10, 11 },
        new[] { 0.015625, 0.0, -0.015625, -0.0169123781, -0.0433449952 }
    )]
    [InlineData(
        nameof(JxlAcStrategyType.Afv0),
        5,
        2,
        new[] { 0, 1, 8, 17, 19 },
        new[] { 0.015625, -0.03125, 0.015625, 0.0338247563, -0.0183058262 }
    )]
    [InlineData(
        nameof(JxlAcStrategyType.Afv1),
        5,
        2,
        new[] { 0, 1, 8, 18, 20 },
        new[] { 0.015625, 0.03125, 0.015625, -0.0643507166, 0.110741658 }
    )]
    [InlineData(
        nameof(JxlAcStrategyType.Afv2),
        5,
        2,
        new[] { 0, 1, 8, 10, 11 },
        new[] { 0.015625, 0.0, -0.015625, -0.0169123781, 0.0433449952 }
    )]
    [InlineData(
        nameof(JxlAcStrategyType.Afv3),
        5,
        2,
        new[] { 0, 1, 8, 10, 11 },
        new[] { 0.015625, 0.0, -0.015625, -0.0169123781, 0.0433449952 }
    )]
    [InlineData(
        nameof(JxlAcStrategyType.Dct64X64),
        35,
        17,
        new[] { 0, 1, 64, 65, 131 },
        new[] { 0.000244140625, 0.000225519017, -5.90274955e-05, -5.4525226e-05, 0.000388411553 }
    )]
    [InlineData(
        nameof(JxlAcStrategyType.Dct64X32),
        19,
        17,
        new[] { 0, 1, 64, 65, 131 },
        new[] { 0.00048828125, 0.000451038034, -0.000232633887, -0.000214889945, 0.00063777406 }
    )]
    [InlineData(
        nameof(JxlAcStrategyType.Dct32X64),
        35,
        9,
        new[] { 0, 1, 64, 65, 131 },
        new[] { 0.00048828125, -0.000118054991, 0.000411350603, -9.94549592e-05, -0.000139727337 }
    )]
    [InlineData(
        nameof(JxlAcStrategyType.Dct128X128),
        67,
        33,
        new[] { 0, 1, 128, 129, 259 },
        new[] { 6.10351562e-05, 5.87472633e-05, -7.4057448e-06, -7.12814165e-06, 9.39017256e-05 }
    )]
    [InlineData(
        nameof(JxlAcStrategyType.Dct128X64),
        35,
        33,
        new[] { 0, 1, 128, 129, 259 },
        new[] { 0.000122070312, 0.000117494527, -2.95137478e-05, -2.84074297e-05, 0.000179467408 }
    )]
    [InlineData(
        nameof(JxlAcStrategyType.Dct64X128),
        67,
        17,
        new[] { 0, 1, 128, 129, 259 },
        new[] { 0.000122070312, -1.48114896e-05, 0.000112759508, -1.36817565e-05, -9.13001933e-06 }
    )]
    [InlineData(
        nameof(JxlAcStrategyType.Dct256X256),
        131,
        65,
        new[] { 0, 1, 256, 257, 515 },
        new[] { 1.52587891e-05, 1.49753395e-05, -9.26572652e-07, -9.09360501e-07, 2.26535177e-05 }
    )]
    [InlineData(
        nameof(JxlAcStrategyType.Dct256X128),
        67,
        65,
        new[] { 0, 1, 256, 257, 515 },
        new[] { 3.05175781e-05, 2.99506791e-05, -3.7028724e-06, -3.63408729e-06, 4.48052233e-05 }
    )]
    [InlineData(
        nameof(JxlAcStrategyType.Dct128X256),
        131,
        33,
        new[] { 0, 1, 256, 257, 515 },
        new[] { 3.05175781e-05, -1.8531453e-06, 2.93736316e-05, -1.78368045e-06, -5.76959683e-07 }
    )]
    public void One_sample_gives_the_coefficients_of_the_definition(string name, int x, int y, int[] indices, double[] expected)
    {
        JxlAcStrategyType strategy = Enum.Parse<JxlAcStrategyType>(name);
        int columns = JxlAcStrategy.CoveredBlocksX(strategy) * 8;
        int rows = JxlAcStrategy.CoveredBlocksY(strategy) * 8;
        float[] pixels = new float[rows * columns];
        pixels[(y * columns) + x] = 1;
        float[] coefficients = new float[rows * columns];

        new JxlForwardTransforms().FromPixels(strategy, pixels, 0, columns, coefficients);

        for (int i = 0; i < indices.Length; i++)
        {
            Assert.Equal(expected[i], coefficients[indices[i]], 1e-7);
        }
    }

    [Fact]
    public void Every_strategy_is_undone_by_the_decoder()
    {
        var transforms = new JxlForwardTransforms();
        var inverse = new JxlTransforms();
        float[] pixels = Noise();
        foreach (JxlAcStrategyType strategy in Enum.GetValues<JxlAcStrategyType>())
        {
            int columns = JxlAcStrategy.CoveredBlocksX(strategy) * 8;
            int rows = JxlAcStrategy.CoveredBlocksY(strategy) * 8;
            float[] coefficients = new float[rows * columns];
            float[] back = new float[rows * columns];

            transforms.FromPixels(strategy, pixels, 0, NoiseStride, coefficients);
            inverse.ToPixels(strategy, coefficients, 0, back, 0, columns);

            double largest = 0;
            for (int i = 0; i < back.Length; i++)
            {
                double sample = pixels[(i / columns * NoiseStride) + (i % columns)];
                largest = Math.Max(largest, Math.Abs(back[i] - sample));
            }

            Assert.True(largest <= 1e-4, $"{strategy} is off by {largest:E2}.");
        }
    }

    [Fact]
    public void A_transform_does_not_allocate_after_its_first_call()
    {
        var transforms = new JxlForwardTransforms();
        float[] pixels = Noise();
        float[] coefficients = new float[256 * 256];
        float[] dc = new float[32 * 32];
        void RunAll()
        {
            foreach (
                JxlAcStrategyType strategy in (ReadOnlySpan<JxlAcStrategyType>)
                    [JxlAcStrategyType.Dct, JxlAcStrategyType.Afv3, JxlAcStrategyType.Dct4X8, JxlAcStrategyType.Dct256X256]
            )
            {
                transforms.FromPixels(strategy, pixels, 0, NoiseStride, coefficients);
                transforms.DcFromLowestFrequencies(strategy, coefficients, dc, 0, 32);
            }
        }

        RunAll();
        long before = GC.GetAllocatedBytesForCurrentThread();
        RunAll();

        Assert.Equal(0, GC.GetAllocatedBytesForCurrentThread() - before);
    }

    // Profiles

    [Theory]
    [InlineData("lossy-odd-p3-d1-e7")]
    [InlineData("lossy-odd-adobe-d1-e7")]
    [InlineData("lossy-gray8-profile-d1-e7")]
    public void A_profile_is_stated_as_the_reference_states_it(string id)
    {
        JxlColorEncoding expected = JxlHeader
            .Read(JxlEncodeCorpus.Encoded(id), new JxlReadLimits(int.MaxValue, int.MaxValue))
            .Codec.Image.ColorEncoding;

        Assert.Equal(expected, JxlInputProfile.Read(JxlEncodeCorpus.Profile(id))!.Encoding);
    }

    // What the reference encoder writes into the header of a picture with the profile.
    [Theory]
    [InlineData("p3", "Rgb D65 P3 Srgb Perceptual")]
    [InlineData("p3, saturation", "Rgb D65 P3 Srgb Saturation")]
    [InlineData("p3, absolute in the other byte order", "Rgb D65 P3 Srgb Absolute")]
    [InlineData("p3 without adaptation", "Rgb D65 P3 Srgb Perceptual")]
    [InlineData("srgb", "Rgb D65 Srgb Srgb Perceptual")]
    [InlineData("srgb table", "Rgb D65 Srgb Srgb Perceptual")]
    [InlineData("rec709 function without adaptation", "Rgb D65 Srgb Bt709 Perceptual")]
    [InlineData("srgb primaries, linear", "Rgb D65 Srgb Linear Perceptual")]
    [InlineData("p3, gamma 2.6", "Rgb D65 P3 Dci Perceptual")]
    [InlineData("d50 white", "Rgb (345703,358538) (682041,319353)(284548,674632)(155896,66062) Gamma 4545461 Perceptual")]
    [InlineData("three gammas", "Rgb by its profile")]
    [InlineData("an odd table", "Rgb by its profile")]
    [InlineData("bt2100 by cicp", "Rgb D65 Bt2100 Bt709 Perceptual")]
    [InlineData("p3 dci by cicp", "Rgb Dci P3 Dci Perceptual")]
    [InlineData("unknown primaries by cicp", "Rgb D65 P3 Srgb Perceptual")]
    [InlineData("p3 beside a table for saturation", "Rgb D65 P3 Srgb Perceptual")]
    [InlineData("gray gamma 2.2", "Gray D65 Gamma 4545461 Perceptual")]
    [InlineData("gray gamma 1.8 as a number", "Gray D65 Gamma 5553146 Perceptual")]
    [InlineData("gray function of type 1", "Gray by its profile")]
    [InlineData("gray function of type 2", "Gray by its profile")]
    [InlineData("gray function of type 4", "Gray by its profile")]
    [InlineData("gray table of three", "Gray by its profile")]
    public void A_built_profile_is_stated_as_the_reference_states_it(string profile, string expected)
    {
        Assert.Equal(expected, Describe(JxlInputProfile.Read(BuiltProfile(profile))!.Encoding));
    }

    [Theory]
    [InlineData("pq by cicp")]
    [InlineData("hlg by cicp")]
    [InlineData("gray pq by curve")]
    [InlineData("gray hlg by curve")]
    [InlineData("bt2020 pq by curve")]
    [InlineData("bt2020 hlg by curve")]
    [InlineData("p3 pq by curve")]
    [InlineData("srgb primaries, hlg by curve")]
    [InlineData("wide gamut pq by curve")]
    [InlineData("lookup table only")]
    [InlineData("lookup table alone, cmyk")]
    [InlineData("cmyk")]
    [InlineData("lab")]
    public void A_profile_without_a_matrix_and_plain_curves_is_none_of_ours(string profile) =>
        Assert.Null(JxlInputProfile.Read(BuiltProfile(profile)));

    // The colours of such a profile are the table's, which the matrix may only come near.
    [Theory]
    [InlineData("p3 beside a perceptual table")]
    [InlineData("p3 beside a colorimetric table")]
    [InlineData("p3 by cicp beside a perceptual table")]
    [InlineData("gray curve beside a perceptual table")]
    public void A_profile_with_a_table_is_not_read_through_its_curves(string profile) =>
        Assert.Null(JxlInputProfile.Read(BuiltProfile(profile)));

    [Theory]
    [InlineData("no signature")]
    [InlineData("version 5")]
    [InlineData("intent 4")]
    [InlineData("no white point")]
    [InlineData("white point of zeros")]
    [InlineData("adaptation of zeros")]
    [InlineData("primary next to zero")]
    [InlineData("illuminant d65")]
    [InlineData("one curve missing")]
    [InlineData("tag past the end")]
    [InlineData("tag that wraps around")]
    [InlineData("tag of three bytes")]
    [InlineData("tag count past the end")]
    [InlineData("curve longer than its tag")]
    [InlineData("curve of 65537 entries")]
    [InlineData("curve of an unknown type")]
    [InlineData("function of an unknown type")]
    [InlineData("function shorter than its type")]
    [InlineData("function that falls")]
    [InlineData("function with no slope")]
    [InlineData("function past every number")]
    public void A_damaged_profile_is_none(string profile) => Assert.Null(JxlInputProfile.Read(BuiltProfile(profile)));

    // Cut short as a file is, then with the size in its header cut too, which gets past the first check.
    [Theory]
    [InlineData("p3")]
    [InlineData("srgb table")]
    [InlineData("gray gamma 2.2")]
    public void A_profile_cut_at_any_byte_is_none_or_whole(string profile)
    {
        byte[] whole = BuiltProfile(profile);
        for (int length = 0; length < whole.Length; length++)
        {
            byte[] cut = whole[..length];
            Assert.Null(JxlInputProfile.Read(cut));
            if (length >= 4)
            {
                BinaryPrimitives.WriteInt32BigEndian(cut, length);
                Assert.Null(JxlInputProfile.Read(cut));
            }
        }
    }

    [Theory]
    [InlineData("p3")]
    [InlineData("rec709 function without adaptation")]
    [InlineData("gray gamma 2.2")]
    public void A_profile_with_a_wrong_byte_is_read_or_none(string profile)
    {
        byte[] whole = BuiltProfile(profile);
        ushort[] samples = [0, 1, 128, 254, 255];
        float[] red = new float[5];
        float[] green = new float[5];
        float[] blue = new float[5];
        for (int i = 0; i < whole.Length; i++)
        {
            byte kept = whole[i];
            foreach (byte wrong in (ReadOnlySpan<byte>)[0, 1, 0x7F, 0x80, 0xFF])
            {
                whole[i] = wrong;
                JxlInputProfile.Read(whole)?.Linearize(samples, samples, samples, 255, red, green, blue);
                Assert.All([.. red, .. green, .. blue], value => Assert.True(float.IsFinite(value), $"Byte {i}: {wrong}."));
            }

            whole[i] = kept;
        }
    }

    // Linear light

    [Fact]
    public void Srgb_samples_of_eight_and_sixteen_bits_follow_the_srgb_function()
    {
        ushort[] eight = [0, 10, 11, 128, 255];
        ushort[] sixteen = [0, 2000, 32768, 65535];
        float[] linear = new float[5];

        JxlInputProfile.Srgb(gray: true).Linearize(eight, eight, eight, 255, linear, new float[5], new float[5]);
        Assert.Equal([0, 0.0030352698, 0.0033465358, 0.2158605, 1], linear.Select(value => (double)value), Within(1e-6));

        JxlInputProfile.Srgb(gray: true).Linearize(sixteen, sixteen, sixteen, 65535, linear, new float[5], new float[5]);
        Assert.Equal([0, 0.0023620777, 0.2140482, 1], linear.Take(4).Select(value => (double)value), Within(1e-6));
    }

    // Display P3's red, green and blue in linear light with sRGB's primaries, from the chromaticities of both.
    [Fact]
    public void Colours_outside_srgb_are_kept_outside_zero_to_one()
    {
        ushort[] red = [255, 0, 0, 255];
        ushort[] green = [0, 255, 0, 255];
        ushort[] blue = [0, 0, 255, 255];
        float[] linearRed = new float[4];
        float[] linearGreen = new float[4];
        float[] linearBlue = new float[4];

        JxlInputProfile.Read(BuiltProfile("p3"))!.Linearize(red, green, blue, 255, linearRed, linearGreen, linearBlue);

        Assert.Equal([1.2249402, -0.2249402, 0, 1], linearRed.Select(value => (double)value), Within(1e-4));
        Assert.Equal([-0.0420570, 1.0420570, 0, 1], linearGreen.Select(value => (double)value), Within(1e-4));
        Assert.Equal([-0.0196376, -0.0786361, 1.0982737, 1], linearBlue.Select(value => (double)value), Within(1e-4));
    }

    // At samples 0, 51, 128 and 255 of 255.
    [Theory]
    [InlineData("gray gamma 1.8 as a number", new[] { 0, 0.0551198, 0.2890492, 1 })]
    [InlineData("gray function of type 1", new[] { 0, 0.0484005, 0.3048806, 1.2100134 })]
    [InlineData("gray function of type 2", new[] { 0.1000061, 0.1000061, 0.1911883, 0.7400110 })]
    [InlineData("gray function of type 4", new[] { 0.0099945, 0.1099945, 0.2719689, 1.0200043 })]
    [InlineData("gray table of three", new[] { 0, 0.1000076, 0.2529602, 1 })]
    public void A_curve_no_transfer_function_fits_is_followed_as_it_is(string profile, double[] expected)
    {
        ushort[] samples = [0, 51, 128, 255];
        float[] linear = new float[4];
        JxlInputProfile read = JxlInputProfile.Read(BuiltProfile(profile))!;

        read.Linearize(samples, samples, samples, 255, linear, new float[4], new float[4]);

        Assert.Equal(expected, linear.Select(value => (double)value), Within(1e-6));
    }

    // ICC's (a x + b)^g from d on and c x below it, in double, at every sample. A profile stores the numbers in 1/65536ths.
    [Theory]
    [InlineData("gray gamma 2.2", 144179, 65536, 0, 0, 0)]
    [InlineData("gray gamma 1.8 as a number", 461 * 256, 65536, 0, 0, 0)]
    [InlineData("gray srgb, d50 white", 157286, 62119, 3417, 5072, 2651)]
    public void A_profile_is_followed_by_the_exact_function_of_its_curve(string profile, int g, int a, int b, int c, int d)
    {
        const double tolerance = 1.0 / (1 << 20);
        const double one = 65536;
        JxlInputProfile read = JxlInputProfile.Read(BuiltProfile(profile))!;
        foreach (int max in new[] { 255, 65535 })
        {
            ushort[] samples = [.. Enumerable.Range(0, max + 1).Select(i => (ushort)i)];
            float[] linear = new float[samples.Length];

            read.Linearize(samples, samples, samples, max, linear, new float[samples.Length], new float[samples.Length]);

            for (int i = 0; i <= max; i++)
            {
                double x = i / (double)max;
                double expected = x < d / one ? c / one * x : Math.Pow((a / one * x) + (b / one), g / one);
                Assert.True(
                    Math.Abs(linear[i] - expected) <= tolerance * expected,
                    $"Sample {i} of {max} is {linear[i]:R}, not {expected:R}."
                );
            }
        }
    }

    [Fact]
    public void A_gray_picture_gives_its_light_to_all_three_channels()
    {
        ushort[] samples = [0, 51, 128, 255];
        float[] red = new float[4];
        float[] green = new float[4];
        float[] blue = new float[4];

        JxlInputProfile.Read(BuiltProfile("gray gamma 2.2"))!.Linearize(samples, samples, samples, 255, red, green, blue);

        Assert.Equal([0, 0.0289913, 0.2195202, 1], red.Select(value => (double)value), Within(1e-4));
        Assert.Equal(red, green);
        Assert.Equal(red, blue);
    }

    private static JxlXybImage Convert(JxlEncodeImage source, JxlInputProfile profile)
    {
        int width = source.Width;
        var image = new JxlXybImage(width, source.Height);
        ushort[][] samples =
        [
            .. Enumerable
                .Range(0, 3)
                .Select(c => source.Channels[source.Channels.Count < 3 ? 0 : c])
                .Select(channel => Array.ConvertAll(channel.Samples, sample => (ushort)sample)),
        ];
        float[] red = new float[width];
        float[] green = new float[width];
        float[] blue = new float[width];
        for (int y = 0; y < source.Height; y++)
        {
            Range row = (y * width)..((y + 1) * width);
            int max = (1 << source.BitDepth) - 1;
            profile.Linearize(samples[0].AsSpan(row), samples[1].AsSpan(row), samples[2].AsSpan(row), max, red, green, blue);
            JxlXybConverter.ConvertRow(red, green, blue, image, y);
        }

        JxlXybConverter.Pad(image);
        return image;
    }

    // The picture's sample a padded plane's position repeats.
    private static int SampleOf(JxlXybImage image, int position) =>
        (Math.Min(position / image.Stride, image.Height - 1) * image.Width) + Math.Min(position % image.Stride, image.Width - 1);

    // The generator the reference's checksums were made with: -0.25 to 0.75, 264 samples to a row.
    private static float[] Noise()
    {
        float[] pixels = new float[NoiseStride * 256];
        uint state = 1;
        for (int i = 0; i < pixels.Length; i++)
        {
            state = (state * 1664525) + 1013904223;
            pixels[i] = ((state >> 8) * (1.0f / (1 << 24))) - 0.25f;
        }

        return pixels;
    }

    private static EqualityComparer<double> Within(double tolerance) =>
        EqualityComparer<double>.Create((a, b) => Math.Abs(a - b) <= tolerance, value => value.GetHashCode());

    private static string Describe(JxlColorEncoding encoding)
    {
        static string Xy(JxlCustomXy xy) => string.Create(CultureInfo.InvariantCulture, $"({xy.X},{xy.Y})");

        if (encoding.WantIcc)
        {
            return $"{encoding.ColorSpace} by its profile";
        }

        string white = encoding.WhitePoint == JxlWhitePoint.Custom ? Xy(encoding.White) : $"{encoding.WhitePoint}";
        string primaries =
            !encoding.HasPrimaries ? ""
            : encoding.Primaries == JxlPrimaries.Custom ? $" {Xy(encoding.Red)}{Xy(encoding.Green)}{Xy(encoding.Blue)}"
            : $" {encoding.Primaries}";
        string transfer =
            encoding.Transfer == JxlTransfer.Gamma
                ? string.Create(CultureInfo.InvariantCulture, $"Gamma {encoding.Gamma}")
                : $"{encoding.Transfer}";
        return $"{encoding.ColorSpace} {white}{primaries} {transfer} {encoding.RenderingIntent}";
    }

    private static byte[] BuiltProfile(string name)
    {
        const string rgb = "RGB ";
        byte[] srgb = Function(3, 2.4, 1 / 1.055, 0.055 / 1.055, 1 / 12.92, 0.04045);
        byte[] gamma22 = Function(0, 2.2);
        byte[] oddTable = Table(256, x => (x * x * x * 0.5) + (x * 0.5));
        byte[] table = Tag("mft2", new double[16]);
        (string, byte[]) adaptation = ("chad", Tag("sf32", D65ToD50));
        (string, byte[]) white = ("wtpt", Tag("XYZ ", D50));
        (string, byte[]) d65 = ("wtpt", Tag("XYZ ", 0.95047, 1, 1.08883));
        byte[] P3(params (string, byte[])[] tags) => Profile(rgb, [white, adaptation, .. Matrix(P3Colorants, srgb), .. tags]);
        byte[] P3Curve(byte[] curve) => Profile(rgb, [white, adaptation, .. Matrix(P3Colorants, curve)]);
        byte[] SrgbCurve(byte[] curve) => Profile(rgb, [white, adaptation, .. Matrix(SrgbColorants, curve)]);
        byte[] Bt2020Curve(byte[] curve) => Profile(rgb, [white, adaptation, .. Matrix(Bt2020Colorants, curve)]);
        byte[] Gray(byte[] curve) => Profile("GRAY", white, adaptation, ("kTRC", curve));
        byte[] Patched(int offset, uint value, byte[]? profile = null)
        {
            profile ??= P3();
            BinaryPrimitives.WriteUInt32BigEndian(profile.AsSpan(offset), value);
            return profile;
        }

        return name switch
        {
            "p3" => P3(),
            "p3, saturation" => Patched(64, 2),
            "p3, absolute in the other byte order" => Patched(64, 0x03000000),
            "p3 without adaptation" => Profile(rgb, [d65, .. Matrix(P3Colorants, srgb)]),
            "srgb" => SrgbCurve(srgb),
            "srgb table" => SrgbCurve(Table(1024, x => x <= 0.04045 ? x / 12.92 : Math.Pow((x + 0.055) / 1.055, 2.4))),
            "rec709 function without adaptation" => Profile(
                rgb,
                [d65, .. Matrix(SrgbColorants, Function(3, 1 / 0.45, 1 / 1.099, 0.099 / 1.099, 1 / 4.5, 0.081))]
            ),
            "srgb primaries, linear" => SrgbCurve(Curve()),
            "p3, gamma 2.6" => P3Curve(Function(0, 2.6)),
            "d50 white" => Profile(rgb, [white, .. Matrix(P3Colorants, gamma22)]),
            "three gammas" => Profile(
                rgb,
                [white, adaptation, .. Matrix(SrgbColorants, gamma22)[..4], ("gTRC", Curve(461)), ("bTRC", srgb)]
            ),
            "an odd table" => P3Curve(oddTable),
            "bt2100 by cicp" => P3(("cicp", CodingPoints(9, 1))),
            "p3 dci by cicp" => P3(("cicp", CodingPoints(11, 17))),
            "unknown primaries by cicp" => P3(("cicp", CodingPoints(5, 1))),
            "p3 beside a table for saturation" => P3(("A2B2", table)),
            "gray gamma 2.2" => Gray(gamma22),
            "gray srgb, d50 white" => Profile("GRAY", white, ("kTRC", srgb)),
            "gray gamma 1.8 as a number" => Gray(Curve(461)),
            "gray function of type 1" => Gray(Function(1, 2, 1.1, 0)),
            "gray function of type 2" => Gray(Function(2, 2, 1, -0.2, 0.1)),
            "gray function of type 4" => Gray(Function(4, 2, 1, 0, 0.5, 0.25, 0.02, 0.01)),
            "gray table of three" => Gray(Curve(0, 16385, 65535)),

            "pq by cicp" => P3(("cicp", CodingPoints(9, 16))),
            "hlg by cicp" => P3(("cicp", CodingPoints(9, 18))),
            "gray pq by curve" => Gray(Table(4096, PqToLight)),
            "gray hlg by curve" => Gray(Table(4096, HlgToLight)),
            "bt2020 pq by curve" => Bt2020Curve(Table(4096, PqToLight)),
            "bt2020 hlg by curve" => Bt2020Curve(Table(1024, HlgToLight)),
            "p3 pq by curve" => P3Curve(Table(1024, PqToLight)),
            "srgb primaries, hlg by curve" => SrgbCurve(Table(4096, HlgToLight)),
            "wide gamut pq by curve" => Profile(rgb, [white, .. Matrix(P3Colorants, Table(4096, PqToLight))]),
            "lookup table only" => Profile(rgb, white, adaptation, ("A2B0", table)),
            "lookup table alone, cmyk" => Profile("CMYK", white, adaptation, ("A2B0", table)),
            "p3 beside a perceptual table" => P3(("A2B0", table)),
            "p3 beside a colorimetric table" => P3(("A2B1", table)),
            "p3 by cicp beside a perceptual table" => P3(("cicp", CodingPoints(12, 13)), ("A2B0", table)),
            "gray curve beside a perceptual table" => Profile("GRAY", white, adaptation, ("kTRC", gamma22), ("A2B0", table)),
            "cmyk" => Profile("CMYK", [white, adaptation, .. Matrix(P3Colorants, srgb)]),
            "lab" => Profile("Lab ", [white, adaptation, .. Matrix(P3Colorants, srgb)]),

            "no signature" => Patched(36, 0),
            "version 5" => Patched(8, 0x05000000),
            "intent 4" => Patched(64, 4),
            "no white point" => Profile(rgb, [adaptation, .. Matrix(P3Colorants, srgb)]),
            "white point of zeros" => Profile(rgb, [("wtpt", Tag("XYZ ", 0, 0, 0)), .. Matrix(P3Colorants, srgb)]),
            "adaptation of zeros" => Profile(rgb, [white, ("chad", Tag("sf32", new double[9])), .. Matrix(P3Colorants, srgb)]),
            "primary next to zero" => Profile(
                rgb,
                [
                    white,
                    ("chad", Tag("sf32", 1, 0, 0, 0, 1, 0, 0, 0, 1)),
                    .. Matrix([.. P3Colorants[..6], 1 / 65536.0, 1, 200], oddTable),
                ]
            ),
            "illuminant d65" => Patched(68, 0x0000F333),
            "one curve missing" => Profile(rgb, [white, adaptation, .. Matrix(P3Colorants, srgb)[..5]]),
            "tag past the end" => Patched(TagEntry(7) + 8, 4096),
            "tag that wraps around" => Patched(TagEntry(7) + 4, 0xFFFFFFF0),
            "tag of three bytes" => Patched(TagEntry(7) + 8, 3),
            "tag count past the end" => Patched(128, 0x15555556),
            "curve longer than its tag" => P3Curve([.. "curv"u8, 0, 0, 0, 0, 0, 0, 0, 3, 0, 0, 0, 0]),
            "curve of 65537 entries" => P3Curve(Curve(new ushort[65537])),
            "curve of an unknown type" => P3Curve(Tag("sf32", 1, 2.2)),
            "function of an unknown type" => P3Curve(Function(5, 2.4, 1, 0, 1, 0, 0, 0)),
            "function shorter than its type" => P3Curve(Function(3, 2.4, 1, 0, 1)),
            "function that falls" => P3Curve(Function(3, 2.4, -0.9, 1, 0.1, 0.04)),
            "function with no slope" => P3Curve(Function(1, 2.4, 0, 0.5)),
            "function past every number" => P3Curve(Function(1, 30000, 2, 0)),
            _ => throw new ArgumentOutOfRangeException(nameof(name), name, "No such profile."),
        };
    }

    // SMPTE ST 2084's function, 1 at 10,000 nits.
    private static double PqToLight(double signal)
    {
        double power = Math.Pow(signal, 32 / 2523.0);
        return Math.Pow(Math.Max(power - (3424 / 4096.0), 0) / ((2413 / 128.0) - (2392 / 128.0 * power)), 16384 / 2610.0);
    }

    // ARIB STD-B67's function, the light of the scene.
    private static double HlgToLight(double signal) =>
        signal <= 0.5 ? signal * signal / 3 : (Math.Exp((signal - 0.55991073) / 0.17883277) + 0.28466892) / 12;

    private static (string, byte[])[] Matrix(double[] colorants, byte[] curve) =>
        [
            ("rXYZ", Tag("XYZ ", colorants[..3])),
            ("gXYZ", Tag("XYZ ", colorants[3..6])),
            ("bXYZ", Tag("XYZ ", colorants[6..])),
            ("rTRC", curve),
            ("gTRC", curve),
            ("bTRC", curve),
        ];

    private static int TagEntry(int index) => 132 + (12 * index);

    private static byte[] Profile(string space, params (string Name, byte[] Content)[] tags)
    {
        int offset = TagEntry(tags.Length);
        byte[] profile = new byte[offset + tags.Sum(tag => (tag.Content.Length + 3) & ~3)];
        BinaryPrimitives.WriteInt32BigEndian(profile, profile.Length);
        BinaryPrimitives.WriteUInt32BigEndian(profile.AsSpan(8), 0x04400000);
        System.Text.Encoding.ASCII.GetBytes("mntr" + space + "XYZ ", profile.AsSpan(12));
        "acsp"u8.CopyTo(profile.AsSpan(36));
        Fixed(D50).CopyTo(profile, 68);
        BinaryPrimitives.WriteInt32BigEndian(profile.AsSpan(128), tags.Length);
        for (int i = 0; i < tags.Length; i++)
        {
            Span<byte> entry = profile.AsSpan(TagEntry(i));
            System.Text.Encoding.ASCII.GetBytes(tags[i].Name, entry);
            BinaryPrimitives.WriteInt32BigEndian(entry[4..], offset);
            BinaryPrimitives.WriteInt32BigEndian(entry[8..], tags[i].Content.Length);
            tags[i].Content.CopyTo(profile, offset);
            offset += (tags[i].Content.Length + 3) & ~3;
        }

        return profile;
    }

    private static byte[] Tag(string type, params double[] values) =>
        [.. System.Text.Encoding.ASCII.GetBytes(type), 0, 0, 0, 0, .. Fixed(values)];

    private static byte[] Function(byte type, params double[] values) =>
        [.. "para"u8, 0, 0, 0, 0, 0, type, 0, 0, .. Fixed(values)];

    private static byte[] CodingPoints(byte primaries, byte transfer) => [.. "cicp"u8, 0, 0, 0, 0, primaries, transfer, 0, 1];

    private static byte[] Table(int count, Func<double, double> light) =>
        Curve([.. Enumerable.Range(0, count).Select(i => (ushort)Math.Round(65535 * light(i / (count - 1.0))))]);

    private static byte[] Curve(params ushort[] samples)
    {
        byte[] tag = new byte[12 + (2 * samples.Length)];
        "curv"u8.CopyTo(tag);
        BinaryPrimitives.WriteInt32BigEndian(tag.AsSpan(8), samples.Length);
        for (int i = 0; i < samples.Length; i++)
        {
            BinaryPrimitives.WriteUInt16BigEndian(tag.AsSpan(12 + (2 * i)), samples[i]);
        }

        return tag;
    }

    // s15Fixed16Number
    private static byte[] Fixed(params double[] values)
    {
        byte[] bytes = new byte[4 * values.Length];
        for (int i = 0; i < values.Length; i++)
        {
            BinaryPrimitives.WriteInt32BigEndian(bytes.AsSpan(4 * i), (int)Math.Round(values[i] * 65536));
        }

        return bytes;
    }
}
