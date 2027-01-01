using System.Buffers.Binary;
using System.Text.Json;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Codecs.Jpeg;
using Darkraise.Imaging.Codecs.JpegXl;
using Darkraise.Imaging.Codecs.JpegXl.Bitstream;
using Darkraise.Imaging.Codecs.JpegXl.Container;
using Darkraise.Imaging.Codecs.JpegXl.Encoding;
using Darkraise.Imaging.Codecs.JpegXl.Encoding.Jpeg;
using Darkraise.Imaging.Codecs.JpegXl.Encoding.Modular;
using Darkraise.Imaging.Codecs.JpegXl.Encoding.VarDct;
using Darkraise.Imaging.Codecs.JpegXl.Frames;
using Darkraise.Imaging.Codecs.JpegXl.Jpeg;
using Darkraise.Imaging.Codecs.JpegXl.VarDct;
using Darkraise.Imaging.Pixels;
using Darkraise.Imaging.Testing;
using Darkraise.Imaging.Testing.Memory;
using Darkraise.IO;
using Xunit;
using PixelBuffer = Darkraise.Imaging.Pixels.PixelBuffer;
using PixelFormat = Darkraise.Imaging.Pixels.PixelFormat;

namespace Darkraise.Imaging.Tests.Codecs.JpegXl.Encoding;

public sealed class JxlJpegRecompressorTests
{
    private const string Malformed = "malformed";

    private static readonly JxlReadLimits ReadLimits = new(DecodeLimits.Default.MaxMetadataBytes, DecodeLimits.Default.MaxItems);

    private static readonly JxlEncoderParameters Parameters = new(JxlFrameKind.Jpeg, 0, 7);

    // The files of conformance/jpeg that cjxl 0.11.2 does not recompress, each with why.
    private static readonly Dictionary<string, string> Refused = new()
    {
        ["photo-huff-base-420-q90-icc.jpg"] = "its ICC profile is damaged",
        ["photo-huff-base-420-q90-rst1-bad-restart.jpg"] = Malformed,
        ["photo-huff-base-420-q90-rst1-trunc-50.jpg"] = Malformed,
        ["photo-huff-base-420-q90-rst1-trunc-after-sos.jpg"] = Malformed,
        ["photo-huff-base-420-q90-rst1-trunc-sos-header.jpg"] = Malformed,
        ["synthetic-arith-dac.jpg"] = "it is arithmetic coded",
        ["synthetic-arith-prog-420-q90.jpg"] = "it is arithmetic coded",
        ["synthetic-arith-seq-420-q90.jpg"] = "it is arithmetic coded",
        ["synthetic-arith-seq-rst1-flip-arith.jpg"] = "it is arithmetic coded",
        ["synthetic-arith-seq-rst1.jpg"] = "it is arithmetic coded",
        ["synthetic-huff-base-3x1-1x1-1x1-q90.jpg"] = "it has a sampling factor of 3",
        ["synthetic-huff-base-411-q90.jpg"] = "it has a sampling factor of 4",
        ["synthetic-huff-base-cmyk-app14-q90.jpg"] = "it has 4 components",
        ["synthetic-huff-base-cmyk-noapp14-q90.jpg"] = "it has 4 components",
        ["synthetic-huff-base-ycck-app14-q90.jpg"] = "it has 4 components",
        ["synthetic-huff-base-ycck-noapp14-q90.jpg"] = "it has 4 components",
        ["synthetic-huff-seq-420-q90-p12.jpg"] = "it has 12 bits per sample",
        ["synthetic-lossless-sel1-pt0-12bit.jpg"] = "it is lossless",
        ["synthetic-lossless-sel1-pt0-16bit.jpg"] = "it is lossless",
        ["synthetic-lossless-sel1-pt0-2bit.jpg"] = "it is lossless",
        ["synthetic-lossless-sel1-pt0-8bit.jpg"] = "it is lossless",
        ["synthetic-lossless-sel1-pt2-8bit.jpg"] = "it is lossless",
        ["synthetic-lossless-sel2-pt0-8bit.jpg"] = "it is lossless",
        ["synthetic-lossless-sel3-pt0-8bit.jpg"] = "it is lossless",
        ["synthetic-lossless-sel4-pt0-8bit.jpg"] = "it is lossless",
        ["synthetic-lossless-sel5-pt0-8bit.jpg"] = "it is lossless",
        ["synthetic-lossless-sel6-pt0-8bit.jpg"] = "it is lossless",
        ["synthetic-lossless-sel7-pt0-8bit.jpg"] = "it is lossless",
    };

    public static TheoryData<string> Cases =>
        [
            "jpeg-photo-444-e7",
            "jpeg-photo-444-e3",
            "jpeg-photo-420-e7",
            "jpeg-photo-420-progressive-e7",
            "jpeg-gray-e7",
            "jpeg-exif-rotated-e7",
        ];

    public static TheoryData<string> Carried =>
        [
            "photo-444.jpg",
            "photo-444-rotated.jpg",
            "photo-420.jpg",
            "photo-420-progressive.jpg",
            "gray8.jpg",
            .. ConformanceFiles(carried: true),
        ];

    public static TheoryData<string> NotCarried => [.. ConformanceFiles(carried: false)];

    [Theory]
    [MemberData(nameof(Carried))]
    public void A_JPEG_is_rebuilt_from_its_record(string name)
    {
        byte[] file = ReadFile(name);
        Assert.Equal(file, Rebuild(Read(file)));
    }

    [Theory]
    [MemberData(nameof(Carried))]
    public void The_box_gives_the_record_back(string name) => AssertBoxGivesBack(Read(ReadFile(name)));

    [Theory]
    [MemberData(nameof(Cases))]
    public void The_box_has_the_reference_fields(string id)
    {
        byte[] reference = Box(id, JxlBoxes.Jbrd);
        var reader = new JxlBitReader(reference);
        JxlJpegData.Read(reader);
        int fields = (int)((reader.Position + 7) / 8);

        byte[] box = JxlJpegRecompressor.WriteReconstructionData(Read(JxlEncodeCorpus.Source(id)), CancellationToken.None);

        Assert.Equal(reference[..fields], box[..fields]);
        Assert.InRange(box.Length, fields + 1, reference.Length + 8);
    }

    [Theory]
    [MemberData(nameof(NotCarried))]
    public void What_the_reference_refuses_is_refused_with_a_reason_or_malformed(string name)
    {
        string expected = Refused[name];
        byte[] file = ReadFile(name);
        if (expected == Malformed)
        {
            Assert.Throws<MalformedFileException>(() => Try(file, out _));
            return;
        }

        Assert.Null(Try(file, out string? reason));
        Assert.Equal(expected, reason);
    }

