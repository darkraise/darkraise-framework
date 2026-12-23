using System.Security.Cryptography;
using Darkraise.Imaging;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Formats.Raw;
using Darkraise.Imaging.Formats.Raw.Demosaic;
using Darkraise.Imaging.Pixels;

namespace Darkraise.Tests.Imaging.Codecs.Raw.Demosaic;

public class RawDemosaicTests
{
    private static readonly RawMosaic[] s_patterns =
    [
        DemosaicRun.Rggb,
        new(2, 2, [1, 0, 2, 1]),
        new(2, 2, [1, 2, 0, 1]),
        new(2, 2, [2, 1, 1, 0]),
        DemosaicRun.XTrans,
        new(4, 4, [0, 0, 1, 1, 0, 0, 1, 1, 1, 1, 2, 2, 1, 1, 2, 2]),
        new(8, 1, [0, 1, 2, 1, 0, 1, 2, 1]),
    ];

    private static readonly DemosaicMethod[] s_methods = [DemosaicMethod.Best, DemosaicMethod.Fast, DemosaicMethod.Bilinear];

    [Fact]
    public void Every_size_pattern_and_method_gives_every_row_and_keeps_the_stored_samples()
    {
        ushort[] samples = Noise(20 * 20);
        for (int width = 1; width <= 20; width++)
        {
            for (int height = 1; height <= 20; height++)
            {
                foreach (RawMosaic pattern in s_patterns)
                {
                    foreach (DemosaicMethod method in s_methods)
                    {
                        ushort[] rgb = DemosaicRun.Interpolate(samples, width, height, pattern, method, DemosaicRun.ShotGains);
                        int changed = 0;
                        for (int i = 0; i < width * height; i++)
                            changed += rgb[i * 3 + pattern.ColorAt(i % width, i / width)] == samples[i] ? 0 : 1;
                        Assert.True(changed == 0, $"{width}x{height} {pattern.Columns}x{pattern.Rows} {method}");
                    }
                }
            }
        }
    }

    // The mean of the neighbours of each colour: 15 is that of 10 and 20 above and below or beside.
    [Theory]
    [InlineData(nameof(DemosaicMethod.Best))]
    [InlineData(nameof(DemosaicMethod.Fast))]
    [InlineData(nameof(DemosaicMethod.Bilinear))]
    public void A_picture_with_no_room_for_a_method_has_the_mean_of_each_samples_neighbours(string method)
    {
        Assert.Equal([10, 25, 40, 10, 20, 40, 10, 30, 40, 10, 25, 40], Interpolate([10, 20, 30, 40], 2, 2, method));
        Assert.Equal([7, 0, 0], Interpolate([7], 1, 1, method));
        Assert.Equal([10, 20, 0, 15, 20, 0, 20, 20, 0], Interpolate([10, 20, 20], 3, 1, method));

        static ushort[] Interpolate(ushort[] samples, int width, int height, string method) =>
            DemosaicRun.Interpolate(samples, width, height, DemosaicRun.Rggb, Enum.Parse<DemosaicMethod>(method));
    }

