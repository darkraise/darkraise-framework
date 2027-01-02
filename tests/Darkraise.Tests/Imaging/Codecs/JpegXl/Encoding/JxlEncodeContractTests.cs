using System.Runtime.Intrinsics;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Codecs.JpegXl;
using Darkraise.Imaging.Codecs.JpegXl.Bitstream;
using Darkraise.Imaging.Codecs.JpegXl.Encoding;
using Darkraise.Imaging.Codecs.JpegXl.Encoding.Bitstream;
using Darkraise.Imaging.Codecs.JpegXl.Encoding.Modular;
using Darkraise.Imaging.Codecs.JpegXl.Encoding.Simd;
using Darkraise.Imaging.Testing;
using Darkraise.IO;
using Xunit;
using PixelBuffer = Darkraise.Imaging.Pixels.PixelBuffer;
using PixelFormat = Darkraise.Imaging.Pixels.PixelFormat;

namespace Darkraise.Imaging.Tests.Codecs.JpegXl.Encoding;

public sealed class JxlEncodeContractTests
{
    // ((v0+v4)+(v3+v7)) + ((v1+v5)+(v2+v6)): the 1 in lane 4 is lost against lane 0. Adding in lane order, or each half
    // by itself first, gives 1.
    [Fact]
    public void A_lane_sum_adds_in_the_reference_order() =>
        Assert.Equal(0.5f, JxlFloat8.Sum(new JxlFloat8(Vector256.Create(16777216f, 0.5f, 0f, -16777216f, 1f, 0f, 0f, 0f))));

    // 1 + 2^-23 squared needs one more bit than a float has: a fused product keeps it, two roundings lose it.
    [Fact]
    public void MulAdd_rounds_twice()
    {
        var value = JxlFloat8.Splat(1.0000001f);

        Assert.Equal(0f, JxlFloat8.MulAdd(value, value, JxlFloat8.Splat(-1.0000002f)).Value.GetElement(0));
    }

    [Fact]
    public void A_token_keeps_its_context_beside_the_length_flag()
    {
        var token = new JxlToken(458, 9, isLz77Length: true);

        Assert.Equal((458u, 9u, true), (token.Context, token.Value, token.IsLz77Length));
    }