    [Theory]
    [MemberData(nameof(Cases))]
    public void The_frame_holds_what_the_reference_encoded(string id)
    {
        JxlEncodeTrace trace = JxlEncodeCorpus.Trace(id);
        var (header, dimensions, _) = ReferenceFrame(JxlEncodeCorpus.Encoded(id));
        JxlJpegData data = Read(JxlEncodeCorpus.Source(id));
        JxlJpegFacts facts = JxlJpegRecompressor.Describe(data);
        Assert.Equal(header.ColorTransform, facts.ColorTransform);
        Assert.Equal(header.ChromaSubsampling.ChannelMode, facts.Subsampling.ChannelMode);

        JxlVarDctState state = JxlJpegRecompressor.CreateState(data, header, dimensions, Parameters, CancellationToken.None);

        var layout = new JxlStreamLayout((int)dimensions.NumDcGroups, (int)dimensions.NumGroups);
        Assert.Equal(1, layout.DcGroups);
        string dc = $"stream/{JxlStreamLayout.VarDctDc(0)}/channel/";
        string metadata = $"stream/{layout.AcMetadata(0)}/channel/";
        string table = $"stream/{layout.QuantTable(0)}/channel/";
        JxlQuantEncoding encoding = Assert.Single(state.QuantTables, entry => entry.Key == 0).Value;
        Assert.Equal(JxlQuantMode.Raw, encoding.Mode);
        for (int c = 0; c < 3; c++)
        {
            int stored = c < 2 ? c ^ 1 : c;
            Assert.Equal(trace.Values<int>(dc + stored), state.Dc[c]);
            Assert.Equal(trace.Values<int>(table + c), encoding.RawTable![(c * 64)..((c + 1) * 64)]);
            Assert.Equal(trace.Values<int>($"block_context/dc_thresholds/{c}"), state.BlockContexts.DcThresholds[c]);
            for (int group = 0; group < layout.Groups; group++)
            {
                AssertCoefficients(trace.Values<int>($"coefficients/{group}/{c}"), state.Coefficients[group][c]);
            }
        }

        Assert.Equal(trace.Values<int>(metadata + 0), Array.ConvertAll(state.YToX, factor => (int)factor));
        Assert.Equal(trace.Values<int>(metadata + 1), Array.ConvertAll(state.YToB, factor => (int)factor));
        int blocks = state.XBlocks * state.YBlocks;
        int[] transforms = trace.Values<int>(metadata + 2);
        Assert.Equal(transforms[..blocks], Array.ConvertAll(state.Strategy, strategy => strategy >> 1));
        Assert.All(state.Strategy, strategy => Assert.Equal(1, strategy & 1));
        Assert.Equal(transforms[blocks..], Array.ConvertAll(state.QuantField, quant => quant - 1));
        Assert.Equal(trace.Values<byte>("epf_sharpness"), state.EpfSharpness);
        Assert.Equal(trace.Values<uint>("block_context/qf_thresholds"), state.BlockContexts.QuantFieldThresholds);
        Assert.Equal(trace.Values<byte>("block_context/map"), state.BlockContexts.Map);
        Assert.Equal(state.BlockContexts.Map.Max() + 1, state.BlockContexts.Count);
    }

    [Theory]
    [MemberData(nameof(Cases))]
    public void The_quantiser_is_the_reference_one(string id)
    {
        var (header, dimensions, section) = ReferenceFrame(JxlEncodeCorpus.Encoded(id));
        var matrices = new JxlQuantWeights();
        matrices.DecodeDc(section);
        JxlQuantizer quantizer = JxlQuantizer.Read(section, matrices);

        JxlVarDctState state = JxlJpegRecompressor.CreateState(
            Read(JxlEncodeCorpus.Source(id)),
            header,
            dimensions,
            Parameters,
            CancellationToken.None
        );

        // 1 / InvGlobalScale is the scale over 65536, and InvQuantDc the scale's inverse over the DC quantiser.
        Assert.Equal(65536 / quantizer.InvGlobalScale, state.GlobalScale);
        Assert.Equal(quantizer.InvGlobalScale / quantizer.InvQuantDc, state.QuantDc);
        Assert.Equal(1.0f / (8 * 255), state.QuantTables[0].RawDenominator);
        for (int c = 0; c < 3; c++)
        {
            float cut = (float)(Math.Floor(state.DcQuant![c] * 128 * 65536) / 65536 / 128);
            Assert.InRange(matrices.DcQuant[c], cut * (1 - (1 / 1024f)), state.DcQuant[c]);
        }
    }

    // A gray picture of 128 x 128 blocks: 16384 = 2^14 values take (14 - 12) / 2 = 1 threshold. 8192 values of -5 are half
    // and not over it, so the cut comes at the next value, 7, as 7 - 1. The luma's two parts then number the chroma
    // contexts from 2 / 2 on: 1 and 2.
    [Fact]
    public void The_DC_is_split_where_half_of_a_large_picture_is_passed()
    {
        JxlVarDctState state = GrayFrame(i => i < 8192 ? (short)-5 : (short)7);

        Assert.Equal([6], state.BlockContexts.DcThresholds[1]);
        Assert.Empty(state.BlockContexts.DcThresholds[0]);
        Assert.Empty(state.BlockContexts.DcThresholds[2]);
        Assert.Equal(3 * 13 * 2, state.BlockContexts.Map.Length);
        Assert.Equal([0, 0], state.BlockContexts.Map[..2]);
        Assert.Equal([1, 2], state.BlockContexts.Map[26..28]);
        Assert.Equal([1, 2], state.BlockContexts.Map[52..54]);
        Assert.Equal(3, state.BlockContexts.Count);
    }

    [Fact]
    public void A_DC_step_and_value_the_half_floats_cannot_tell_apart_stays_exact()
    {
        JxlVarDctState state = GrayFrame(i => (short)(i % 2047), dcStep: 157);

        Assert.Equal(Enumerable.Range(0, 128 * 128).Select(i => i % 2047), state.Dc[1]);
    }

    // Runs the reference breaks no picture of the corpus has. The reset points, extra zero runs and padding bits are read
    // off the bit strings of HandMade by hand; libjxl 0.11.2 writes the same fields for each file.
    [Theory]
    [InlineData("zero runs before an end of block", new uint[] { }, new uint[] { 0, 2, 1, 3 }, "")]
    [InlineData("a zero in the padding", new uint[] { }, new uint[] { }, "000")]
    [InlineData("padding of two kinds", new uint[] { }, new uint[] { }, "1101011")]
    [InlineData("an end of band per block", new uint[] { 1, 2 }, new uint[] { }, "")]
    [InlineData("a refinement", new uint[] { 2, 2 }, new uint[] { }, "")]
    public void What_the_coefficients_do_not_show_is_recorded(string name, uint[] resetPoints, uint[] zeroRuns, string padding)
    {
        byte[] file = HandMade[name];
        JxlJpegData data = Read(file);

        Assert.Equal(resetPoints, data.Scans.SelectMany(scan => scan.ResetPoints));
        Assert.Equal(
            zeroRuns,
            data.Scans.SelectMany(scan => scan.ExtraZeroRuns).SelectMany(run => new[] { run.BlockIndex, run.Count })
        );
        Assert.Equal(padding, string.Concat(data.PaddingBits.Select(bit => (char)('0' + bit))));
        Assert.Equal(padding.Length > 0, data.HasZeroPaddingBit);
        Assert.Equal(file, Rebuild(data));
        AssertBoxGivesBack(data);
    }

    [Fact]
    public void A_refinement_adds_its_bits_to_the_coefficients()
    {
        short[] coefficients = Read(HandMade["a refinement"]).Components[0].Coefficients;

        var expected = new short[4 * 64];
        (expected[0], expected[1], expected[8]) = (3, 3, 1);
        (expected[64], expected[64 + 8]) = (2, -2);
        expected[128] = 3;
        (expected[192], expected[192 + 1]) = (2, 1);
        Assert.Equal(expected, coefficients);
    }

    [Theory]
    [InlineData("a refinement that ends in a zero run", "a refinement scan has a zero run that ends its band")]
    [InlineData("another restart interval", "it changes its restart interval")]
    [InlineData("fill bytes before a restart marker", "it has fill bytes before a restart marker")]
    [InlineData("a table defined again before the scan", "it has a quantisation table no component uses")]
    [InlineData("an arithmetic frame behind its conditioning", "it is arithmetic coded")]
    [InlineData("four quantisation tables", "it has more than 3 quantisation tables")]
    [InlineData("an unused quantisation table", "it has a quantisation table no component uses")]
    [InlineData("a height after the scan", "it states its height after the first scan")]
    [InlineData("a code of all ones", "a Huffman table uses the code of all ones")]
    [InlineData("one Huffman table", "it has a single Huffman table")]
    [InlineData("a deep first scan", "it sends its coefficients from bit 11")]
    [InlineData("a DC past the decoder's range", "it has the DC coefficient 2048, past 2047")]
    [InlineData("RGB with subsampling", "it is RGB with subsampled components")]
    [InlineData("bytes between markers", "it has more than 65535 bytes between two markers")]
    [InlineData("many markers", "it has more than 16384 markers")]
    [InlineData("a long tail", "it has 4260097 bytes after its end, more than 4260096")]
    public void A_JPEG_the_box_cannot_describe_is_refused(string name, string expected)
    {
        Assert.Null(Try(HandMade[name], out string? reason));
        Assert.Equal(expected, reason);
    }

