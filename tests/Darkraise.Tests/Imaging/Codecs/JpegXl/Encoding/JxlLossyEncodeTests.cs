using System.Globalization;
using System.Numerics;
using System.Text.Json;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Codecs.JpegXl;
using Darkraise.Imaging.Codecs.JpegXl.Bitstream;
using Darkraise.Imaging.Codecs.JpegXl.Encoding;
using Darkraise.Imaging.Codecs.JpegXl.Encoding.VarDct;
using Darkraise.Imaging.Pixels;
using Darkraise.Imaging.Testing;
using Darkraise.Imaging.Testing.Memory;
using Darkraise.Imaging.Testing.Quality;
using Darkraise.IO;
using Xunit;
using static Darkraise.Imaging.Tests.Codecs.JpegXl.Encoding.JxlEncodeFiles;
using PixelBuffer = Darkraise.Imaging.Pixels.PixelBuffer;
using PixelFormat = Darkraise.Imaging.Pixels.PixelFormat;

namespace Darkraise.Imaging.Tests.Codecs.JpegXl.Encoding;

// Whole files of the lossy encoder against conformance/jpeg-xl-encode.
public sealed class JxlLossyEncodeTests
{
    private const string Photo = "lossy-photo-d1-e7";

    public static TheoryData<string> Cases => [.. LossyCases(_ => true)];

    public static TheoryData<string> PlainCases => [.. LossyCases(id => JxlEncodeCorpus.Profile(id) is null)];

    public static TheoryData<string> ProfileCases => [.. LossyCases(id => JxlEncodeCorpus.Profile(id) is not null)];

    public static TheoryData<string> Formats => [.. Codec.EncodeFormats.Select(FormatName)];

    // Every record of the reference's encode in one run of ours, down to the bytes of its sections. The planes of a picture
    // with a profile are near the reference's and not equal (JxlXybTests has the reason), so the stages after its
    // conversion start from the reference's planes.
    [Theory]
    [MemberData(nameof(Cases))]
    public void Every_stage_is_the_reference_one(string id)
    {
        JsonElement row = JxlEncodeCorpus.Case(id);
        var parameters = new JxlEncoderParameters(
            JxlFrameKind.Lossy,
            row.GetProperty("distance").GetSingle(),
            row.GetProperty("effort").GetInt32()
        );
        using PixelBuffer source = Source(JxlEncodeCorpus.Source(id));
        byte[]? icc = JxlEncodeCorpus.Profile(id);
        JxlInputProfile profile = icc is null
            ? JxlInputProfile.Srgb(source.Format.ColorModel == ColorModel.Gray)
            : JxlInputProfile.Read(icc)!;
        JxlCodecMetadata metadata = JxlFileWriter.Describe(
            source.Width,
            source.Height,
            source.Format.SampleType == SampleType.UInt16 ? 16u : 8u,
            profile.Encoding,
            source.Format.AlphaMode != AlphaMode.None,
            lossy: true,
            orientation: 1
        );
        var stages = new StageComparison(id, startFromReference: icc is not null);

        JxlEncodedFrame frame = JxlFrameEncoder.EncodeLossy(
            source,
            profile,
            metadata,
            parameters,
            stages.Observe,
            TestContext.Current.CancellationToken
        );

        byte[][] sections = [.. JxlTraceState.Sections(id).Select(section => section.ToArray())];
        for (int i = 0; i < sections.Length; i++)
        {
            stages.Compare($"section {i}", sections[i], frame.Sections[i]);
        }

        Assert.True(stages.Differences.Count == 0, string.Join('\n', stages.Differences));
        Assert.Equal(sections.Length, frame.Sections.Length);
    }

    [Theory]
    [MemberData(nameof(PlainCases))]
    public void A_file_is_the_reference_byte_for_byte(string id)
    {
        byte[] file = EncodeCase(id);
        JxlEncodeCorpus.Keep(id + ".jxl", file);

        Assert.Equal(JxlEncodeCorpus.Encoded(id), file);
    }