    [Fact]
    public void Options_refuse_values_out_of_range()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new JpegXlEncoderOptions { Distance = 0 });
        Assert.Throws<ArgumentOutOfRangeException>(() => new JpegXlEncoderOptions { Distance = 20 });
        Assert.Throws<ArgumentOutOfRangeException>(() => new JpegXlEncoderOptions { Distance = float.NaN });
        Assert.Throws<ArgumentOutOfRangeException>(() => new JpegXlEncoderOptions { Effort = 2 });
        Assert.Throws<ArgumentOutOfRangeException>(() => new JpegXlEncoderOptions { Effort = 8 });
        Assert.Throws<ArgumentOutOfRangeException>(() => new JpegXlEncoderOptions { LoopCount = -1 });
    }

    [Fact]
    public void A_trace_reads_the_records_of_its_case_and_of_its_base()
    {
        JxlEncodeTrace trace = JxlEncodeCorpus.Trace("lossy-photo-d1-e5");

        Assert.Equal([72, 272], trace.Dims("xyb/1"));
        Assert.Equal([9, 34], trace.Dims("raw_quant_field"));
        Assert.All(trace.Values<int>("raw_quant_field"), value => Assert.InRange(value, 1, 256));
    }

    // The written codes with approximate histograms are the tree's and the samples', then for a VarDCT frame the
    // coefficients'; the others are the context maps' and coefficient orders'.
    [Theory]
    [InlineData("lossless-photo-e3", 0, 3)]
    [InlineData("lossless-photo-e4", 0, 4)]
    [InlineData("lossless-photo-e5", 0, 5)]
    [InlineData("lossless-photo-e7", 0, 7)]
    [InlineData("lossy-photo-d1-e3", 1, 3)]
    [InlineData("lossy-photo-d1-e4", 1, 4)]
    [InlineData("lossy-photo-d1-e7", 1, 7)]
    [InlineData("jpeg-photo-444-e3", 2, 3)]
    [InlineData("jpeg-photo-444-e7", 2, 7)]
    public void The_histogram_searches_are_the_reference_ones(string id, int kind, int effort)
    {
        JxlEncodeTrace trace = JxlEncodeCorpus.Trace(id);
        var frame = (JxlFrameKind)kind;
        int[] modular = Searches(JxlHistogramParameters.ForModular(new JxlEncoderParameters(frame, 1, effort)));
        int[][] expected =
            frame == JxlFrameKind.Lossless
                ? [modular, modular]
                : [modular, modular, Searches(JxlHistogramParameters.Coefficients)];

        Assert.Equal(
            expected,
            Enumerable
                .Range(0, 1000)
                .TakeWhile(n => trace.Has($"code/{n}/params"))
                .Select(n => Array.ConvertAll(trace.Values<uint>($"code/{n}/params"), value => (int)value))
                .Where(values => values[4] == (int)JxlHistogramStrategy.Approximate && values[6] == 1)
                .Select(values => values[1..5])
        );
    }

    private static int[] Searches(JxlHistogramParameters parameters) =>
        [(int)parameters.Clustering, (int)parameters.UintMethod, (int)parameters.Lz77, (int)parameters.Strategy];

    // ISO/IEC 18181-1 §H.4: global, three streams per DC group, 17 tables, one per group.
    [Fact]
    public void Stream_numbers_follow_one_another()
    {
        var layout = new JxlStreamLayout(DcGroups: 2, Groups: 9);

        Assert.Equal(
            (2, 3, 6, 7, 24, 33),
            (
                JxlStreamLayout.VarDctDc(1),
                layout.ModularDc(0),
                layout.AcMetadata(1),
                layout.QuantTable(0),
                layout.ModularAc(0),
                layout.Count
            )
        );
    }

    [Fact]
    [Trait("Category", "Corpus")]
    public void The_memory_picture_is_put_together_from_whole_photographs()
    {
        using PixelBuffer mosaic = JxlEncodeCorpus.Mosaic(3072);
        using PixelBuffer last = CodecRegistry
            .CreateDefault()
            .DecodeToBuffer(
                ByteSource.FromFile(VerificationAssets.Path("benchmark/png/images/kodim22.png")),
                target: PixelFormat.Rgb8
            );

        Assert.Equal((3072, 2048), (mosaic.Width, mosaic.Height));
        Assert.Equal(last.GetRow(0, 511)[..2304].ToArray(), mosaic.GetRow(0, 2047)[(2304 * 3)..].ToArray());
    }

    // A header can count ticks of 1,024 seconds, so 32 bits of them pass what a TimeSpan holds.
    [Theory]
    [InlineData(1_000u, 10_240_000_000_000L)]
    [InlineData(1_000_000_000u, long.MaxValue)]
    [InlineData(4_000_000_000u, long.MaxValue)]
    public void A_delay_past_the_longest_time_is_the_longest_time(uint duration, long ticks)
    {
        using PixelBuffer image = PixelBuffer.Allocate(8, 8, PixelFormat.Rgb8);
        JxlCodecMetadata still = JxlFileWriter.Describe(8, 8, 8, JxlFileWriter.ExactColours(false, false), false, false, 1);
        JxlEncodedFrame frame = JxlFrameEncoder.EncodeLossless(
            image,
            still,
            new JxlEncoderParameters(JxlFrameKind.Lossless, 0, 3),
            CancellationToken.None
        );
        var animated = still with { Image = still.Image with { Animation = new JxlAnimationHeader(1, 1024, 0, false) } };
        Assert.True(JxlFileWriter.TryWriteImageHeader(animated, null, out byte[] header, CancellationToken.None));
        using var file = new MemoryStream();
        JxlFileWriter.Write(
            file,
            animated,
            0,
            header,
            [
                frame with
                {
                    Header = frame.Header with { Duration = duration, IsLast = false },
                },
                frame with
                {
                    Header = frame.Header with { Duration = 1, IsLast = true },
                },
            ],
            new JxlFileBoxes(null, null, null),
            CancellationToken.None
        );

        using var source = Darkraise.IO.ByteSource.FromMemory(file.ToArray());
        ImageInfo info = new JpegXlCodec().Identify(source, DecodeLimits.Default, CancellationToken.None);

        Assert.Equal(TimeSpan.FromTicks(ticks), info.Animation!.FrameDelays[0]);
    }
}