    [Theory]
    [InlineData("a code no symbol has")]
    [InlineData("a coefficient past the band")]
    [InlineData("an end-of-band run past the scan")]
    [InlineData("an end-of-band run past a restart")]
    [InlineData("an undefined Huffman table")]
    [InlineData("the same bits twice")]
    [InlineData("a first pass after its refinement")]
    [InlineData("a missing restart marker")]
    [InlineData("a restart marker out of order")]
    [InlineData("an undefined quantisation table")]
    [InlineData("a scan of a component twice")]
    [InlineData("a scan of an unknown component")]
    [InlineData("two frames")]
    [InlineData("no scan data")]
    [InlineData("a DC past 16 bits")]
    [InlineData("no frame")]
    public void A_damaged_JPEG_is_malformed(string name) =>
        Assert.Throws<MalformedFileException>(() => Try(HandMade[name], out _));

    [Fact]
    public void Every_cut_of_a_file_is_malformed_or_comes_back()
    {
        byte[] file = ReadFile("gray8.jpg");
        for (int length = 0; length < file.Length; length++)
        {
            byte[] cut = file[..length];
            Assert.Throws<MalformedFileException>(() => Try(cut, out _));
        }
    }

    [Theory]
    [InlineData("gray8.jpg")]
    [InlineData("photo-huff-base-420-q90-rst1.jpg")]
    [InlineData("synthetic-huff-prog-420-q90.jpg")]
    public void A_file_with_a_wrong_bit_is_refused_or_comes_back(string name)
    {
        byte[] file = ReadFile(name);
        var random = new Random(20261223);
        int rebuilt = 0;
        for (int i = 0; i < 500; i++)
        {
            byte[] wrong = [.. file];
            wrong[random.Next(wrong.Length)] ^= (byte)(1 << random.Next(8));
            try
            {
                if (Try(wrong, out _) is { } data)
                {
                    Assert.Equal(wrong, Rebuild(data));
                    AssertBoxGivesBack(data);
                    rebuilt++;
                }
            }
            catch (Exception exception) when (exception is MalformedFileException or ImageLimitExceededException) { }
        }

        Assert.InRange(rebuilt, 1, 499);
    }

    [Fact]
    public void The_orientation_is_that_of_the_Exif_segment()
    {
        Assert.Equal(6, JxlJpegRecompressor.Describe(Read(ReadFile("photo-444-rotated.jpg"))).Orientation);
        Assert.Equal(1, JxlJpegRecompressor.Describe(Read(ReadFile("photo-444.jpg"))).Orientation);
    }

    [Fact]
    public void The_first_Exif_and_the_first_XMP_segment_are_the_ones_carried()
    {
        JxlJpegData data = Read(HandMade["two Exif and two XMP segments"]);
        JxlJpegFacts facts = JxlJpegRecompressor.Describe(data);

        Assert.Equal(TiffWithOrientation(6), facts.Exif);
        Assert.Equal("<x/>"u8.ToArray(), facts.Xmp);
        Assert.Equal(6, facts.Orientation);
        Assert.Equal(
            [JxlAppMarkerType.Exif, JxlAppMarkerType.Unknown, JxlAppMarkerType.Xmp, JxlAppMarkerType.Unknown],
            data.AppMarkerTypes
        );
        AssertBoxGivesBack(data);
    }

    [Theory]
    [InlineData("a profile in two chunks", true)]
    [InlineData("a profile without its second chunk", false)]
    [InlineData("a profile with its chunks swapped", false)]
    public void A_profile_is_carried_only_whole(string name, bool whole)
    {
        JxlJpegData data = Read(HandMade[name]);

        Assert.Equal(whole ? Profile() : null, JxlJpegRecompressor.Describe(data).IccProfile);
        Assert.All(data.AppMarkerTypes, type => Assert.Equal(whole ? JxlAppMarkerType.Icc : JxlAppMarkerType.Unknown, type));
        Assert.Equal(HandMade[name], Rebuild(data));
        AssertBoxGivesBack(data);
    }

    // Beside a profile's end lies what the file has next, so a size field that cannot hold the header and the tag count
    // must not pass as one.
    [Theory]
    [InlineData(0, 1)]
    [InlineData(100, 1000)]
    [InlineData(131, 40)]
    [InlineData(132, 1)]
    [InlineData(149, 1)]
    public void A_profile_whose_size_or_tag_count_is_wrong_is_damaged(int size, int tags)
    {
        byte[] file = ProfiledGray(profile =>
        {
            BinaryPrimitives.WriteInt32BigEndian(profile, size);
            BinaryPrimitives.WriteInt32BigEndian(profile.AsSpan(128), tags);
        });

        Assert.Null(Try(file, out string? reason));
        Assert.Equal("its ICC profile is damaged", reason);
        Assert.Null(Recompress(file));
    }

    // The picture then has no profile of its own, and a JPEG decoder ignores such a one too.
    [Theory]
    [InlineData("a gray profile in a colour picture")]
    [InlineData("a profile of unknown colours")]
    public void A_profile_that_is_not_for_the_picture_stays_in_the_box(string name)
    {
        JxlJpegData data = Read(HandMade[name]);

        Assert.Null(JxlJpegRecompressor.Describe(data).IccProfile);
        Assert.Equal([JxlAppMarkerType.Unknown], data.AppMarkerTypes);
        AssertBoxGivesBack(data);
        Assert.Equal(HandMade[name], Reconstruct(Recompress(HandMade[name])!));
    }

    [Theory]
    [InlineData("a restart interval stated twice")]
    [InlineData("a table defined twice alike")]
    [InlineData("a table defined again between scans")]
    [InlineData("arithmetic conditioning before a Huffman frame")]
    public void A_JPEG_with_repeated_or_idle_segments_comes_back(string name) =>
        Assert.Equal(HandMade[name], Reconstruct(Recompress(HandMade[name])!));

    // The first component is scanned under steps of 8, the others under steps of 16.
    [Fact]
    public void A_component_has_the_table_in_force_at_its_scan()
    {
        JxlJpegData data = Read(HandMade["a table defined again between scans"]);

        Assert.Equal([0u, 1u, 1u], data.Components.Select(component => component.QuantIndex));
        Assert.Equal([8, 16], data.Quant.Select(table => table.Values[0]));
    }

    // default_decompress_parms, with what examine_app0 and examine_app14 take for a JFIF and an Adobe segment: JFIF means
    // YCbCr, then the last Adobe segment's transform before the scan decides, then the ids.
    [Theory]
    [InlineData("ids 1, 2, 3", false)]
    [InlineData("ids R, G, B", true)]
    [InlineData("Adobe transform 0", true)]
    [InlineData("Adobe transform 1", false)]
    [InlineData("ids R, G, B and Adobe transform 1", false)]
    [InlineData("JFIF and Adobe transform 0", false)]
    [InlineData("JFIF and ids R, G, B", false)]
    [InlineData("another APP0 and ids R, G, B", true)]
    [InlineData("a cut JFIF and ids R, G, B", true)]
    [InlineData("a longer Adobe segment with transform 0", true)]
    [InlineData("Adobe transforms 1 and 0", true)]
    [InlineData("Adobe transform 0 after the scan", false)]
    public void The_colour_transform_is_the_one_the_JPEG_states(string name, bool rgb) =>
        Assert.Equal(
            rgb ? JxlColorTransform.None : JxlColorTransform.YCbCr,
            JxlJpegRecompressor.Describe(Read(HandMade[name])).ColorTransform
        );