    // The file states the profile's colour space, so the decoded samples are in it, as the source's are.
    [Theory]
    [MemberData(nameof(ProfileCases))]
    public void A_picture_with_a_profile_comes_back_in_its_colour_space(string id)
    {
        byte[] reference = JxlEncodeCorpus.Encoded(id);
        byte[] file = EncodeCase(id);
        JxlEncodeCorpus.Keep(id + ".jxl", file);

        Assert.InRange(file.Length, reference.Length * 0.985, reference.Length * 1.015);
        JpegXlColorEncoding expected = ReadInfo(reference).ColorEncoding;
        JpegXlColorEncoding stated = ReadInfo(file).ColorEncoding;
        Assert.False(stated.HasIccProfile);
        Assert.Equal(
            (expected.ColorSpace, expected.WhitePoint, expected.Primaries, expected.TransferFunction, expected.RenderingIntent),
            (stated.ColorSpace, stated.WhitePoint, stated.Primaries, stated.TransferFunction, stated.RenderingIntent)
        );
        Assert.All(Numbers(expected).Zip(Numbers(stated)), pair => Assert.Equal(pair.First, pair.Second, 1e-4));

        using PixelBuffer source = Source(JxlEncodeCorpus.Source(id));
        using PixelBuffer ours = Decode(file);
        using PixelBuffer theirs = Decode(reference);
        Assert.InRange(MeanDifference(source, ours), 0, MeanDifference(source, theirs) * 1.02);
    }

    [Theory]
    [InlineData("lossy-alpha-d1-e7")]
    [InlineData("lossy-alpha16-d1-e7")]
    public void Alpha_comes_back_exactly(string id)
    {
        using PixelBuffer source = Source(JxlEncodeCorpus.Source(id));
        using PixelBuffer decoded = Decode(EncodeCase(id));

        Assert.Equal(Alpha(source), Alpha(decoded));
    }

    // As in libjxl; the colour would cost bytes for what nobody sees.
    [Fact]
    public void Colour_under_transparent_alpha_becomes_that_of_its_surroundings()
    {
        using PixelBuffer source = PixelBuffer.Allocate(40, 30, PixelFormat.Rgba8);
        for (int y = 0; y < source.Height; y++)
        {
            for (int x = 0; x < source.Width; x++)
            {
                byte[] pixel = x is >= 16 and < 24 ? [255, 0, 0, 0] : [0, 128, 0, 255];
                pixel.CopyTo(source.GetRow(0, y)[(4 * x)..]);
            }
        }

        using PixelBuffer decoded = Decode(Encode(source, 0.1f, 7));

        Assert.Equal(Alpha(source), Alpha(decoded));
        Span<byte> hidden = decoded.GetRow(0, 15).Slice(4 * 20, 3);
        Assert.InRange(hidden[0], 0, 8);
        Assert.InRange(hidden[1], 120, 136);
        Assert.InRange(hidden[2], 0, 8);
    }

    [Theory]
    [MemberData(nameof(Formats))]
    public void Every_format_comes_back_near(string name)
    {
        PixelFormat format = Codec.EncodeFormats.Single(entry => FormatName(entry) == name);
        using PixelBuffer source = Drawn(301, 67, format, seed: 5);

        using PixelBuffer decoded = Decode(Encode(source, 1, 5));

        Assert.Equal((301, 67), (decoded.Width, decoded.Height));
        Assert.Equal(Alpha(source), Alpha(decoded));
        Assert.InRange(MeanDifference(source, decoded), 0, 0.02);
    }

    [Theory]
    [InlineData(3)]
    [InlineData(4)]
    [InlineData(5)]
    [InlineData(6)]
    [InlineData(7)]
    public void Every_effort_encodes_pictures_of_every_layout(int effort)
    {
        foreach (var (width, height) in new[] { (1, 1), (7, 1), (1, 9), (256, 256), (257, 3), (3, 513), (2049, 5), (6, 2300) })
        {
            using PixelBuffer source = Drawn(width, height, PixelFormat.Rgba8, seed: width);
            using PixelBuffer decoded = Decode(Encode(source, 1, effort));

            Assert.Equal((width, height), (decoded.Width, decoded.Height));
            Assert.Equal(Alpha(source), Alpha(decoded));
            Assert.InRange(MeanDifference(source, decoded), 0, 0.03);
        }
    }

    public static TheoryData<string> PhotographCases =>
        [.. LossyCases(id => id.StartsWith("lossy-photo-", StringComparison.Ordinal))];

