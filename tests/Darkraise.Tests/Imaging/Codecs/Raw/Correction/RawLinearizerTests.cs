using Darkraise.Imaging;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Formats.Raw;
using Darkraise.Imaging.Formats.Raw.Correction;
using Darkraise.Imaging.Primitives;
using Darkraise.IO;
using static Darkraise.Tests.Imaging.Codecs.Raw.Correction.CorrectionFrames;

namespace Darkraise.Tests.Imaging.Codecs.Raw.Correction;

public class RawLinearizerTests
{
    private static readonly (uint, uint, byte[]) s_warp = (1, 0, Numbers(1u, 1.1, 0.0, 0.0, 0.0, 0.0, 0.0, 0.5, 0.5));

    // Black 100 in even columns and 200 in odd ones, plus 10 in the second row and 0, 1, 2 across: the largest is 211, in the
    // middle of the second row.
    [Fact]
    public void Each_sample_loses_its_own_black_and_all_are_divided_by_the_largest()
    {
        var levels = new RawLevels
        {
            BlackColumns = 2,
            Black = [100, 200],
            BlackDeltaColumns = [0, 1, 2],
            BlackDeltaRows = [0, 10],
            White = [1211],
        };
        ushort[] samples = [9, 9, 9, 9, 9, 100, 701, 1102, 9, 100, 701, 1212];
        using RawFrame frame = Frame(4, 3, 1, Facts(new RectI(1, 1, 3, 2), levels), samples);

        using RawPicture picture = RawLinearizer.Linearize(frame, RawCorpusCase.Context());

        Assert.Equal([0, 32768, 65535, 0, 32112, 65535], Samples(picture));
    }

    // The largest black is the one a sample has: 200 in the second row, not the first row's delta on the second row's level.
    [Fact]
    public void White_is_counted_from_a_black_that_occurs()
    {
        var levels = new RawLevels
        {
            BlackRows = 2,
            Black = [100, 200],
            BlackDeltaRows = [50, 0, 50],
            White = [1200],
        };
        ushort[] samples = [1150, 650, 1200, 700, 150, 151];
        using RawFrame frame = Frame(2, 3, 1, Facts(new RectI(0, 0, 2, 3), levels), samples);

        using RawPicture picture = RawLinearizer.Linearize(frame, RawCorpusCase.Context());

        Assert.Equal([65535, 32768, 65535, 32768, 0, 66], Samples(picture));
    }

    [Fact]
    public void A_token_cancelled_by_one_correction_stops_the_next()
    {
        using var cancellation = new CancellationTokenSource();
        var first = new CallingCorrection(cancellation.Cancel);
        var second = new CallingCorrection(() => { });
        using RawFrame frame = Frame(4, 1, 1, Facts(new RectI(0, 0, 4, 1), Identity), new ushort[4]);
        RawDecodeContext context = RawCorpusCase.Context() with { CancellationToken = cancellation.Token };
        RawPicture picture = RawLinearizer.Linearize(frame, context);

        Assert.ThrowsAny<OperationCanceledException>(() => RawLinearizer.Apply(picture, [first, second], context, 8));

        Assert.Equal((1, 0), (first.Calls, second.Calls));
    }

    private sealed class CallingCorrection(Action call) : RawCorrection
    {
        public int Calls { get; private set; }

        public override RawPicture Apply(RawPicture picture, RawDecodeContext context)
        {
            Calls++;
            call();
            return picture;
        }
    }

    // Stored samples whose exact results lie within 0.003 of a half; the expected ones are dng_validate's. One level rounds
    // once, a pattern first to 1/256.
    [Theory]
    [InlineData(1, new ushort[] { 354, 811, 2434, 4057 })]
    [InlineData(2, new ushort[] { 355, 812, 2435, 4058 })]
    public void A_pattern_of_black_rounds_as_dng_validate_does(int columns, ushort[] expected)
    {
        var levels = new RawLevels
        {
            BlackColumns = columns,
            Black = [.. Enumerable.Repeat(1024.0, columns)],
            White = [16368],
        };
        using RawFrame frame = Frame(4, 1, 1, Facts(new RectI(0, 0, 4, 1), levels), new ushort[] { 1107, 1214, 1594, 1974 });

        using RawPicture picture = RawLinearizer.Linearize(frame, RawCorpusCase.Context());

        Assert.Equal(expected, Samples(picture));
    }