    // libjxl's kHShift and kVShift: mode 1 is 2x2, 2 is 2x1, 3 is 1x2; the channels are Cb, Y, Cr.
    [Theory]
    [InlineData("synthetic-huff-base-444-q90.jpg", new uint[] { 0, 0, 0 })]
    [InlineData("synthetic-huff-base-422-q90.jpg", new uint[] { 0, 2, 0 })]
    [InlineData("synthetic-huff-base-440-q90.jpg", new uint[] { 0, 3, 0 })]
    [InlineData("photo-huff-base-420-q90.jpg", new uint[] { 0, 1, 0 })]
    [InlineData("synthetic-huff-base-1x2-2x1-1x1-q90.jpg", new uint[] { 2, 3, 0 })]
    public void The_subsampling_is_the_components_factors(string name, uint[] modes) =>
        Assert.Equal(modes, JxlJpegRecompressor.Describe(Read(ReadFile(name))).Subsampling.ChannelMode);

    [Fact]
    public void The_size_is_held_to_the_limits_before_the_coefficients_are_allocated()
    {
        // 64 luma blocks and 2 * 16 chroma ones: 128 bytes a block as read, of the luma still when all are held as groups of
        // 256 bytes a block, and 64 bytes a block beside them.
        const int Bytes = (64 * 128) + (96 * 256) + (96 * 64);
        byte[] file = ReadFile("photo-huff-base-420-q90-rst1.jpg");
        JxlJpegData data = Read(file);

        AssertRefusedBeforeAllocation(file, new DecodeLimits { MaxPixels = (data.Width * data.Height) - 1 });
        AssertRefusedBeforeAllocation(file, new DecodeLimits { MaxWidth = data.Width - 1 });
        AssertRefusedBeforeAllocation(file, new DecodeLimits { MaxHeight = data.Height - 1 });
        AssertRefusedBeforeAllocation(file, new DecodeLimits { MaxDecompressedBytes = Bytes - 1 });

        long requested = 0;
        AllocationHook.Requested = bytes => requested += bytes;
        try
        {
            Assert.Throws<ImageLimitExceededException>(() =>
                Try(file, out _, new DecodeLimits { MaxDecompressedBytes = Bytes, MaxPixels = data.Width * data.Height })
            );
        }
        finally
        {
            AllocationHook.Requested = null;
        }

        Assert.Equal(96 * 128, requested);
    }

    // The files of the corpus, and one whose box and rebuilt bytes are far more than its picture.
    [Theory]
    [InlineData("photo-444.jpg")]
    [InlineData("photo-420-progressive.jpg")]
    [InlineData("gray8.jpg")]
    [InlineData("a long tail within the limit")]
    public void What_is_taken_under_a_limit_comes_back_under_it(string name)
    {
        byte[] file = HandMade.TryGetValue(name, out byte[]? made) ? made : ReadFile(name);
        long low = 0;
        long least = DecodeLimits.Default.MaxDecompressedBytes;
        while (least - low > 1)
        {
            long limit = (low + least) / 2;
            bool passes =
                Record.Exception(() => Try(file, out _, new DecodeLimits { MaxDecompressedBytes = limit }))
                is not ImageLimitExceededException;
            (low, least) = passes ? (low, limit) : (limit, least);
        }

        var limits = new DecodeLimits { MaxDecompressedBytes = least };
        Assert.Equal(file, Reconstruct(Recompress(file, limits)!, limits));
    }

    [Fact]
    public void The_scans_are_held_to_their_limit()
    {
        byte[] file = ReadFile("photo-420-progressive.jpg");
        int scans = Read(file).Scans.Length;

        Assert.NotNull(Try(file, out _, new DecodeLimits { MaxScans = scans }));
        Assert.Throws<ImageLimitExceededException>(() => Try(file, out _, new DecodeLimits { MaxScans = scans - 1 }));
    }

    // Every coefficient in a scan of its own is 64 visits to the block, and one sent in two halves makes it 65.
    [Theory]
    [InlineData(64)]
    [InlineData(65)]
    public void The_scans_visit_a_block_as_often_as_the_JPEG_codec_allows(int visits)
    {
        byte[] end = Bits("000");
        bool halves = visits > 64;
        byte[] file = Progressive(
            8,
            [
                Scan(0, 0, 0x00, Bits("00")),
                .. Enumerable.Range(1, 62).Select(i => Scan(i, i, 0x00, end)),
                Scan(63, 63, halves ? 0x01 : 0x00, end),
                .. halves ? new[] { Scan(63, 63, 0x10, end) } : [],
            ]
        );
        using IByteSource source = ByteSource.FromMemory(file);
        using var sink = new BufferSink();

        Exception? decoder = Record.Exception(() =>
            new JpegCodec().Decode(source, new DecodeRequest(), sink, CancellationToken.None)
        );
        Exception? ours = Record.Exception(() => Try(file, out _));

        Assert.Equal(halves ? typeof(ImageLimitExceededException) : null, decoder?.GetType());
        Assert.Equal(halves ? typeof(ImageLimitExceededException) : null, ours?.GetType());
    }

    // Two APP1 of 1 + 2 + 6 + 26 = 35, a COM of 1 + 2 + 5, three bytes before a marker and a tail of ten.
    [Fact]
    public void The_bytes_kept_are_held_to_the_metadata_limit()
    {
        byte[] file = HandMade["segments, bytes between markers and a tail"];

        Assert.NotNull(Try(file, out _, new DecodeLimits { MaxMetadataBytes = 91 }));
        foreach (int limit in new[] { 34, 69, 77, 80, 90 })
        {
            Assert.Throws<ImageLimitExceededException>(() => Try(file, out _, new DecodeLimits { MaxMetadataBytes = limit }));
        }
    }

    // A block of the one component takes 128 + 256 + 64 bytes, each of its tokens 8 and each scan over it 1; a reset point
    // adds 4, a zero run 8, a padding bit 1. The least buffer of the rebuilt file and the fixed part come on top.
    [Theory]
    [InlineData("zero runs before an end of block", (2 * 448) + (3 * 8) + 2 + 16)]
    [InlineData("a zero in the padding", 448 + 8 + 1 + 3)]
    [InlineData("an end of band per block", (4 * 448) + (4 * 8) + 8 + 8)]
    public void What_a_scan_records_is_charged_to_the_decompressed_bytes(string name, long bytes)
    {
        bytes += 4096 + (2 * 1024 * 1024);
        Assert.NotNull(Try(HandMade[name], out _, new DecodeLimits { MaxDecompressedBytes = bytes }));
        Assert.Throws<ImageLimitExceededException>(() =>
            Try(HandMade[name], out _, new DecodeLimits { MaxDecompressedBytes = bytes - 1 })
        );
    }

    [Theory]
    [InlineData(nameof(JxlCheckpoint.JpegMarker), 3)]
    [InlineData(nameof(JxlCheckpoint.JpegMcuRow), 2)]
    public void A_cancelled_token_stops_the_read_at_the_next_marker_or_row(string site, long at)
    {
        byte[] file = ReadFile("photo-444.jpg");
        using var source = new CancellationTokenSource();
        var after = new List<(JxlCheckpoint, long)>();
        JxlCheckpoints.Hook = (checkpoint, value) =>
        {
            if (source.IsCancellationRequested)
            {
                after.Add((checkpoint, value));
            }

            if (checkpoint.ToString() == site && value == at)
            {
                source.Cancel();
            }
        };
        try
        {
            Assert.Throws<OperationCanceledException>(() =>
                JxlJpegRecompressor.TryRead(file, DecodeLimits.Default, out _, out _, source.Token)
            );
        }
        finally
        {
            JxlCheckpoints.Hook = null;
        }

        Assert.True(source.IsCancellationRequested);
        Assert.Empty(after);
    }