    // JxlLossyPhotographTests' limits on a small photograph, for a run without the trait: its pictures are not among the
    // files a push fetches.
    [Theory]
    [MemberData(nameof(PhotographCases))]
    public void A_small_photograph_has_the_reference_size_and_score(string id)
    {
        byte[] file = EncodeCase(id);
        byte[] reference = JxlEncodeCorpus.Encoded(id);
        using PixelBuffer source = Source(JxlEncodeCorpus.Source(id));
        using PixelBuffer ours = Decode(file);
        using PixelBuffer theirs = Decode(reference);

        Assert.InRange(file.Length, 1, reference.Length * JxlLossyPhotographTests.PictureSize);
        Assert.InRange(
            Ssimulacra2.Score(source, ours),
            Ssimulacra2.Score(source, theirs) + JxlLossyPhotographTests.PictureScore,
            100
        );
    }

    // A higher distance gives a smaller file and a lower score.
    [Fact]
    public void The_distance_trades_the_score_for_the_size()
    {
        string[] ids = [.. new[] { "0.1", "0.5", "1", "2", "4", "8", "19" }.Select(distance => $"lossy-photo-d{distance}-e7")];
        using PixelBuffer source = Source(JxlEncodeCorpus.Source(Photo));
        byte[][] files = [.. ids.Select(EncodeCase)];
        double[] scores =
        [
            .. files.Select(file =>
            {
                using PixelBuffer decoded = Decode(file);
                return Ssimulacra2.Score(source, decoded);
            }),
        ];

        Assert.Equal(files.Select(file => file.Length).OrderDescending(), files.Select(file => file.Length));
        Assert.Equal(scores.OrderDescending(), scores);
        Assert.Equal(72.9, scores[2], 1.0);
    }

    [Fact]
    public void Options_of_the_base_type_give_distance_1_at_effort_7()
    {
        using PixelBuffer source = Source(JxlEncodeCorpus.Source(Photo));

        Assert.Equal(JxlEncodeCorpus.Encoded(Photo), EncodeFile([new EncodeFrame(source)], new EncoderOptions()));
        Assert.Equal(JxlEncodeCorpus.Encoded(Photo), EncodeFile([new EncodeFrame(source)], new JpegXlEncoderOptions()));
    }

    // Each frame is encoded on its own, so it shows what a still of its picture shows.
    [Fact]
    public void An_animation_shows_the_stills_of_its_pictures()
    {
        PixelBuffer[] pictures = [.. Enumerable.Range(1, 3).Select(seed => Drawn(70, 45, PixelFormat.Rgba8, seed))];
        EncodeFrame[] frames = [.. pictures.Select((picture, i) => new EncodeFrame(picture, TimeSpan.FromMilliseconds(40 + i)))];
        var options = new JpegXlEncoderOptions { Distance = 2, LoopCount = 9 };
        byte[] file = EncodeFile(frames, options);
        ImageInfo info = Identify(file);

        Assert.Equal(9, info.Animation!.LoopCount);
        Assert.Equal([40, 41, 42], info.Animation.FrameDelays.Select(delay => delay.TotalMilliseconds));
        for (int i = 0; i < pictures.Length; i++)
        {
            using PixelBuffer shown = Decode(file, i);
            using PixelBuffer still = Decode(Encode(pictures[i], 2, 7));
            Assert.Equal(Samples(still), Samples(shown));
        }

        using var output = new MemoryStream();
        using IPushEncodeSession session = ((IPushEncodingCodec)Codec).BeginPush(output, options, CancellationToken.None);
        foreach (EncodeFrame frame in frames)
        {
            session.Add(frame);
            frame.Buffer.Dispose();
        }

        session.Finish();
        Assert.Equal(file, output.ToArray());
    }