    // In steps of 1/256 black is 256, or 256.25 with its row's delta.
    [Theory]
    [InlineData(255.999, 0)]
    [InlineData(255.998, 0.248)]
    public void A_white_that_black_reaches_when_it_is_rounded_is_refused(double black, double rowDelta)
    {
        var levels = new RawLevels
        {
            Black = [black],
            BlackDeltaRows = rowDelta == 0 ? null : [rowDelta],
            White = [256],
        };
        using RawFrame frame = Frame(4, 1, 1, Facts(new RectI(0, 0, 4, 1), levels), new ushort[] { 0, 255, 256, 65535 });

        Assert.Throws<MalformedFileException>(() => RawLinearizer.Linearize(frame, RawCorpusCase.Context()));
    }

    [Fact]
    public void A_table_comes_before_black_and_its_last_entry_stands_for_all_beyond_it()
    {
        var levels = new RawLevels
        {
            Table = [0, 10, 30],
            Black = [10],
            White = [30],
        };
        using RawFrame frame = Frame(5, 1, 1, Facts(new RectI(0, 0, 5, 1), levels), new ushort[] { 0, 1, 2, 3, 65535 });

        using RawPicture picture = RawLinearizer.Linearize(frame, RawCorpusCase.Context());

        Assert.Equal([0, 0, 65535, 65535, 65535], Samples(picture));
    }

    [Fact]
    public void Floats_are_clipped_at_white_and_one_that_is_not_a_number_is_black()
    {
        float[] samples = [-1, 0, 0.5f, 1, 7, float.NaN, float.PositiveInfinity, float.NegativeInfinity];
        using RawFrame frame = Frame(8, 1, 1, Facts(new RectI(0, 0, 8, 1), Identity with { White = [1] }), samples);

        using RawPicture picture = RawLinearizer.Linearize(frame, RawCorpusCase.Context());

        Assert.Equal([0, 0, 32768, 65535, 65535, 0, 65535, 0], Samples(picture));
    }

    [Fact]
    public void Channels_have_their_own_levels_and_floats_start_at_the_active_area()
    {
        var levels = new RawLevels { Black = [0, 1, 2], White = [1, 3, 6] };
        float[] samples = [9, 9, 9, 0.5f, 2, 4, 1, 3, 6, 9, 9, 9, 0, 1, 2, 0.25f, 1.5f, 3];
        using RawFrame frame = Frame(3, 2, 3, Facts(new RectI(1, 0, 2, 2), levels), samples);

        using RawPicture picture = RawLinearizer.Linearize(frame, RawCorpusCase.Context(workers: 2));

        Assert.Equal([32768, 32768, 32768, 65535, 65535, 65535, 0, 0, 0, 16384, 16384, 16384], Samples(picture));
    }

    // Everything counts from the trimmed picture's corner: the active area is cut to it and never filled up, and the black and
    // the colour pattern start there although the trim is odd.
    [Fact]
    public void A_trim_of_the_stored_samples_moves_the_origin_and_keeps_the_patterns()
    {
        var levels = new RawLevels
        {
            BlackColumns = 2,
            Black = [0, 100],
            White = [65635],
        };
        ushort[] samples = [.. Enumerable.Range(0, 20).Select(value => (ushort)(1000 + value))];
        RawFrameFacts facts = Facts(new RectI(1, 0, 4, 4), levels) with
        {
            Mosaic = new RawMosaic(2, 2, [0, 1, 1, 2]),
            StoredCorrections = DngOpcodeList.Parse(List((6, 0, Numbers(1u, 1u, 4u, 5u))), 1, 1),
        };
        using RawFrame frame = Frame(5, 4, 1, facts, samples);

        using RawPicture picture = RawLinearizer.Linearize(frame, RawCorpusCase.Context());

        Assert.Equal((3, 3), (picture.Width, picture.Height));
        Assert.Equal([1007, 908, 1009, 1012, 913, 1014, 1017, 918, 1019], Samples(picture));
        Assert.Equal(0, picture.Mosaic!.ColorAt(0, 0));
    }

    // Red is 1000, green 2000 and blue 3000. The pattern starts one column in, so the bad sample at column 5 and row 2 is red
    // although it lies where a pattern from the frame's corner has green.
    [Theory]
    [InlineData(4u)]
    [InlineData(5u)]
    public void A_bad_sample_of_the_whole_frame_takes_the_colour_the_active_area_gives_it(uint opcode)
    {
        ushort[] row = [2000, 1000, 2000, 1000, 2000, 1000, 2000, 1000, 2000];
        ushort[] next = [3000, 2000, 3000, 2000, 3000, 2000, 3000, 2000, 3000];
        ushort[] samples = [.. row, .. next, .. row, .. next, .. row];
        samples[2 * 9 + 5] = 0;
        RawFrameFacts facts = Facts(new RectI(1, 0, 8, 5), Identity) with
        {
            Mosaic = new RawMosaic(2, 2, [0, 1, 1, 2]),
            StoredCorrections = DngOpcodeList.Parse(
                List((opcode, 0, opcode == 4 ? Numbers(0u, 0u) : Numbers(0u, 1u, 0u, 2u, 5u))),
                1,
                1
            ),
        };
        using RawFrame frame = Frame(9, 5, 1, facts, samples);

        using RawPicture picture = RawLinearizer.Linearize(frame, RawCorpusCase.Context());

        Assert.Equal(1000, picture.Row(2)[4]);
    }

