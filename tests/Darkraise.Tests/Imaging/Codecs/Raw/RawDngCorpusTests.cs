using System.Text.Json;
using Darkraise.Imaging;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Formats.Raw;
using Darkraise.Imaging.Formats.Raw.Correction;
using Darkraise.Imaging.Formats.Raw.Demosaic;
using Darkraise.Imaging.Formats.Raw.Dng;
using Darkraise.Imaging.Testing;
using Darkraise.IO;
using Darkraise.Tests.Imaging.Codecs.Raw.Correction;
using Darkraise.Tests.Imaging.Codecs.Raw.Demosaic;

namespace Darkraise.Tests.Imaging.Codecs.Raw;

// Every reference of every case, from the bytes of the file on.
public class RawDngCorpusTests
{
    // The tool stores the upper 16 bits of integers of these depths. The frame holds them as 32-bit floats, which round the
    // last eight of 32 bits: up to the next value of the upper 16 at most.
    private static readonly Dictionary<string, int> s_deepBits = new(StringComparer.Ordinal)
    {
        ["none-20"] = 20,
        ["none-24"] = 24,
        ["none-32"] = 32,
        ["deflate-32-p2"] = 32,
    };

    public static TheoryData<string> Readable =>
        [.. RawCorpusCase.All.Where(sample => !sample.Refuse).Select(sample => sample.Id)];

    [Fact]
    public void Every_case_is_read_or_refused()
    {
        Assert.Equal((96, 9), (Readable.Count, RawCorpusCase.All.Count(sample => sample.Refuse)));
        Assert.Equal(
            [("facts", 10), ("linear", 25), ("picture", 15), ("samples", 61)],
            RawCorpusCase
                .All.SelectMany(sample => sample.References)
                .GroupBy(reference => reference.Stage)
                .Select(stage => (stage.Key, stage.Count()))
                .Order()
        );
    }

    [Theory]
    [MemberData(nameof(Readable))]
    public void A_file_matches_its_references_at_every_stage(string id)
    {
        RawCorpusCase sample = RawCorpusCase.Get(id);
        foreach (RawReference reference in sample.References)
        {
            using RawFrame frame = Frame(sample);
            switch (reference.Stage)
            {
                case "facts":
                    CompareFacts(sample, reference, frame.Facts.Color);
                    break;
                case "samples":
                    CompareSamples(sample, reference, frame);
                    break;
                case "linear":
                    using (RawPicture linear = RawLinearizer.Linearize(frame, RawCorpusCase.Context(workers: 3)))
                        Compare(sample, reference, linear);
                    break;
                default:
                    ComparePicture(sample, reference, frame);
                    break;
            }
        }
    }

    [Theory]
    [InlineData("refuse-white-below-black", typeof(MalformedFileException))]
    // Nothing is left of its directory, which would say that it is a DNG.
    [InlineData("refuse-cut", typeof(UnsupportedFormatException))]
    [InlineData("refuse-compression", typeof(UnsupportedFormatException))]
    [InlineData("refuse-mandatory-opcode", typeof(UnsupportedFormatException))]
    [InlineData("refuse-staggered-layout", typeof(UnsupportedFormatException))]
    [InlineData("refuse-cfa-four-colours", typeof(UnsupportedFormatException))]
    [InlineData("refuse-linear-four", typeof(UnsupportedFormatException))]
    [InlineData("refuse-planar", typeof(UnsupportedFormatException))]
    public void A_refused_file_fails_with_the_cause_inside(string id, Type cause)
    {
        byte[] file = File.ReadAllBytes(RawCorpusCase.Get(id).FilePath);
        using var sink = new BufferSink();

        var failure = Assert.Throws<RawDecodeException>(() =>
            new RawDecoder().DecodeCameraSpace(file, sink, CancellationToken.None)
        );

        Assert.IsType(cause, failure.InnerException);
        Assert.Equal(failure.InnerException!.Message, failure.Message);
    }

    [Fact]
    public void A_refusal_by_size_keeps_its_own_type()
    {
        byte[] file = File.ReadAllBytes(RawCorpusCase.Get("refuse-huge").FilePath);
        using var sink = new BufferSink();

        Assert.Throws<ImageLimitExceededException>(() => new RawDecoder().DecodeCameraSpace(file, sink, CancellationToken.None));
    }

    private static RawFrame Frame(RawCorpusCase sample) =>
        new DngReader().ReadFrame(ByteSource.FromMemory(File.ReadAllBytes(sample.FilePath)), RawCorpusCase.Context(workers: 3));