    [Fact]
    public void Metadata_and_orientation_come_back()
    {
        byte[] exif = [0x4D, 0x4D, 0, 42, 0, 0, 0, 8, 0, 1, 0x01, 0x12, 0, 3, 0, 0, 0, 1, 0, 3, 0, 0, 0, 0, 0, 0];
        byte[] xmp = "<x:xmpmeta xmlns:x='adobe:ns:meta/'/>"u8.ToArray();
        using PixelBuffer picture = Drawn(31, 17, PixelFormat.Rgb8, 1);
        picture.Orientation = 6;
        ImageInfo info = Identify(Encode(picture, 1, 3, new ImageMetadata(null, exif, xmp)));

        Assert.Equal(6, info.Orientation);
        Assert.Equal(xmp, info.Xmp);
        exif[19] = 6;
        Assert.Equal(exif, info.Exif);
    }

    // Colour is stored in XYB whatever the picture's samples are; alpha is stored as it is.
    [Theory]
    [InlineData("rgb16", false)]
    [InlineData("gray16", false)]
    [InlineData("rgba8", false)]
    [InlineData("rgba16", true)]
    public void Only_alpha_over_12_bits_needs_level_10(string name, bool level10)
    {
        using PixelBuffer picture = Drawn(9, 9, Codec.EncodeFormats.Single(entry => FormatName(entry) == name), 1);
        byte[] file = Encode(picture, 1, 3);

        Assert.Equal(!level10, file.AsSpan(0, 2).SequenceEqual<byte>([0xFF, 0x0A]));
        if (level10)
        {
            Assert.Equal<byte[]>([10], Boxes(file).Single(box => box.Type == 0x6A786C6C).Payload);
        }
    }