    [Fact]
    public void A_cancelled_token_stops_the_frame()
    {
        var (header, dimensions, _) = ReferenceFrame(JxlEncodeCorpus.Encoded("jpeg-photo-444-e7"));
        JxlJpegData data = Read(ReadFile("photo-444.jpg"));

        Assert.Throws<OperationCanceledException>(() =>
            JxlJpegRecompressor.CreateState(data, header, dimensions, Parameters, new CancellationToken(canceled: true))
        );
    }

    [Fact]
    public void A_cancelled_token_stops_the_box_at_the_next_piece()
    {
        JxlJpegData data = Read(HandMade["a long tail within the limit"]);
        using var source = new CancellationTokenSource();
        var seen = new List<long>();
        JxlCheckpoints.Hook = (checkpoint, value) =>
        {
            Assert.Equal(JxlCheckpoint.JpegBytes, checkpoint);
            seen.Add(value);
            if (value == 2 * 65536)
            {
                source.Cancel();
            }
        };
        try
        {
            Assert.Throws<OperationCanceledException>(() => JxlJpegDataFields.Write(data, source.Token));
        }
        finally
        {
            JxlCheckpoints.Hook = null;
        }

        Assert.Equal([0, 65536, 2 * 65536], seen);
    }

    // One bit of a coefficient, one marker, and a scan whose table has no code for what the picture holds.
    [Theory]
    [InlineData("none")]
    [InlineData("coefficient")]
    [InlineData("marker")]
    [InlineData("table")]
    public void What_does_not_give_the_JPEG_back_is_not_stored(string change)
    {
        byte[] file = ReadFile("photo-420.jpg");
        JxlJpegData data = Read(file);
        switch (change)
        {
            case "coefficient":
                data.Components[2].Coefficients[^64] ^= 1;
                break;
            case "marker":
                data.MarkerOrder[0] ^= 1;
                break;
            case "table":
                data.Components[0].Coefficients[1] = 1023;
                Assert.Throws<MalformedFileException>(() => Rebuild(data));
                break;
        }

        using var output = new MemoryStream();
        bool stored = JpegXlCodec.TryStore(data, file, output, null, DecodeLimits.Default, CancellationToken.None);

        Assert.Equal(change == "none", stored);
        Assert.Equal(stored, output.Length > 0);
    }

    private static byte[]? Recompress(byte[] file, DecodeLimits? limits = null)
    {
        using var output = new MemoryStream();
        using IByteSource source = ByteSource.FromMemory(file);
        bool taken = JxlEncodeFiles.Codec.TryRecompressJpeg(
            source,
            output,
            null,
            limits ?? DecodeLimits.Default,
            CancellationToken.None
        );
        Assert.Equal(taken, output.Length > 0);
        return taken ? output.ToArray() : null;
    }

    private static byte[] Reconstruct(byte[] file, DecodeLimits? limits = null)
    {
        using var output = new MemoryStream();
        using IByteSource source = ByteSource.FromMemory(file);
        Assert.True(
            JxlEncodeFiles.Codec.TryReconstructJpeg(source, output, limits ?? DecodeLimits.Default, CancellationToken.None)
        );
        return output.ToArray();
    }

    private static void AssertBoxGivesBack(JxlJpegData data)
    {
        JxlJpegData box = JxlJpegDataReader.Decode(
            JxlJpegRecompressor.WriteReconstructionData(data, CancellationToken.None),
            new JxlDecodeBudget(DecodeLimits.Default),
            CancellationToken.None
        );
        JxlJpegFacts facts = JxlJpegRecompressor.Describe(data);
        box.SetFromIcc(facts.IccProfile ?? new byte[100]);
        Assert.Equal(facts.Exif is null ? null : facts.Exif.Length + 4, JxlJpegMetadata.ExifBoxSize(box));
        Assert.Equal(facts.Xmp?.Length, JxlJpegMetadata.XmpBoxSize(box));
        if (facts.Exif is not null)
        {
            JxlJpegMetadata.SetExif(box, [0, 0, 0, 0, .. facts.Exif]);
        }

        if (facts.Xmp is not null)
        {
            JxlJpegMetadata.SetXmp(box, facts.Xmp);
        }

        Assert.Equal(data.MarkerOrder, box.MarkerOrder);
        Assert.Equal(data.AppMarkerTypes, box.AppMarkerTypes);
        Assert.Equal(data.AppData, box.AppData);
        Assert.Equal(data.ComData, box.ComData);
        Assert.Equal(data.InterMarkerData, box.InterMarkerData);
        Assert.Equal(data.TailData, box.TailData);
        Assert.Equal(data.RestartInterval, box.RestartInterval);
        Assert.Equal(data.HasZeroPaddingBit, box.HasZeroPaddingBit);
        Assert.Equal(data.PaddingBits, box.PaddingBits);
        Assert.Equivalent(data.HuffmanCodes, box.HuffmanCodes, strict: true);
        Assert.Equivalent(data.Scans, box.Scans, strict: true);
        Assert.Equal(
            data.Quant.Select(table => (table.Precision, table.Index, table.IsLast)),
            box.Quant.Select(table => (table.Precision, table.Index, table.IsLast))
        );
        Assert.Equal(
            data.Components.Select(component => (component.Id, component.QuantIndex)),
            box.Components.Select(component => (component.Id, component.QuantIndex))
        );
    }

    private static void AssertRefusedBeforeAllocation(byte[] file, DecodeLimits limits)
    {
        long requested = 0;
        AllocationHook.Requested = bytes => requested += bytes;
        try
        {
            Assert.Throws<ImageLimitExceededException>(() => Try(file, out _, limits));
        }
        finally
        {
            AllocationHook.Requested = null;
        }

        Assert.Equal(0, requested);
    }

    private static JxlVarDctState GrayFrame(Func<int, short> dc, int dcStep = 8)
    {
        const int Blocks = 128;
        var table = new JxlJpegQuantTable();
        Array.Fill(table.Values, dcStep);
        var component = new JxlJpegComponent
        {
            Id = 1,
            WidthInBlocks = Blocks,
            HeightInBlocks = Blocks,
            Coefficients = new short[Blocks * Blocks * 64],
        };
        for (int i = 0; i < Blocks * Blocks; i++)
        {
            component.Coefficients[i * 64] = dc(i);
        }

        var data = new JxlJpegData
        {
            Width = Blocks * 8,
            Height = Blocks * 8,
            Quant = [table],
            Components = [component],
        };
        return JxlJpegRecompressor.CreateState(
            data,
            ReferenceFrame(JxlEncodeCorpus.Encoded("jpeg-gray-e7")).Header,
            JxlFrameDimensions.Create(Blocks * 8, Blocks * 8, 1, 0, 0, modular: false, upsampling: 1),
            Parameters,
            CancellationToken.None
        );
    }

    private static void AssertCoefficients(int[] expected, int[] actual)
    {
        // libjxl's records hold a DC that nothing reads, and a full group of blocks for a subsampled channel.
        for (int i = 0; i < expected.Length; i += 64)
        {
            expected[i] = 0;
        }

        Assert.Equal(expected[..actual.Length], actual);
        Assert.True(expected.AsSpan(actual.Length).IndexOfAnyExcept(0) < 0);
    }