    // LibRaw refuses such sizes. The hashes are those of what dcraw 9.28's own function gives, compiled with LibRaw's
    // constants and its two departures from dcraw, which XTransWorker names.
    [Theory]
    [InlineData(23, 23, nameof(DemosaicMethod.Fast), "3f9dcb21dfb2940f051889aa10998f01b1a167423ad9b76e79b444b69129a78d")]
    [InlineData(23, 23, nameof(DemosaicMethod.Best), "4652a873aa11458a30dcb0fcef49de9381b8fbcaf5f4f3f94d779f5ee5a45bc0")]
    [InlineData(40, 31, nameof(DemosaicMethod.Fast), "ef01ece058fbb0e606dece4327b5ba330fff31a214437a8b05f934b79bcdeb5c")]
    [InlineData(40, 31, nameof(DemosaicMethod.Best), "f2f65fc4512fa4c2b7381cafd955e455de902026c2a64132572f80a28f07f343")]
    [InlineData(31, 519, nameof(DemosaicMethod.Fast), "54763da419915d11c139fdb2f6d5b0427d9bed6a30fa69eb4df11f12e503823a")]
    [InlineData(31, 519, nameof(DemosaicMethod.Best), "373d9d901b935cae40e1c5f013038a88e0d5e29fb715bc29ad615becfb21df84")]
    public void A_small_xtrans_picture_equals_dcraws(int width, int height, string method, string sha256)
    {
        ushort[] samples = new ushort[width * height];
        for (int y = 0; y < height; y++)
        {
            for (int x = 0; x < width; x++)
                samples[y * width + x] = (ushort)(x * 1973 + y * 3119 + x * y % 97 * 211);
        }

        ushort[] rgb = DemosaicRun.Interpolate(samples, width, height, DemosaicRun.XTrans, Enum.Parse<DemosaicMethod>(method));
        DemosaicRun.ClearLoneCorners(rgb, width, height, DemosaicRun.XTrans);

        byte[] bytes = new byte[rgb.Length * 2];
        for (int i = 0; i < rgb.Length; i++)
            System.Buffers.Binary.BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(i * 2), rgb[i]);
        Assert.Equal(sha256, Convert.ToHexStringLower(SHA256.HashData(bytes)));
    }

    // Three rows and two columns of X-Trans tiles, so that a tile waits for the one right above it.
    [Theory]
    [InlineData(false, nameof(DemosaicMethod.Best), 300, 700)]
    [InlineData(false, nameof(DemosaicMethod.Fast), 300, 700)]
    [InlineData(false, nameof(DemosaicMethod.Bilinear), 300, 700)]
    [InlineData(true, nameof(DemosaicMethod.Fast), 530, 1030)]
    public void The_result_does_not_depend_on_the_workers(bool xtrans, string method, int width, int height)
    {
        RawMosaic pattern = xtrans ? DemosaicRun.XTrans : DemosaicRun.Rggb;
        ushort[] samples = Noise(width * height);
        ushort[] expected = Run(1);

        foreach (int workers in new[] { 3, 8 })
            Assert.True(expected.AsSpan().SequenceEqual(Run(workers)), $"{workers} workers differ from one");

        ushort[] Run(int workers) =>
            DemosaicRun.Interpolate(samples, width, height, pattern, Enum.Parse<DemosaicMethod>(method), workers: workers);
    }

    [Theory]
    [InlineData(nameof(SimdWidth.V128))]
    [InlineData(nameof(SimdWidth.V256))]
    public void A_vector_gives_what_single_samples_give(string simd)
    {
        (RawMosaic Pattern, DemosaicMethod Method, int Width, int Height)[] cases =
        [
            (DemosaicRun.Rggb, DemosaicMethod.Best, 283, 71),
            (DemosaicRun.Rggb, DemosaicMethod.Fast, 283, 71),
            (DemosaicRun.Rggb, DemosaicMethod.Bilinear, 67, 9),
            (DemosaicRun.XTrans, DemosaicMethod.Best, 37, 45),
            (DemosaicRun.XTrans, DemosaicMethod.Fast, 525, 33),
            (DemosaicRun.XTrans, DemosaicMethod.Bilinear, 67, 9),
        ];
        foreach ((RawMosaic pattern, DemosaicMethod method, int width, int height) in cases)
        {
            ushort[] samples = Noise(width * height);
            ushort[] single = Run(SimdWidth.Scalar);
            Assert.True(
                single.AsSpan().SequenceEqual(Run(Enum.Parse<SimdWidth>(simd))),
                $"{pattern.Columns}x{pattern.Rows} {method}"
            );

            ushort[] Run(SimdWidth lanes) =>
                DemosaicRun.Interpolate(samples, width, height, pattern, method, DemosaicRun.ShotGains, simd: lanes);
        }
    }

    // A file names the camera's matrix, so its products may pass what an int holds, for bright samples only or for all.
    [Theory]
    [InlineData(1e5f)]
    [InlineData(-1e5f)]
    [InlineData(1e30f)]
    [InlineData(float.PositiveInfinity)]
    [InlineData(float.NaN)]
    public void An_absurd_camera_matrix_gives_the_same_picture_on_every_vector(float coefficient)
    {
        const int Side = 41;
        ushort[] samples = Noise(Side * Side);
        float[] rgbCam = [coefficient, 1, 0, 0, 1, coefficient, 1, 0, 0, -1, 1, 0];
        foreach (RawMosaic pattern in new[] { DemosaicRun.Rggb, DemosaicRun.XTrans })
        {
            using RawPicture picture = DemosaicRun.Picture(samples, Side, Side, pattern);
            ushort[] single = Interpolate(SimdWidth.Scalar);
            Assert.Equal(single, Interpolate(SimdWidth.V128));
            Assert.Equal(single, Interpolate(SimdWidth.V256));

            ushort[] Interpolate(SimdWidth simd)
            {
                ushort[] rgb = new ushort[Side * Side * 3];
                RawDemosaic.Run(
                    picture,
                    new DemosaicOptions(DemosaicMethod.Best, DemosaicRun.UnityGains, rgbCam),
                    (y, _, rows) => rows.CopyTo(rgb.AsSpan(y * Side * 3)),
                    RawCorpusCase.Context(1),
                    samples.Length * sizeof(ushort),
                    simd
                );
                return rgb;
            }
        }
    }

    // A grey wall under a light with these gains stores 20,000 of red, 40,000 of green and 25,000 of blue: balanced, all
    // are 20,000, and no method sees an edge.
    [Theory]
    [InlineData(false, nameof(DemosaicMethod.Best))]
    [InlineData(false, nameof(DemosaicMethod.Fast))]
    [InlineData(false, nameof(DemosaicMethod.Bilinear))]
    [InlineData(true, nameof(DemosaicMethod.Best))]
    [InlineData(true, nameof(DemosaicMethod.Fast))]
    public void A_grey_wall_keeps_its_camera_colour(bool xtrans, string method)
    {
        const int Side = 40;
        ushort[] wall = [20000, 40000, 25000];
        RawMosaic pattern = xtrans ? DemosaicRun.XTrans : DemosaicRun.Rggb;
        ushort[] samples = [.. Enumerable.Range(0, Side * Side).Select(i => wall[pattern.ColorAt(i % Side, i / Side)])];

        ushort[] rgb = DemosaicRun.Interpolate(
            samples,
            Side,
            Side,
            pattern,
            Enum.Parse<DemosaicMethod>(method),
            DemosaicRun.ShotGains
        );

        for (int i = 0; i < Side * Side; i++)
            Assert.Equal(wall, rgb.AsSpan(i * 3, 3).ToArray());
    }

    // At 12x12 X-Trans has no room for its own method. A pattern that starts in a block of four greens has a corner without
    // a red or a blue neighbour, and most patterns have neighbours whose weights 256 does not divide by.
    [Fact]
    public void An_evenly_lit_picture_has_one_colour_whatever_the_pattern_and_the_method()
    {
        ushort[] light = [60000, 30000, 10000];
        IEnumerable<RawMosaic> shifted = Enumerable
            .Range(0, 36)
            .Select(shift => new RawMosaic(
                6,
                6,
                [.. Enumerable.Range(0, 36).Select(i => (byte)DemosaicRun.XTrans.ColorAt(i % 6 + shift % 6, i / 6 + shift / 6))]
            ));
        foreach (RawMosaic pattern in s_patterns.Append(new RawMosaic(3, 3, [0, 1, 2, 1, 2, 0, 2, 0, 1])).Concat(shifted))
        {
            foreach ((int width, int height) in new[] { (12, 12), (41, 37) })
            {
                ushort[] samples =
                [
                    .. Enumerable.Range(0, width * height).Select(i => light[pattern.ColorAt(i % width, i / width)]),
                ];
                foreach (DemosaicMethod method in s_methods)
                {
                    ushort[] rgb = DemosaicRun.Interpolate(samples, width, height, pattern, method);
                    int wrong = Enumerable.Range(0, rgb.Length).FirstOrDefault(i => rgb[i] != light[i % 3], -1);
                    Assert.True(
                        wrong < 0,
                        $"{width}x{height} {string.Join("", pattern.Colors)} {method}: {(wrong < 0 ? 0 : rgb[wrong])} at {wrong}"
                    );
                }
            }
        }
    }

    // The bytes of the table LibRaw makes with glibc 2.41, whatever this system's cube root gives.
    [Fact]
    public void The_cube_roots_are_the_same_on_every_system()
    {
        byte[] bytes = new byte[CameraLab.Roots.Length * 4];
        for (int i = 0; i < CameraLab.Roots.Length; i++)
            System.Buffers.Binary.BinaryPrimitives.WriteSingleLittleEndian(bytes.AsSpan(i * 4), CameraLab.Roots[i]);

        Assert.Equal(
            "18c1747cec9d08fe69d51812461f92c293b253d53915038ff205677bf3e1ca63",
            Convert.ToHexStringLower(SHA256.HashData(bytes))
        );
    }

    // Gains of 2, 1 and 1.6 are 1, 0.5 and 0.8 of the largest: the samples are scaled by them, the fraction dropped as in
    // LibRaw, interpolated, and the result is divided by them and rounded.
    [Theory]
    [InlineData(false, nameof(DemosaicMethod.Best))]
    [InlineData(false, nameof(DemosaicMethod.Fast))]
    [InlineData(false, nameof(DemosaicMethod.Bilinear))]
    [InlineData(true, nameof(DemosaicMethod.Best))]
    [InlineData(true, nameof(DemosaicMethod.Fast))]
    public void Gains_are_applied_before_the_interpolation_and_divided_out_after_it(bool xtrans, string name)
    {
        const int Width = 71;
        const int Height = 67;
        DemosaicMethod method = Enum.Parse<DemosaicMethod>(name);
        RawMosaic pattern = xtrans ? DemosaicRun.XTrans : DemosaicRun.Rggb;
        double[] gains = [1, 0.5, 0.8];
        ushort[] samples = Noise(Width * Height);
        ushort[] balanced =
        [
            .. samples.Select((sample, i) => (ushort)Math.Floor(sample * gains[pattern.ColorAt(i % Width, i / Width)])),
        ];

        ushort[] interpolated = DemosaicRun.Interpolate(balanced, Width, Height, pattern, method);

        Assert.Equal(
            DemosaicRun.WithoutShotGains(interpolated, samples, Width, pattern),
            DemosaicRun.Interpolate(samples, Width, Height, pattern, method, DemosaicRun.ShotGains)
        );
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Memory_over_the_limit_with_what_the_decode_holds_is_refused_before_any_is_taken(bool xtrans)
    {
        const int Width = 40;
        const int Height = 1100;
        // Those of a frame of floats, in the first half of which the 16-bit picture lies.
        const long Held = Width * Height * 4;
        RawMosaic pattern = xtrans ? DemosaicRun.XTrans : DemosaicRun.Rggb;
        using RawPicture picture = DemosaicRun.Picture(Noise(Width * Height), Width, Height, pattern);
        List<long> all = Rented(DecodeLimits.Default);
        long worker = all[0];

        Assert.Equal(xtrans ? 3 : 8, all.Count);
        Assert.Equal([worker, worker], Rented(new DecodeLimits { MaxDecompressedBytes = Held + 3 * worker - 1 }));
        Assert.Equal([worker], Rented(new DecodeLimits { MaxDecompressedBytes = Held + worker }));
        var taken = new List<long>();
        Assert.Throws<ImageLimitExceededException>(() =>
            Rented(new DecodeLimits { MaxDecompressedBytes = Held + worker - 1 }, taken)
        );
        Assert.Empty(taken);

        List<long> Rented(DecodeLimits limits, List<long>? into = null)
        {
            List<long> requests = into ?? [];
            CodecBuffers.AcquiredForTests = bytes => requests.Add(bytes);
            try
            {
                Run(picture, (_, _, _) => { }, new RawDecodeContext(limits, 8, CancellationToken.None), Held);
            }
            finally
            {
                CodecBuffers.AcquiredForTests = null;
            }

            return requests;
        }
    }

    [Theory]
    [InlineData(false, 1)]
    [InlineData(false, 4)]
    [InlineData(true, 1)]
    [InlineData(true, 4)]
    public void A_receivers_exception_reaches_the_caller_as_it_is(bool xtrans, int workers)
    {
        using RawPicture picture = Large(xtrans);
        var failure = new InvalidOperationException("The receiver is full.");
        int calls = 0;

        var thrown = Assert.Throws<InvalidOperationException>(() =>
            Run(
                picture,
                (_, _, _) =>
                {
                    if (++calls == 2)
                        throw failure;
                },
                RawCorpusCase.Context(workers)
            )
        );

        Assert.Same(failure, thrown);
        Assert.Equal(2, calls);
    }

    [Theory]
    [InlineData(false, 1)]
    [InlineData(false, 4)]
    [InlineData(true, 1)]
    [InlineData(true, 4)]
    public void A_cancellation_stops_the_work(bool xtrans, int workers)
    {
        using RawPicture picture = Large(xtrans);
        using var source = new CancellationTokenSource();
        int rows = 0;

        var thrown = Assert.Throws<OperationCanceledException>(() =>
            Run(
                picture,
                (_, rowCount, _) =>
                {
                    rows += rowCount;
                    source.Cancel();
                },
                new RawDecodeContext(DecodeLimits.Default, workers, source.Token)
            )
        );

        Assert.Equal(source.Token, thrown.CancellationToken);
        Assert.InRange(rows, 1, picture.Height - 1);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_slow_receiver_gets_one_call_at_a_time_in_order(bool xtrans)
    {
        using RawPicture picture = Large(xtrans);
        int inside = 0;
        int next = 0;

        Run(
            picture,
            (y, rowCount, _) =>
            {
                Assert.Equal(1, Interlocked.Increment(ref inside));
                Assert.Equal(next, y);
                Thread.Sleep(10);
                next = y + rowCount;
                Interlocked.Decrement(ref inside);
            },
            RawCorpusCase.Context(8)
        );

        Assert.Equal(picture.Height, next);
    }

    [Fact]
    public void A_cancelled_decode_does_not_start()
    {
        using RawPicture picture = DemosaicRun.Picture(Noise(100), 10, 10, DemosaicRun.Rggb);

        Assert.Throws<OperationCanceledException>(() =>
            Run(
                picture,
                (_, _, _) => Assert.Fail("A row arrived."),
                new RawDecodeContext(DecodeLimits.Default, 1, new CancellationToken(canceled: true))
            )
        );
    }

    private static RawPicture Large(bool xtrans) =>
        DemosaicRun.Picture(Noise(300 * 1020), 300, 1020, xtrans ? DemosaicRun.XTrans : DemosaicRun.Rggb);

    [Fact]
    public void A_caller_that_holds_less_than_the_picture_is_told()
    {
        using RawPicture picture = DemosaicRun.Picture(Noise(100), 10, 10, DemosaicRun.Rggb);

        Assert.Throws<ArgumentOutOfRangeException>(() => Run(picture, (_, _, _) => { }, RawCorpusCase.Context(), heldBytes: 199));
    }

    private static void Run(RawPicture picture, RawRowReceiver receiver, RawDecodeContext context, long? heldBytes = null) =>
        RawDemosaic.Run(
            picture,
            new DemosaicOptions(DemosaicMethod.Fast, DemosaicRun.UnityGains, DemosaicRun.RgbCam),
            receiver,
            context,
            heldBytes ?? (long)picture.Width * picture.Height * sizeof(ushort)
        );

    private static ushort[] Noise(int count)
    {
        var random = new Random(count);
        ushort[] samples = new ushort[count];
        for (int i = 0; i < count; i++)
            samples[i] = (ushort)random.Next(65536);
        return samples;
    }
}