    [Theory]
    [InlineData("rgb-lut8.icc")]
    [InlineData("rgb-lut16.icc")]
    [InlineData("rgb-lutab.icc")]
    public void A_profile_of_tables_is_refused_before_a_sample_is_read(string name)
    {
        string message = RefusalOf(name).Message;

        Assert.Contains("ColorConvertingSink", message, StringComparison.Ordinal);
        Assert.Contains("JpegXlEncoderOptions.Lossless", message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("cmyk-lut8.icc")]
    [InlineData("gray-v4.icc")]
    [InlineData("lab-v4.icc")]
    public void A_profile_of_other_colours_is_refused_before_a_sample_is_read(string name) =>
        Assert.Contains("is not one of an RGB picture", RefusalOf(name).Message, StringComparison.Ordinal);

    [Theory]
    [InlineData(0)]
    [InlineData(150)]
    [InlineData(299)]
    public void A_token_cancelled_while_a_row_is_read_stops_the_encode(int rowsBefore)
    {
        using PixelBuffer drawn = Drawn(400, 300, PixelFormat.Rgb8, 1);
        using var cancellation = new CancellationTokenSource();
        using var memory = new WatchedMemory(drawn, rowsBefore, cancellation.Cancel);
        using PixelBuffer picture = PixelBuffer.Wrap(memory.Memory, 400, 300, PixelFormat.Rgb8, 1200);
        using var output = new MemoryStream();

        Assert.ThrowsAny<OperationCanceledException>(() =>
            Codec.Encode([new EncodeFrame(picture)], output, new JpegXlEncoderOptions(), cancellation.Token)
        );
        Assert.Equal(0, output.Length);
    }

    // An observer that cancels stands for a caller that does so while that stage runs.
    [Theory]
    [InlineData(nameof(JxlLossyStage.Converted))]
    [InlineData(nameof(JxlLossyStage.Analysed))]
    [InlineData(nameof(JxlLossyStage.Sharpened))]
    [InlineData(nameof(JxlLossyStage.TileCorrelated))]
    [InlineData(nameof(JxlLossyStage.TilesSearched))]
    [InlineData(nameof(JxlLossyStage.Quantized))]
    public void A_token_cancelled_after_a_stage_stops_the_encode(string stage)
    {
        using PixelBuffer picture = Drawn(400, 300, PixelFormat.Rgb8, 1);
        using var cancellation = new CancellationTokenSource();
        JxlInputProfile profile = JxlInputProfile.Srgb(gray: false);
        JxlCodecMetadata metadata = JxlFileWriter.Describe(400, 300, 8, profile.Encoding, alpha: false, lossy: true, 1);
        var seen = new List<JxlLossyStage>();

        Assert.ThrowsAny<OperationCanceledException>(() =>
            JxlFrameEncoder.EncodeLossy(
                picture,
                profile,
                metadata,
                new JxlEncoderParameters(JxlFrameKind.Lossy, 1, 7),
                (current, _, _, _) =>
                {
                    seen.Add(current);
                    if (current.ToString() == stage)
                    {
                        cancellation.Cancel();
                    }
                },
                cancellation.Token
            )
        );

        Assert.Equal(stage, seen[^1].ToString());
    }

    private static ArgumentException RefusalOf(string profile)
    {
        byte[] icc = File.ReadAllBytes(VerificationAssets.Path($"conformance/icc/cases/profiles/{profile}"));
        using var memory = new UnreadableMemory(64 * 64 * 3);
        using PixelBuffer picture = PixelBuffer.Wrap(memory.Memory, 64, 64, PixelFormat.Rgb8, 64 * 3);
        return Assert.Throws<ArgumentException>(() => Encode(picture, 1, 7, new ImageMetadata(icc)));
    }

    private static IEnumerable<string> LossyCases(Func<string, bool> selected) =>
        Rows("cases")
            .Where(row => row.GetProperty("kind").GetString() == "lossy")
            .Select(row => row.GetProperty("id").GetString()!)
            .Where(selected);

    private static byte[] EncodeCase(string id)
    {
        JsonElement row = JxlEncodeCorpus.Case(id);
        using PixelBuffer source = Source(JxlEncodeCorpus.Source(id));
        var metadata = new ImageMetadata(IccProfile: JxlEncodeCorpus.Profile(id));
        return Encode(source, row.GetProperty("distance").GetSingle(), row.GetProperty("effort").GetInt32(), metadata);
    }

    private static byte[] Encode(PixelBuffer picture, float distance, int effort, ImageMetadata? metadata = null) =>
        EncodeFile(
            [new EncodeFrame(picture)],
            new JpegXlEncoderOptions
            {
                Distance = distance,
                Effort = effort,
                Metadata = metadata,
            }
        );

    private static JpegXlInfo ReadInfo(byte[] file)
    {
        using IByteSource source = ByteSource.FromMemory(file);
        return Codec.ReadInfo(source, DecodeLimits.Default, CancellationToken.None);
    }

    private static double[] Numbers(JpegXlColorEncoding encoding) =>
        [
            encoding.Gamma,
            .. new[] { encoding.WhitePointXy, encoding.Red, encoding.Green, encoding.Blue }.SelectMany(point =>
                new[] { point.X, point.Y }
            ),
        ];

    private static ushort[] Alpha(PixelBuffer picture)
    {
        int channels = Channels(picture);
        return picture.Format.AlphaMode == AlphaMode.None
            ? []
            : [.. Samples(picture).Where((_, i) => i % channels == channels - 1)];
    }

    // Of the colour samples, visible or not, 1 being the whole range.
    private static double MeanDifference(PixelBuffer first, PixelBuffer second)
    {
        Assert.Equal(first.Format.SampleType, second.Format.SampleType);
        Assert.Equal(Channels(first), Channels(second));
        double range = first.Format.SampleType == SampleType.UInt16 ? ushort.MaxValue : byte.MaxValue;
        return Samples(first).Zip(Samples(second)).Average(pair => Math.Abs(pair.First - pair.Second)) / range;
    }

    private static int Channels(PixelBuffer picture) =>
        picture.Format.BytesPerPixel(0) / (picture.Format.SampleType == SampleType.UInt16 ? 2 : 1);

    // Holds what each stage left against the records of the reference's encode.
    private sealed class StageComparison(string id, bool startFromReference)
    {
        // The masks and the field differ from libjxl's in their last bits at the border of a tile (JxlQuantAnalysisTests).
        private const double AnalysisTolerance = 1.0 / (1 << 18);

        private readonly List<sbyte> _firstCorrelation = [];
        private readonly JxlVarDctState _reference = JxlTraceState.Load(id).State;
        private readonly JxlEncodeTrace _trace = JxlEncodeCorpus.Trace(id);

        // One line per record that differs, in the order of the stages.
        public List<string> Differences { get; } = [];

        public void Observe(JxlLossyStage stage, JxlVarDctState state, JxlXybImage image, JxlQuantAnalysis? analysis)
        {
            switch (stage)
            {
                case JxlLossyStage.Converted:
                    if (startFromReference)
                    {
                        for (int c = 0; c < 3; c++)
                        {
                            _trace.Values<float>($"xyb/{c}").CopyTo(image.Planes[c], 0);
                        }
                    }

                    ComparePlanes("xyb", image);
                    CompareRecord("qm_scale", [(int)state.Header.XQmScale, (int)state.Header.BQmScale]);
                    break;
                case JxlLossyStage.Analysed:
                    // Below effort 5 there is no analysis to record.
                    if (_trace.Has("quant_field_initial"))
                    {
                        CompareRecord("quant_field_initial", analysis!.Field, AnalysisTolerance);
                        CompareRecord("masking", analysis.Mask, AnalysisTolerance);
                        CompareRecord("masking1x1", analysis.Mask1X1);
                    }

                    CompareRecord("quantizer", [state.GlobalScale, state.QuantDc]);
                    break;
                case JxlLossyStage.Sharpened:
                    ComparePlanes("xyb_sharpened", image);
                    break;
                case JxlLossyStage.TileCorrelated:
                    int tile = _firstCorrelation.Count / 2;
                    _firstCorrelation.AddRange([state.YToX[tile], state.YToB[tile]]);
                    break;
                case JxlLossyStage.TilesSearched:
                    CompareRecord("cfl_first", [.. _firstCorrelation]);
                    CompareRecord("ac_strategy", state.Strategy);
                    CompareRecord("quant_field_adjusted", analysis!.Field, AnalysisTolerance);
                    CompareRecord("raw_quant_field", state.QuantField);
                    CompareRecord("ytox", state.YToX);
                    CompareRecord("ytob", state.YToB);
                    break;
                case JxlLossyStage.Quantized:
                    CompareQuantized(state);
                    break;
            }
        }

        // The tolerance is a share of the expected value.
        public void Compare<T>(string name, T[] expected, T[] actual, double tolerance = 0)
            where T : struct, INumber<T>
        {
            int different = 0;
            double largest = 0;
            for (int i = 0; i < Math.Min(expected.Length, actual.Length); i++)
            {
                double value = double.CreateChecked(expected[i]);
                double difference = Math.Abs(double.CreateChecked(actual[i]) - value);
                if (!(difference <= Math.Abs(value) * tolerance))
                {
                    different++;
                    largest = Math.Max(largest, difference);
                }
            }

            if (different > 0 || expected.Length != actual.Length)
            {
                Differences.Add(
                    $"{name}: {different} of {expected.Length} values differ, by {largest:G3} at most; ours are {actual.Length}"
                );
            }
        }

        private void CompareRecord<T>(string record, T[] actual, double tolerance = 0)
            where T : unmanaged, INumber<T> => Compare(record, _trace.Values<T>(record), actual, tolerance);

        private void ComparePlanes(string record, JxlXybImage image)
        {
            for (int c = 0; c < 3; c++)
            {
                CompareRecord($"{record}/{c}", image.Planes[c]);
            }
        }

        private void CompareQuantized(JxlVarDctState state)
        {
            Compare("quant field", _reference.QuantField, state.QuantField);
            for (int c = 0; c < 3; c++)
            {
                Compare($"dc/{c}", _reference.Dc[c], state.Dc[c]);
                for (int group = 0; group < state.Coefficients.Length; group++)
                {
                    CompareRecord($"coefficients/{group}/{c}", state.Coefficients[group][c]);
                }
            }

            CompareRecord("epf_sharpness", state.EpfSharpness);
        }
    }
}

// The size and the quality of photographs, by the limits of jxl_encode_generate.py --check, and the memory of an encode.
[Corpus]
[Collection(JxlMemoryGroup.Name)]
public sealed class JxlLossyPhotographTests
{
    private const double TotalSize = 1.005;
    internal const double PictureSize = 1.015;
    private const double MeanScore = -0.1;
    internal const double PictureScore = -0.4;