    private static IEnumerable<string> ConformanceFiles(bool carried)
    {
        using var document = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(JxlEncodeCorpus.Root, "encode.json")));
        return
        [
            .. document
                .RootElement.GetProperty("recompressed")
                .EnumerateArray()
                .Where(entry => entry.GetProperty("bytes").ValueKind != JsonValueKind.Null == carried)
                .Select(entry => entry.GetProperty("file").GetString()!),
        ];
    }

    private static byte[] ReadFile(string name)
    {
        string own = Path.Combine(JxlEncodeCorpus.Root, "cases", name);
        return File.ReadAllBytes(
            File.Exists(own) ? own : VerificationAssets.Path(Path.Combine("conformance", "jpeg", "cases", name))
        );
    }

    private static JxlJpegData? Try(ReadOnlyMemory<byte> file, out string? reason, DecodeLimits? limits = null)
    {
        bool read = JxlJpegRecompressor.TryRead(
            file,
            limits ?? DecodeLimits.Default,
            out JxlJpegData? data,
            out reason,
            CancellationToken.None
        );
        Assert.Equal(read, data is not null);
        Assert.Equal(read, reason is null);
        return data;
    }

    private static JxlJpegData Read(ReadOnlyMemory<byte> file)
    {
        JxlJpegData? data = Try(file, out string? reason);
        Assert.True(data is not null, reason);
        return data;
    }

    private static byte[] Rebuild(JxlJpegData data)
    {
        var (bytes, length) = JxlJpegWriter.Write(data, new JxlDecodeBudget(DecodeLimits.Default), CancellationToken.None);
        return bytes[..length];
    }

    private static byte[] Box(string id, uint type)
    {
        byte[] file = JxlEncodeCorpus.Encoded(id);
        using IByteSource source = ByteSource.FromMemory(file);
        JxlBox box = JxlCodestream.Open(source, ReadLimits, CancellationToken.None).Boxes.Single(entry => entry.Type == type);
        return file.AsSpan((int)box.PayloadOffset, (int)box.PayloadSize).ToArray();
    }

    // The header and size of the reference file's frame, and its first section, which starts with the DC steps.
    internal static (JxlFrameHeader Header, JxlFrameDimensions Dimensions, JxlBitReader Section) ReferenceFrame(byte[] file)
    {
        using IByteSource source = ByteSource.FromMemory(file);
        JxlCodestream codestream = JxlCodestream.Open(source, ReadLimits, CancellationToken.None);
        byte[] bytes = new byte[codestream.Length];
        codestream.Fetch(0, bytes);
        JxlHeaderInfo info = JxlHeader.Read(bytes, ReadLimits);
        var reader = new JxlBitReader(bytes.AsMemory((int)info.FirstFrameOffset));
        JxlFrameHeader header = JxlFrameHeader.Read(JxlFields.Reading(reader), info.Codec, isPreview: false);
        JxlFrameDimensions dimensions = header.Dimensions(info.Codec);
        JxlToc.Read(reader, JxlToc.Entries(dimensions, header.Passes.NumPasses), new JxlDecodeBudget(DecodeLimits.Default));
        return (header, dimensions, reader);
    }

    // 8x8 gray or colour blocks whose bits are spelled out, with the tables 0 of Tables.
    internal static Dictionary<string, byte[]> HandMade { get; } = CreateHandMade();

    // The DC codes are 00 for 0 bits, 01 for 1 and 10 for 2. The AC codes are 000 for an end of block or band, 001 for 16
    // zeros, 010 for a coefficient of 1 bit, 011 and 100 for a run of 2 and 4 bands or more, 101 for a zero and a
    // coefficient, 110 for 14 zeros and a coefficient.
    private static byte[] Tables =>
        Segment(0xC4, [.. Table(0x00, 2, [0, 1, 2]), .. Table(0x10, 3, [0x00, 0xF0, 0x01, 0x10, 0x20, 0x11, 0xE1])]);

    private static Dictionary<string, byte[]> CreateHandMade()
    {
        byte[] block = Bits("01 1 000");
        byte[] dc = Scan(0, 0, 0x00, Bits("01 1  00  00  00"));
        byte[] whole = Scan(0, 63, 0x00, block);
        byte[] colours = Bits("00 000  00 000  00 000");
        byte[] rgb = [.. "RGB"u8];
        byte[] exif = [.. "Exif\0\0"u8];
        byte[] xmp = [.. "http://ns.adobe.com/xap/1.0/\0"u8];
        byte[] profile = Profile();
        byte[] first = Segment(0xE2, [.. "ICC_PROFILE\0"u8, 1, 2, .. profile[..100]]);
        byte[] second = Segment(0xE2, [.. "ICC_PROFILE\0"u8, 2, 2, .. profile[100..]]);
        byte[] jfif = Segment(0xE0, [.. "JFIF\0"u8, 1, 1, 0, 0, 1, 0, 1, 0, 0]);
        byte[] step = Segment(0xDB, [0, .. Enumerable.Repeat((byte)8, 64)]);
        byte[] coarse = Segment(0xDB, [0, .. Enumerable.Repeat((byte)16, 64)]);
        byte[] conditioning = Segment(0xCC, [0x00, 0x10, 0x10, 0x05]);
        byte[] avi = Segment(0xE0, [.. "AVI1"u8, .. new byte[10]]);
        return new Dictionary<string, byte[]>
        {
            ["zero runs before an end of block"] = Gray(
                16,
                Scan(0, 63, 0x00, Bits("01 1 001 001 000  00 010 1 001 001 001 000"))
            ),
            ["a zero in the padding"] = Gray(8, Scan(0, 63, 0x00, Bits("00 000", "000"))),
            ["padding of two kinds"] = Gray(
                24,
                Segment(0xDD, [0, 1]),
                Scan(0, 63, 0x00, [.. block, 0xFF, 0xD0, .. Bits("00 000", "010"), 0xFF, 0xD1, .. Bits("01 0 000")])
            ),
            ["an end of band per block"] = Progressive(32, dc, Scan(1, 63, 0x00, Bits("000  000  011 0"))),
            ["a refinement"] = Progressive(
                32,
                Scan(0, 0, 0x01, Bits("01 1  00  00  00")),
                Scan(1, 63, 0x01, Bits("010 1 000  101 0 000  011 0")),
                Scan(1, 63, 0x10, Bits("010 1 1 011 0  0  000  010 1 000")),
                Scan(0, 0, 0x10, Bits("1 0 1 0"))
            ),
            ["a refinement that ends in a zero run"] = Progressive(
                8,
                Scan(0, 0, 0x00, Bits("01 1")),
                Scan(1, 63, 0x01, Bits("000")),
                Scan(1, 63, 0x10, Bits("001 001 000"))
            ),
            ["another restart interval"] = Gray(8, Segment(0xDD, [0, 1]), Segment(0xDD, [0, 2]), whole),
            ["a restart interval stated twice"] = Gray(
                16,
                Segment(0xDD, [0, 1]),
                Segment(0xDD, [0, 1]),
                Scan(0, 63, 0x00, [.. block, 0xFF, 0xD0, .. block])
            ),
            ["four quantisation tables"] = Gray(8, step, step, step, whole),
            ["an unused quantisation table"] = Gray(8, Segment(0xDB, [1, .. Enumerable.Repeat((byte)9, 64)]), whole),
            ["fill bytes before a restart marker"] = Gray(
                16,
                Segment(0xDD, [0, 1]),
                Scan(0, 63, 0x00, [.. block, 0xFF, 0xFF, 0xD0, .. block])
            ),
            ["a table defined twice alike"] = Gray(8, step, whole),
            ["a table defined again before the scan"] = Gray(8, coarse, whole),
            ["a table defined again between scans"] = Colour(
                [1, 2, 3],
                whole,
                coarse,
                Scan(0, 63, 0x00, block, [2]),
                Scan(0, 63, 0x00, block, [3])
            ),
            ["arithmetic conditioning before a Huffman frame"] = Join(step, conditioning, Frame(0xC0, 8, 8, [1]), Tables, whole),
            ["an arithmetic frame behind its conditioning"] = Join(step, conditioning, Frame(0xC9, 8, 8, [1]), Tables, whole),
            ["a height after the scan"] = Join(Frame(0xC0, 8, 0, [1]), Tables, whole),
            ["a code of all ones"] = Gray(8, Segment(0xC4, Table(0x10, 1, [0, 1])), whole),
            ["one Huffman table"] = Join(
                step,
                Frame(0xC2, 8, 8, [1]),
                Segment(0xC4, Table(0x00, 2, [0, 1, 2])),
                Scan(0, 0, 0x00, Bits("01 1"))
            ),
            ["a deep first scan"] = Progressive(8, Scan(0, 0, 0x0B, Bits("00"))),
            ["a DC past the decoder's range"] = Progressive(8, Scan(0, 0, 0x0A, Bits("10 10")), Scan(1, 63, 0x00, Bits("000"))),
            ["RGB with subsampling"] = Join(
                step,
                Frame(0xC0, 8, 8, rgb, firstFactors: 0x22),
                Tables,
                Scan(0, 63, 0x00, Bits("00 000 00 000 00 000 00 000 00 000 00 000"), rgb)
            ),
            ["bytes between markers"] = Gray(8, new byte[65536], whole),
            ["many markers"] = Gray(
                8,
                [.. Enumerable.Repeat(new byte[] { 0xFF, 0xD0 }, 16384).SelectMany(marker => marker), .. whole]
            ),
            ["a long tail"] = [.. Gray(8, whole), .. new byte[4260097]],
            ["a long tail within the limit"] = [.. Gray(8, whole), .. RandomBytes(4000000)],
            ["a code no symbol has"] = Gray(8, Scan(0, 63, 0x00, Bits("01 1 111"))),
            ["a coefficient past the band"] = Gray(8, Scan(0, 63, 0x00, Bits("01 1 010 1 001 001 001 110 1"))),
            ["an end-of-band run past the scan"] = Progressive(32, dc, Scan(1, 63, 0x00, Bits("100 01"))),
            ["an end-of-band run past a restart"] = Progressive(
                32,
                Segment(0xDD, [0, 2]),
                Scan(0, 0, 0x00, [.. Bits("01 1 00"), 0xFF, 0xD0, .. Bits("00 00")]),
                Scan(1, 63, 0x00, [.. Bits("100 00"), 0xFF, 0xD0, .. Bits("011 0")])
            ),
            ["an undefined Huffman table"] = Gray(8, Segment(0xDA, [1, 1, 0x01, 0, 63, 0]), block),
            ["the same bits twice"] = Progressive(32, dc, dc),
            ["a first pass after its refinement"] = Progressive(8, Scan(0, 0, 0x10, Bits("1")), Scan(0, 0, 0x01, Bits("00"))),
            ["a missing restart marker"] = Gray(16, Segment(0xDD, [0, 1]), Scan(0, 63, 0x00, [.. block, .. block])),
            ["a restart marker out of order"] = Gray(
                16,
                Segment(0xDD, [0, 1]),
                Scan(0, 63, 0x00, [.. block, 0xFF, 0xD1, .. block])
            ),
            ["an undefined quantisation table"] = Join(Frame(0xC0, 8, 8, [1]), Tables, whole),
            ["a scan of a component twice"] = Colour([1, 2, 3], Scan(0, 63, 0x00, colours, [1, 2, 2])),
            ["a scan of an unknown component"] = Gray(8, Scan(0, 63, 0x00, block, [2])),
            ["two frames"] = Gray(8, Frame(0xC0, 8, 8, [1]), whole),
            ["no scan data"] = Gray(8, Scan(0, 63, 0x00, [])),
            // Al 10 leaves a DC below 32, and eleven differences of 3 pass it.
            ["a DC past 16 bits"] = Progressive(96, Scan(0, 0, 0x0A, Bits(string.Concat(Enumerable.Repeat("10 11", 12))))),
            ["no frame"] = Join(step, Tables),
            ["two Exif and two XMP segments"] = Gray(
                8,
                Segment(0xE1, [.. exif, .. TiffWithOrientation(6)]),
                Segment(0xE1, [.. exif, .. TiffWithOrientation(3)]),
                Segment(0xE1, [.. xmp, .. "<x/>"u8]),
                Segment(0xE1, [.. xmp, .. "<y/>"u8]),
                whole
            ),
            ["a profile in two chunks"] = Gray(8, first, second, whole),
            ["a profile without its second chunk"] = Gray(8, first, whole),
            ["a profile with its chunks swapped"] = Gray(8, second, first, whole),
            ["a gray profile in a colour picture"] = Colour(
                [1, 2, 3],
                Segment(0xE2, [.. "ICC_PROFILE\0"u8, 1, 1, .. profile]),
                Scan(0, 63, 0x00, colours, [1, 2, 3])
            ),
            ["a profile of unknown colours"] = ProfiledGray(change => "WXYZ"u8.CopyTo(change.AsSpan(16))),
            ["ids 1, 2, 3"] = Colour([1, 2, 3], Scan(0, 63, 0x00, colours, [1, 2, 3])),
            ["ids R, G, B"] = Colour(rgb, Scan(0, 63, 0x00, colours, rgb)),
            ["Adobe transform 0"] = Colour([1, 2, 3], Adobe(0), Scan(0, 63, 0x00, colours, [1, 2, 3])),
            ["Adobe transform 1"] = Colour([1, 2, 3], Adobe(1), Scan(0, 63, 0x00, colours, [1, 2, 3])),
            ["ids R, G, B and Adobe transform 1"] = Colour(rgb, Adobe(1), Scan(0, 63, 0x00, colours, rgb)),
            ["another APP0 and ids R, G, B"] = Colour(rgb, avi, Scan(0, 63, 0x00, colours, rgb)),
            ["a cut JFIF and ids R, G, B"] = Colour(rgb, Segment(0xE0, [.. "JFIF\0"u8, 1, 1]), Scan(0, 63, 0x00, colours, rgb)),
            ["a longer Adobe segment with transform 0"] = Colour(
                [1, 2, 3],
                Segment(0xEE, [.. "Adobe"u8, 0, 100, 0, 0, 0, 0, 0, 1, 2]),
                Scan(0, 63, 0x00, colours, [1, 2, 3])
            ),
            ["Adobe transforms 1 and 0"] = Colour([1, 2, 3], Adobe(1), Adobe(0), Scan(0, 63, 0x00, colours, [1, 2, 3])),
            ["Adobe transform 0 after the scan"] = Colour([1, 2, 3], Scan(0, 63, 0x00, colours, [1, 2, 3]), Adobe(0)),
            ["JFIF and Adobe transform 0"] = Colour([1, 2, 3], jfif, Adobe(0), Scan(0, 63, 0x00, colours, [1, 2, 3])),
            ["JFIF and ids R, G, B"] = Colour(rgb, jfif, Scan(0, 63, 0x00, colours, rgb)),
            ["segments, bytes between markers and a tail"] =
            [
                .. Gray(
                    8,
                    Segment(0xE1, [.. exif, .. TiffWithOrientation(6)]),
                    Segment(0xE1, [.. exif, .. TiffWithOrientation(3)]),
                    Segment(0xFE, [.. "words"u8]),
                    [1, 2, 3],
                    whole
                ),
                .. "0123456789"u8,
            ],
        };
    }

    // A gray picture with a changed profile in one segment.
    private static byte[] ProfiledGray(Action<byte[]> change)
    {
        byte[] profile = Profile();
        change(profile);
        return Gray(8, Segment(0xE2, [.. "ICC_PROFILE\0"u8, 1, 1, .. profile]), Scan(0, 63, 0x00, Bits("01 1 000")));
    }

    private static byte[] Join(params byte[][] parts) => [0xFF, 0xD8, .. parts.SelectMany(part => part), 0xFF, 0xD9];

    private static byte[] Gray(int width, params byte[][] parts) => Picture(0xC0, width, [1], parts);

    private static byte[] Progressive(int width, params byte[][] parts) => Picture(0xC2, width, [1], parts);

    private static byte[] Colour(byte[] ids, params byte[][] parts) => Picture(0xC0, 8, ids, parts);

    private static byte[] Picture(byte frame, int width, byte[] ids, byte[][] parts) =>
        Join([Segment(0xDB, [0, .. Enumerable.Repeat((byte)8, 64)]), Frame(frame, width, 8, ids), Tables, .. parts]);

    private static byte[] Segment(byte marker, byte[] payload) =>
        [0xFF, marker, (byte)((payload.Length + 2) >> 8), (byte)(payload.Length + 2), .. payload];

    private static byte[] Frame(byte marker, int width, int height, byte[] ids, byte firstFactors = 0x11) =>
        Segment(
            marker,
            [
                8,
                (byte)(height >> 8),
                (byte)height,
                (byte)(width >> 8),
                (byte)width,
                (byte)ids.Length,
                .. ids.SelectMany((id, i) => new byte[] { id, i == 0 ? firstFactors : (byte)0x11, 0 }),
            ]
        );

    // A code of symbols that all have the same length.
    private static byte[] Table(byte slot, int length, byte[] symbols)
    {
        var counts = new byte[16];
        counts[length - 1] = (byte)symbols.Length;
        return [slot, .. counts, .. symbols];
    }

    private static byte[] Scan(int ss, int se, int approximation, byte[] data, byte[]? ids = null)
    {
        byte[] components = ids ?? [1];
        return
        [
            .. Segment(
                0xDA,
                [
                    (byte)components.Length,
                    .. components.SelectMany(id => new byte[] { id, 0 }),
                    (byte)ss,
                    (byte)se,
                    (byte)approximation,
                ]
            ),
            .. data,
        ];
    }

    // The bits as bytes, the last one filled with the padding, all ones when it is not given.
    private static byte[] Bits(string bits, string? padding = null)
    {
        string all = bits.Replace(" ", "", StringComparison.Ordinal);
        int missing = -all.Length & 7;
        all += padding ?? new string('1', missing);
        Assert.Equal(0, all.Length & 7);
        return
        [
            .. Enumerable
                .Range(0, all.Length / 8)
                .Select(i => Convert.ToByte(all.Substring(i * 8, 8), 2))
                .SelectMany(value => value == 0xFF ? new byte[] { 0xFF, 0 } : [value]),
        ];
    }

    private static byte[] RandomBytes(int count)
    {
        var bytes = new byte[count];
        new Random(1).NextBytes(bytes);
        return bytes;
    }

    private static byte[] Adobe(byte transform) => Segment(0xEE, [.. "Adobe"u8, 0, 100, 0, 0, 0, 0, transform]);

    // A big-endian TIFF whose directory holds the orientation alone.
    private static byte[] TiffWithOrientation(byte orientation) =>
        [(byte)'M', (byte)'M', 0, 42, 0, 0, 0, 8, 0, 1, 0x01, 0x12, 0, 3, 0, 0, 0, 1, 0, orientation, 0, 0, 0, 0, 0, 0];

    // A gray profile of one tag of four bytes, the least that passes for one.
    private static byte[] Profile()
    {
        var profile = new byte[148];
        profile[3] = 148;
        "GRAY"u8.CopyTo(profile.AsSpan(16));
        "acsp"u8.CopyTo(profile.AsSpan(36));
        profile[131] = 1;
        "wtpt"u8.CopyTo(profile.AsSpan(132));
        profile[139] = 144;
        profile[143] = 4;
        return profile;
    }
}