    [Fact]
    public void A_trim_that_leaves_nothing_of_the_active_area_is_malformed()
    {
        RawFrameFacts facts = Facts(new RectI(3, 0, 2, 4), Identity) with
        {
            StoredCorrections = DngOpcodeList.Parse(List((6, 0, Numbers(0u, 0u, 4u, 3u))), 1, 1),
        };
        using RawFrame frame = Frame(5, 4, 1, facts, new ushort[20]);

        Assert.Throws<MalformedFileException>(() => RawLinearizer.Linearize(frame, RawCorpusCase.Context()));
    }

    [Fact]
    public void A_trim_past_the_picture_is_malformed_and_disposes_it()
    {
        RawPicture picture = Picture(4, 4, 1, new ushort[16]);
        IReadOnlyList<RawCorrection> trim = DngOpcodeList.Parse(List((6, 0, Numbers(0u, 0u, 5u, 4u))), 2, 1);

        Assert.Throws<MalformedFileException>(() => Apply(picture, trim, RawCorpusCase.Context()));
        Assert.Throws<ObjectDisposedException>(() => picture.Row(0).Length);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void The_frames_buffer_becomes_the_picture(bool isFloat)
    {
        RawFrameFacts facts = Facts(new RectI(0, 0, 100, 60), Identity);
        using RawFrame frame = isFloat ? Frame(100, 60, 1, facts, new float[6000]) : Frame(100, 60, 1, facts, new ushort[6000]);
        long asked = 0;
        AllocationHook.Requested = bytes => asked += bytes;
        try
        {
            RawLinearizer.Linearize(frame, RawCorpusCase.Context()).Dispose();
        }
        finally
        {
            AllocationHook.Requested = null;
        }

        Assert.InRange(asked, 0, 2 * 100 * sizeof(double));
        Assert.Throws<ObjectDisposedException>(() => isFloat ? frame.FloatRow(0).Length : frame.Row(0).Length);
    }

    [Fact]
    public void Corrections_over_the_limit_are_refused_together_before_the_first_one_runs()
    {
        IReadOnlyList<RawCorrection> two = DngOpcodeList.Parse(List(s_warp, s_warp), 3, 3);
        RawPicture picture = Picture(10, 10, 3, new ushort[300]);
        long asked = 0;
        AllocationHook.Requested = bytes => asked += bytes;
        try
        {
            Assert.Throws<ImageLimitExceededException>(() => Apply(picture, two, Limited(1799)));
            Assert.Equal(0, asked);
        }
        finally
        {
            AllocationHook.Requested = null;
        }

        Apply(Picture(10, 10, 3, new ushort[300]), two, Limited(1800)).Dispose();
        Assert.Throws<ImageLimitExceededException>(() =>
            RawLinearizer.Apply(Picture(10, 10, 3, new ushort[300]), two, Limited(1800), heldBytes: 601)
        );
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            RawLinearizer.Apply(Picture(10, 10, 3, new ushort[300]), two, Limited(1800), heldBytes: 599)
        );
    }

    // A warp takes a second picture of 10x10 samples, 200 bytes. The frame stays behind the first one: 400 bytes as floats,
    // and as many as integers of which half are a border.
    [Theory]
    [InlineData(true, 10)]
    [InlineData(false, 20)]
    public void The_whole_buffer_of_the_frame_counts_beside_a_correction(bool isFloat, int width)
    {
        RawFrameFacts facts = Facts(new RectI(0, 0, 10, 10), Identity) with
        {
            LinearCorrections = DngOpcodeList.Parse(List(s_warp), 2, 1),
        };
        RawFrame Make() =>
            isFloat ? Frame(width, 10, 1, facts, new float[10 * width]) : Frame(width, 10, 1, facts, new ushort[10 * width]);
        using RawFrame refused = Make();
        using RawFrame accepted = Make();

        Assert.Equal(400, RawLinearizer.BufferBytes(refused));
        Assert.Throws<ImageLimitExceededException>(() => RawLinearizer.Linearize(refused, Limited(599)));
        RawLinearizer.Linearize(accepted, Limited(600)).Dispose();
    }