    public static TheoryData<float, int> Settings
    {
        get
        {
            var settings = new TheoryData<float, int>();
            foreach (var (distance, effort) in LossyRows().Select(row => (row.Distance, row.Effort)).Distinct())
            {
                settings.Add(distance, effort);
            }

            return settings;
        }
    }

    [Theory]
    [MemberData(nameof(Settings))]
    public void The_photographs_have_the_reference_size_and_score(float distance, int effort)
    {
        PhotographRow[] rows = [.. LossyRows().Where(row => (row.Distance, row.Effort) == (distance, effort))];
        (int Bytes, double Score)[] ours = [.. rows.Select(Measure)];

        Assert.Equal(6, rows.Length);
        Assert.InRange(ours.Sum(row => (long)row.Bytes), 1, rows.Sum(row => row.Bytes) * TotalSize);
        Assert.InRange(ours.Zip(rows).Average(pair => pair.First.Score - pair.Second.Score), MeanScore, double.MaxValue);
    }

    [Theory]
    [Trait("Category", "EncodeMemory")]
    [InlineData(3, 1)]
    [InlineData(5, 1)]
    [InlineData(7, 1)]
    [InlineData(7, 0.1)]
    public void An_encode_stays_within_60_bytes_per_pixel(int effort, float distance)
    {
        using PixelBuffer picture = JxlEncodeCorpus.Mosaic(3072);
        MeasureMemory(picture, effort, distance, bytesPerPixel: 60);
    }