// The bytes a whole recompression holds at its peak are within the least MaxDecompressedBytes it passes under, which is
// not far above them.
[Trait("Category", "Corpus")]
[Trait("Category", "EncodeMemory")]
[Collection(JxlMemoryGroup.Name)]
public sealed class JxlJpegMemoryTests
{
    private const int Side = 2048;
    private const long Pixels = Side * Side;

    // The bytes per pixel are the least limit in whole ones: the coefficients take 6 as read and 12 as groups in a 4:4:4
    // picture and half of that in a 4:2:0 one, and their tokens up to 24 more.
    [Theory]
    [InlineData(false, ChromaSubsampling.Y444, 90, 18)]
    [InlineData(true, ChromaSubsampling.Y420, 90, 16)]
    [InlineData(true, ChromaSubsampling.Y444, 90, 25)]
    [InlineData(true, ChromaSubsampling.Y444, 100, 43)]
    public void A_recompression_holds_no_more_than_its_limit(
        bool photograph,
        ChromaSubsampling subsampling,
        int quality,
        long bytesPerPixel
    )
    {
        long groups = Pixels * (subsampling == ChromaSubsampling.Y444 ? 12 : 6);
        AssertHoldsNoMore(Jpeg(photograph, subsampling, quality), groups, bytesPerPixel);
    }