    // Two rows of black and one of scales, of 100 pixels in three channels, beside the frame's 1,200 bytes.
    [Fact]
    public void The_rows_of_levels_count_beside_the_frame_and_are_refused_before_they_are_taken()
    {
        var levels = new RawLevels
        {
            BlackRows = 2,
            Black = new double[6],
            White = [1, 1, 1],
        };
        RawFrameFacts facts = Facts(new RectI(0, 0, 100, 2), levels);
        using RawFrame refused = Frame(100, 2, 3, facts, new ushort[600]);
        using RawFrame accepted = Frame(100, 2, 3, facts, new ushort[600]);
        const int Rows = 3 * 300 * sizeof(double);
        long asked = 0;
        AllocationHook.Requested = bytes => asked += bytes;
        try
        {
            Assert.Throws<ImageLimitExceededException>(() => RawLinearizer.Linearize(refused, Limited(1200 + Rows - 1)));
            Assert.Equal(0, asked);
            RawLinearizer.Linearize(accepted, Limited(1200 + Rows)).Dispose();
            Assert.Equal(Rows, asked);
        }
        finally
        {
            AllocationHook.Requested = null;
        }
    }

    // Two rows of 135,000,000 numbers are more than any array holds.
    [Fact]
    public void A_row_too_long_for_its_levels_is_over_the_limit()
    {
        const int Width = 135_000_000;
        DecodeLimits limits = DecodeLimits.Default with { MaxWidth = Width, MaxDecompressedBytes = long.MaxValue };
        RawFrameFacts facts = Facts(new RectI(0, 0, Width, 1), Identity);
        using RawFrame frame = RawFrame.Create(Width, 1, 1, false, facts, limits);

        Assert.Throws<ImageLimitExceededException>(() =>
            RawLinearizer.Linearize(frame, RawCorpusCase.Context() with { Limits = limits })
        );
    }

    // Of the 100 samples of the picture a vignette touches all and a scale of every second row and column 25. A list of bad
    // pixels touches all, and those of each rectangle again: here 100, 100 of a larger one and none of two. 1,600 are allowed.
    [Theory]
    [InlineData(3u, 16)]
    [InlineData(12u, 64)]
    [InlineData(5u, 5)]
    public void A_list_may_touch_sixteen_times_the_samples_of_the_largest_picture(uint id, int most)
    {
        byte[] parameters = id switch
        {
            3u => Numbers(0.0, 0.0, 0.0, 0.0, 0.0, 0.5, 0.5),
            12u => [.. Area(0, 0, 10, 10, rowPitch: 2, columnPitch: 2), .. Numbers(5u, 1f, 1f, 1f, 1f, 1f)],
            _ =>
            [
                .. Numbers(0u, 0u, 4u),
                .. Numbers(0u, 0u, 10u, 10u),
                .. Numbers(0u, 0u, uint.MaxValue, uint.MaxValue),
                .. Numbers(0u, 10u, 10u, 20u),
                .. Numbers(0u, 5u, 10u, 5u),
            ],
        };
        ushort[] samples = [.. Enumerable.Range(0, 100).Select(value => (ushort)value)];
        RawDecodeContext context = RawCorpusCase.Context() with { Limits = DecodeLimits.Default with { MaxPixels = 100 } };
        IReadOnlyList<RawCorrection> Corrections(int count) =>
            DngOpcodeList.Parse(List([.. Enumerable.Repeat((id, 0u, parameters), count)]), 2, 1);

        using RawPicture picture = Apply(Picture(10, 10, 1, samples), Corrections(most), context);

        Assert.Equal(samples, Samples(picture));
        Assert.Throws<ImageLimitExceededException>(() => Apply(Picture(10, 10, 1, samples), Corrections(most + 1), context));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(8)]
    public void A_cancelled_token_ends_the_work_with_its_own_exception(int workers)
    {
        using var cancelled = new CancellationTokenSource();
        cancelled.Cancel();
        RawDecodeContext context = RawCorpusCase.Context(workers) with { CancellationToken = cancelled.Token };
        using RawFrame frame = Frame(8, 8, 1, Facts(new RectI(0, 0, 8, 8), Identity), new ushort[64]);

        var thrown = Assert.ThrowsAny<OperationCanceledException>(() => RawLinearizer.Linearize(frame, context));

        Assert.Equal(cancelled.Token, thrown.CancellationToken);
    }

    private static RawDecodeContext Limited(long bytes) =>
        RawCorpusCase.Context() with
        {
            Limits = DecodeLimits.Default with { MaxDecompressedBytes = bytes },
        };
}