    private static void CompareSamples(RawCorpusCase sample, RawReference reference, RawFrame frame)
    {
        RawStage expected = reference.Read();
        Assert.Equal((expected.Width, expected.Height, expected.Channels), (frame.Width, frame.Height, frame.Channels));
        double dropped = s_deepBits.TryGetValue(sample.Id, out int bits) ? Math.Pow(2, bits - 16) : 0;
        Assert.Equal(expected.IsFloat || dropped > 0, frame.IsFloat);
        double worst = 0;
        for (int y = 0, i = 0; y < frame.Height; y++)
        {
            for (int x = 0; x < frame.Width * frame.Channels; x++, i++)
            {
                double actual = frame.IsFloat ? frame.FloatRow(y)[x] : frame.Row(y)[x];
                double wanted = expected.IsFloat ? expected.Floats[i] : expected.Integers[i];
                double off = dropped > 0 ? actual / dropped - wanted : actual - wanted;
                if (dropped > 0 && off >= 0 && (off < 1 || (off == 1 && bits == 32)))
                    off = 0;
                worst = Math.Max(worst, Math.Abs(off));
            }
        }

        AssertWithin(sample, reference, worst);
    }

    private static void ComparePicture(RawCorpusCase sample, RawReference reference, RawFrame frame)
    {
        RawDecodeContext context = RawCorpusCase.Context(workers: 3);
        RawPicture linear = RawLinearizer.Linearize(frame, context);
        if (reference.Method is null)
        {
            using RawPicture picture = RawLinearizer.Apply(
                linear,
                frame.Facts.PictureCorrections,
                context,
                RawLinearizer.BufferBytes(frame)
            );
            Compare(sample, reference, picture);
            return;
        }

        using (linear)
        {
            RawMosaic pattern = Assert.IsType<RawMosaic>(linear.Mosaic);
            ushort[] stored = CorrectionFrames.Samples(linear);
            bool shot = reference.Gains == "shot";
            Assert.True(!shot || DemosaicRun.ShotGains.AsSpan().SequenceEqual(frame.Facts.Color.CamMul.AsSpan(0, 3)));
            ushort[] actual = DemosaicRun.Interpolate(
                stored,
                linear.Width,
                linear.Height,
                pattern,
                reference.Method is "ahd" or "xtrans3" ? DemosaicMethod.Best : DemosaicMethod.Fast,
                shot ? DemosaicRun.ShotGains : DemosaicRun.UnityGains,
                workers: 3,
                rgbCam: frame.Facts.Color.RgbCam
            );
            DemosaicRun.ClearLoneCorners(actual, linear.Width, linear.Height, pattern);
            RawStage expected = reference.Read();
            Assert.Equal((expected.Width, expected.Height, expected.Channels), (linear.Width, linear.Height, 3));
            Assert.Equal(0, reference.Tolerance);
            Assert.Equal(
                shot
                    ? DemosaicRun.WithoutShotGains(expected.Integers, stored, expected.Width, pattern)
                    : expected.Integers.ToArray(),
                actual
            );
        }
    }

    private static void Compare(RawCorpusCase sample, RawReference reference, RawPicture picture)
    {
        RawStage expected = reference.Read();
        Assert.Equal((expected.Width, expected.Height, expected.Channels), (picture.Width, picture.Height, picture.Channels));
        ushort[] samples = CorrectionFrames.Samples(picture);
        int worst = 0;
        for (int i = 0; i < samples.Length; i++)
            worst = Math.Max(worst, Math.Abs(samples[i] - expected.Integers[i]));
        AssertWithin(sample, reference, worst);
    }

    private static void CompareFacts(RawCorpusCase sample, RawReference reference, RawCameraColor color)
    {
        using JsonDocument facts = JsonDocument.Parse(
            File.ReadAllBytes(VerificationAssets.Path(RawCorpusCase.Root + reference.File))
        );
        double[] Numbers(string name) =>
            [.. facts.RootElement.GetProperty(name).EnumerateArray().Select(number => number.GetDouble())];

        // LibRaw does not read AsShotWhiteXY; DngColorTests holds the numbers.
        if (sample.Id != "colour-white-xy")
            AssertWithin(sample, reference, Worst(Numbers("camMul"), color.CamMul));
        AssertWithin(sample, reference, Worst(Numbers("preMul"), color.PreMul));
        AssertWithin(sample, reference, Worst(Numbers("rgbCam"), color.RgbCam));
    }

    private static double Worst(double[] expected, float[] actual)
    {
        Assert.Equal(expected.Length, actual.Length);
        return expected.Zip(actual, (want, got) => Math.Abs(want - got)).Max();
    }

    private static void AssertWithin(RawCorpusCase sample, RawReference reference, double worst) =>
        Assert.True(
            worst <= reference.Tolerance,
            $"{sample.Id}, {reference.File}: off by {worst}, {reference.Tolerance} allowed"
        );
}