    // Its tokens are more than the limit counts for them, which only the coefficients let go of as they turn into tokens
    // make up for.
    [Fact]
    public void A_JPEG_made_against_the_coefficient_order_holds_no_more_than_its_limit() =>
        AssertHoldsNoMore(AgainstTheOrder(), Pixels * 12, 19);

    // The least limit in whole bytes per pixel that takes file, and that the recompression holds from groups to it.
    private static void AssertHoldsNoMore(byte[] file, long groups, long bytesPerPixel)
    {
        using IByteSource source = ByteSource.FromMemory(file);
        using var output = new MemoryStream(file.Length);
        var limits = new DecodeLimits { MaxDecompressedBytes = Pixels * bytesPerPixel };

        long peak = LiveBytesMeter.PeakOf(
            limits.MaxDecompressedBytes,
            () =>
            {
                output.SetLength(0);
                Assert.True(JxlEncodeFiles.Codec.TryRecompressJpeg(source, output, null, limits, CancellationToken.None));
            }
        );

        TestContext.Current.SendDiagnosticMessage($"{(double)peak / Pixels:F1} bytes per pixel of {bytesPerPixel}");
        Assert.InRange(peak, groups, limits.MaxDecompressedBytes);
        limits = new DecodeLimits { MaxDecompressedBytes = Pixels * (bytesPerPixel - 1) };
        Assert.Throws<ImageLimitExceededException>(() =>
            JxlEncodeFiles.Codec.TryRecompressJpeg(source, output, null, limits, CancellationToken.None)
        );
    }

    // A few full blocks and many empty ones of each group of 32 by 32 put the first coefficient last in the order, and the
    // rest of its blocks hold that one alone: 64 tokens each, where the JPEG's own order takes 2.
    private static byte[] AgainstTheOrder()
    {
        const int Full = 40;
        const int FirstOfOne = 560;
        byte[] flat = Jpeg(photograph: false, ChromaSubsampling.Y444, 90);
        Assert.True(JxlJpegRecompressor.TryRead(flat, DecodeLimits.Default, out JxlJpegData? data, out _, default));
        var random = new Random(5);
        foreach (JxlJpegComponent component in data!.Components)
        {
            for (int y = 0; y < component.HeightInBlocks; y++)
            {
                for (int x = 0; x < component.WidthInBlocks; x++)
                {
                    var block = component.Coefficients.AsSpan(((y * component.WidthInBlocks) + x) * 64, 64);
                    int place = ((y % 32) * 32) + (x % 32);
                    short one = (short)(random.Next(2) == 0 ? 1 : -1);
                    if (y < 32 && x < 32 && place < Full)
                    {
                        block[2..].Fill(one);
                    }
                    else if (place >= FirstOfOne)
                    {
                        block[1] = one;
                    }
                }
            }
        }

        var (bytes, length) = JxlJpegWriter.Write(data, new JxlDecodeBudget(DecodeLimits.Default), CancellationToken.None);
        return bytes[..length];
    }

    private static byte[] Jpeg(bool photograph, ChromaSubsampling subsampling, int quality)
    {
        using PixelBuffer picture = photograph
            ? JxlEncodeCorpus.Mosaic(Side)
            : PixelBuffer.Allocate(Side, Side, PixelFormat.Rgb8);
        using var output = new MemoryStream();
        new JpegCodec().Encode(
            [new EncodeFrame(picture)],
            output,
            new JpegEncoderOptions { Quality = quality, Subsampling = subsampling },
            CancellationToken.None
        );
        return output.ToArray();
    }
}