    // Buffers of a fixed number of rows are most of what a wide picture of few rows takes.
    [Theory]
    [Trait("Category", "EncodeMemory")]
    [InlineData(65536, 16, "rgb8")]
    [InlineData(16384, 272, "rgb8")]
    [InlineData(65536, 16, "rgba8")]
    [InlineData(16, 65536, "rgb8")]
    public void A_long_thin_picture_stays_within_80_bytes_per_pixel(int width, int height, string format)
    {
        using PixelBuffer picture = Drawn(width, height, Codec.EncodeFormats.Single(entry => FormatName(entry) == format), 3);
        MeasureMemory(picture, effort: 7, distance: 1, bytesPerPixel: 80);
    }

    private static void MeasureMemory(PixelBuffer picture, int effort, float distance, int bytesPerPixel)
    {
        long pixels = (long)picture.Width * picture.Height;
        using var output = new CountingStream();
        long peak = LiveBytesMeter.PeakOf(
            pixels * bytesPerPixel,
            () =>
                Codec.Encode(
                    [new EncodeFrame(picture)],
                    output,
                    new JpegXlEncoderOptions { Distance = distance, Effort = effort },
                    TestContext.Current.CancellationToken
                )
        );

        TestContext.Current.SendDiagnosticMessage(
            $"{picture.Width}x{picture.Height}, effort {effort}, distance {distance}: {(double)peak / pixels:F1} bytes per pixel, {output.Length} written"
        );
        Assert.InRange(peak, 1, pixels * bytesPerPixel);
    }

    // The size and the score of our file for a row, each within a picture's limit of the row's.
    private static (int Bytes, double Score) Measure(PhotographRow row)
    {
        using PixelBuffer source = Source(File.ReadAllBytes(VerificationAssets.Path(row.Path)));
        var options = new JpegXlEncoderOptions { Distance = row.Distance, Effort = row.Effort };
        byte[] file = EncodeFile([new EncodeFrame(source)], options);
        JxlEncodeCorpus.Keep(string.Create(CultureInfo.InvariantCulture, $"{row.Image}-d{row.Distance}-e{row.Effort}.jxl"), file);
        using PixelBuffer decoded = Decode(file);
        double score = Ssimulacra2.Score(source, decoded);

        Assert.InRange(file.Length, 1, row.Bytes * PictureSize);
        Assert.InRange(score, row.Score + PictureScore, double.MaxValue);
        return (file.Length, score);
    }

    private static IEnumerable<PhotographRow> LossyRows() =>
        Rows("photographs")
            .Where(row => row.GetProperty("distance").GetDouble() > 0)
            .Select(row => new PhotographRow(
                row.GetProperty("image").GetString()!,
                row.GetProperty("distance").GetSingle(),
                row.GetProperty("effort").GetInt32(),
                row.GetProperty("bytes").GetInt32(),
                row.GetProperty("ssimulacra2").GetDouble()
            ));

    private sealed record PhotographRow(string Image, float Distance, int Effort, long Bytes, double Score)
    {
        public string Path => $"benchmark/png/images/{Image}.png";
    }
}
