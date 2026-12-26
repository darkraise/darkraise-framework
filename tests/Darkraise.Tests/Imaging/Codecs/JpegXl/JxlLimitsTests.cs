using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Codecs.JpegXl;
using Darkraise.Imaging.Codecs.JpegXl.Bitstream;
using Darkraise.Imaging.Codecs.JpegXl.Color;
using Darkraise.Imaging.Codecs.JpegXl.Container;
using Darkraise.Imaging.Codecs.JpegXl.Encoding.Bitstream;
using Darkraise.Imaging.Codecs.JpegXl.Frames;
using Darkraise.Imaging.Codecs.JpegXl.Modular;
using Darkraise.Imaging.Codecs.JpegXl.VarDct;
using Darkraise.Imaging.Testing;
using Darkraise.IO;
using Xunit;

namespace Darkraise.Imaging.Tests.Codecs.JpegXl;

// A7 and D10: each cap refuses an input one past it with ImageLimitExceededException. Each row finds the smallest value
// of the cap at which a commit case still goes through every entry (DecodeFrames, DecodeExtraChannels, DecodePreview and,
// for a jbrd file, TryReconstructJpeg), then runs them with one less. The size caps are checked on the image, the preview
// and every frame's upsampled padded size while the file is read, so they refuse before any float plane is requested
// (seen through AllocationHook, which CodecBuffers and the decode budget report to); the decompressed-bytes cap refuses
// before any one request exceeds it.
public sealed class JxlLimitsTests
{
    public static TheoryData<string, string> Caps() =>
        new()
        {
            { nameof(DecodeLimits.MaxWidth), "synth-mc-rgb8" },
            { nameof(DecodeLimits.MaxHeight), "synth-mc-rgb8" },
            { nameof(DecodeLimits.MaxPixels), "synth-mc-rgb8" },
            { nameof(DecodeLimits.MaxWidth), "synth-upsampling-8" },
            { nameof(DecodeLimits.MaxPixels), "synth-upsampling-8" },
            { nameof(DecodeLimits.MaxHeight), "synth-crop-empty-canvas" },
            { nameof(DecodeLimits.MaxFrames), "synth-crop-empty-canvas" },
            { nameof(DecodeLimits.MaxFrames), "synth-lf-frame-2" },
            { nameof(DecodeLimits.MaxItems), "synth-jxlp" },
            { nameof(DecodeLimits.MaxMetadataBytes), "synth-brob" },
            { nameof(DecodeLimits.MaxMetadataBytes), "jbrd-icc" },
            { nameof(DecodeLimits.MaxMetadataBytes), "jbrd-exif" },
            { nameof(DecodeLimits.MaxDecompressedBytes), "synth-vardct-groups" },
            { nameof(DecodeLimits.MaxDecompressedBytes), "synth-mod-palette" },
            { nameof(DecodeLimits.MaxDecompressedBytes), "synth-crop-empty-canvas" },
            { nameof(DecodeLimits.MaxDecompressedBytes), "synth-lf-frame-2" },
            { nameof(DecodeLimits.MaxDecompressedBytes), "jbrd-progressive" },
        };

    [Theory]
    [MemberData(nameof(Caps))]
    public void One_past_each_cap_is_refused(string cap, string caseId)
    {
        byte[] file = File(caseId);
        long smallest = SmallestDecoding(file, cap);
        var (error, largest) = Decode(file, With(cap, smallest - 1));
        Assert.True(
            error is ImageLimitExceededException,
            $"{cap} {smallest - 1}: {error?.GetType().Name ?? "decoded"}: {error?.Message}"
        );
        if (cap is nameof(DecodeLimits.MaxWidth) or nameof(DecodeLimits.MaxHeight) or nameof(DecodeLimits.MaxPixels))
        {
            ImageInfo info = new JpegXlCodec().Identify(
                ByteSource.FromMemory(file),
                DecodeLimits.Default,
                CancellationToken.None
            );
            long plane = 4L * info.Width * info.Height;
            Assert.True(largest < plane, $"a {largest}-byte request before the refusal; one float plane is {plane} bytes");
        }
        if (cap == nameof(DecodeLimits.MaxDecompressedBytes))
            Assert.True(largest <= smallest - 1, $"{cap}: a {largest}-byte request under a cap of {smallest - 1}");
    }

    // A preview, or a frame cropped past the canvas, larger than the image decides the size caps: the smallest cap the
    // file goes through is the preview's or the frame's, past the image's own, and one less is refused.
    [Theory]
    [InlineData(nameof(DecodeLimits.MaxWidth), "synth-preview-large")]
    [InlineData(nameof(DecodeLimits.MaxHeight), "synth-preview-large")]
    [InlineData(nameof(DecodeLimits.MaxPixels), "synth-preview-large")]
    [InlineData(nameof(DecodeLimits.MaxWidth), "synth-crop-over-canvas")]
    [InlineData(nameof(DecodeLimits.MaxHeight), "synth-crop-over-canvas")]
    [InlineData(nameof(DecodeLimits.MaxPixels), "synth-crop-over-canvas")]
    public void A_preview_or_crop_larger_than_the_image_decides_the_size_caps(string cap, string caseId)
    {
        byte[] file = File(caseId);
        ImageInfo info = new JpegXlCodec().Identify(ByteSource.FromMemory(file), DecodeLimits.Default, CancellationToken.None);
        long image = cap switch
        {
            nameof(DecodeLimits.MaxWidth) => info.Width,
            nameof(DecodeLimits.MaxHeight) => info.Height,
            _ => (long)info.Width * info.Height,
        };
        long smallest = SmallestDecoding(file, cap);
        Assert.True(smallest > image, $"{cap}: {smallest} decodes, the image's own {image}");
        Assert.IsType<ImageLimitExceededException>(Decode(file, With(cap, smallest - 1)).Error);
    }

    // D10: the work libjxl bounds by the frame's area is refused one past its bound with ImageLimitExceededException.
    // No encoder reaches these bounds, so each runs on a hand-built section: an MA tree of three nodes, admitted where
    // the bound is two (DecodeTree allows the bound plus one) and refused where it is one.
    [Fact]
    public void An_MA_tree_one_node_past_its_bound_is_refused()
    {
        byte[] tree = JxlHandBuilt.MaTree(1, 0, 0);
        Read(2);
        Assert.Throws<ImageLimitExceededException>(() => Read(1));

        void Read(long bound) =>
            JxlMaTree.Read(new JxlBitReader(tree), bound, new JxlDecodeBudget(DecodeLimits.Default), CancellationToken.None);
    }

    // One spline of three control points, four points in all: a frame admits half its pixels, so eight but not seven.
    [Fact]
    public void Spline_control_points_one_past_half_the_frame_are_refused()
    {
        byte[] section = JxlHandBuilt.Splines(numSplinesMinusOne: 0, controlPoints: 3, deltaToken: 2);
        Read(8);
        Assert.Throws<ImageLimitExceededException>(() => Read(7));

        void Read(long pixels) =>
            JxlSplines.Read(new JxlBitReader(section), pixels, new JxlDecodeBudget(DecodeLimits.Default), CancellationToken.None);
    }

    // One spline from (0, 0) to (16, 16), every colour and sigma coefficient 1,000: a Manhattan distance of 32, a colour
    // sum of 32,000 (15 bits) and 32 weights of 1,000, so an estimated area of 32 x 1,000^2 x 15 x 32 = 15,360,000,000,
    // the bound (1,024 a pixel plus 2^32) of an image of 10,805,696 pixels and one past that of 10,805,695.
    [Fact]
    public void Splines_one_past_the_estimated_area_bound_are_refused()
    {
        byte[] section = JxlHandBuilt.Splines(numSplinesMinusOne: 0, controlPoints: 1, deltaToken: 2 * 16, dctToken: 2 * 1000);
        Prepare(168_839, 64);
        Assert.Throws<ImageLimitExceededException>(() => Prepare(2_161_139, 5));

        void Prepare(long xsize, long ysize)
        {
            var budget = new JxlDecodeBudget(DecodeLimits.Default);
            JxlSplines
                .Read(new JxlBitReader(section), 1 << 20, budget, CancellationToken.None)
                .Prepare(xsize, ysize, 0f, 0f, budget, CancellationToken.None);
        }
    }

    // The spline segments are charged for every frame row they reach, beside the row table's 8 bytes a row: one spline
    // from (0, 0) to (16, 16) whose sigma coefficients of 1,000 make its segments reach most rows of both frames, so what
    // it holds charged grows by more than the row table's share (without the segments' rows, by exactly
    // that share: the segment count does not depend on the frame).
    [Fact]
    public void Spline_segments_are_charged_for_every_row_they_reach()
    {
        byte[] section = JxlHandBuilt.Splines(numSplinesMinusOne: 0, controlPoints: 1, deltaToken: 2 * 16, dctToken: 2 * 1000);
        const long Rows = 1000;
        long segmentShare = Charged(100 + Rows) - Charged(100) - (8 * Rows);
        Assert.True(segmentShare >= 4 * Rows, $"the segments took {segmentShare} bytes for {Rows} more rows");
        Assert.Equal(0, segmentShare % 4);

        long Charged(long ysize)
        {
            var budget = Budget(long.MaxValue);
            JxlSplines
                .Read(new JxlBitReader(section), 1 << 20, budget, CancellationToken.None)
                .Prepare(200_000, ysize, 0f, 0f, budget, CancellationToken.None);
            return budget.Charged;
        }
    }

    // A channel decoded through a tree that splits on a reference property (16, so four reference properties a pixel)
    // holds 16 bytes a column for them, charged: the smallest budget that decodes a 256x2 channel through it is that of
    // a tree splitting on the row (property 2, no reference property) plus 256 x 16 bytes. The stream is a group
    // header naming the global tree, whose leaves' one-symbol codes take no bits.
    [Fact]
    public void Reference_properties_are_charged_while_a_channel_decodes()
    {
        const int Width = 256;
        Assert.Equal(16L * Width, Smallest(16) - Smallest(2));

        long Smallest(uint property)
        {
            long low = 0;
            long high = 1 << 24;
            while (low < high)
            {
                long middle = low + ((high - low) / 2);
                if (Decodes(property, middle))
                {
                    high = middle;
                }
                else
                {
                    low = middle + 1;
                }
            }

            return low;
        }

        bool Decodes(uint property, long bytes)
        {
            var tree = JxlMaTree.Read(
                new JxlBitReader(JxlHandBuilt.MaTreeSplittingOn(property, 1, 0, 0)),
                1 << 20,
                new JxlDecodeBudget(DecodeLimits.Default),
                CancellationToken.None
            );
            var writer = new JxlBitWriter();
            writer.WriteBool(true);
            writer.WriteBool(true);
            writer.WriteBits(0, 2);
            writer.ZeroPadToByte();
            var image = new JxlModularImage(Width, 2, 8);
            image.Channels.Add(JxlChannel.Placeholder(Width, 2, 0, 0));
            var budget = new JxlDecodeBudget(DecodeLimits.Default with { MaxDecompressedBytes = bytes });
            try
            {
                JxlModularDecoder.Decode(
                    new JxlBitReader(writer.Written.ToArray()),
                    image,
                    0,
                    Width,
                    Width,
                    tree,
                    budget,
                    CancellationToken.None
                );
                return true;
            }
            catch (ImageLimitExceededException)
            {
                return false;
            }
        }
    }

    // 1,025 reference patches: a frame admits 1,024 and a quarter of its pixels, so four pixels take them (the first
    // then names a slot nothing saved) and three refuse them.
    [Fact]
    public void Patch_references_one_past_the_frame_bound_are_refused()
    {
        byte[] section = JxlHandBuilt.Section(1025, 0, 0, 0, 0, 0, 0, 0, 0, 0);
        var error = Record.Exception(() => Read(2, 2));
        Assert.IsType<MalformedFileException>(error);
        Assert.Contains("unsaved reference frame", error.Message, StringComparison.Ordinal);
        Assert.Throws<ImageLimitExceededException>(() => Read(3, 1));

        void Read(long xsize, long ysize) =>
            JxlPatches.Read(
                new JxlBitReader(section),
                xsize,
                ysize,
                0,
                new JxlReferenceFrame?[4],
                new JxlDecodeBudget(DecodeLimits.Default),
                CancellationToken.None
            );
    }

    // The three entropy codes read outside a frame's groups charge their histograms: a TOC permutation and the
    // coefficient orders against MaxDecompressedBytes, the ICC stream against MaxMetadataBytes. Each is read once with
    // exactly what its histograms take, then refused one byte short.
    [Fact]
    public void A_TOC_permutation_charges_its_histograms()
    {
        var writer = new JxlBitWriter();
        writer.WriteBool(true);
        JxlHandBuilt.WriteEntropyHeader(writer, new uint[JxlPermutation.Contexts]);
        for (int i = 0; i < 8; i++)
            writer.WriteBits(0, 32);
        writer.ZeroPadToByte();
        byte[] toc = writer.Written.ToArray();
        long histograms = Histograms(JxlPermutation.Contexts);

        Assert.Equal([0, 1, 2, 3], JxlToc.Read(new JxlBitReader(toc), 4, Budget(histograms)).Ids);
        var error = Assert.Throws<ImageLimitExceededException>(() =>
            JxlToc.Read(new JxlBitReader(toc), 4, Budget(histograms - 1))
        );
        Assert.Contains("TOC permutation histograms", error.Message);
    }

    [Fact]
    public void Coefficient_orders_charge_their_histograms()
    {
        byte[] section = JxlHandBuilt.Section(new uint[JxlPermutation.Contexts]);
        long histograms = Histograms(JxlPermutation.Contexts);

        Decode(histograms);
        var error = Assert.Throws<ImageLimitExceededException>(() => Decode(histograms - 1));
        Assert.Contains("coefficient order histograms", error.Message);

        void Decode(long bytes) =>
            JxlCoeffOrder.Decode(new JxlBitReader(section), 1, 1, new int[JxlCoeffOrder.Size(1)], Budget(bytes));
    }

    [Fact]
    public void The_ICC_stream_charges_its_histograms_to_the_metadata_cap()
    {
        byte[] file = File("jbrd-icc");
        long smallest = 1;
        long high = DecodeLimits.Default.MaxMetadataBytes;
        while (smallest < high)
        {
            long middle = smallest + ((high - smallest) / 2);
            if (Reads(middle) is null)
                high = middle;
            else
                smallest = middle + 1;
        }

        Assert.Null(Reads(smallest));
        Assert.Contains("ICC stream's histograms", Reads(smallest - 1)?.Message);

        ImageLimitExceededException? Reads(long cap)
        {
            using IByteSource source = ByteSource.FromMemory(file);
            var limits = new JxlReadLimits(cap, DecodeLimits.Default.MaxItems);
            var codestream = JxlCodestream.Open(source, limits, CancellationToken.None);
            try
            {
                var header = JxlHeader.Read(codestream.Length, codestream.Fetch, limits, CancellationToken.None);
                Assert.NotNull(header.Icc);
                return null;
            }
            catch (ImageLimitExceededException error)
            {
                return error;
            }
        }
    }

    // Every frame decoded adds its planes at the file's bit depth to a total that is never given back, as APNG and WebP
    // charge theirs, so many frames of a small file are refused although each frame's live buffers fit. The animation's
    // first frame, shown and byte-aligned, is repeated until that total, not the live buffers, decides the smallest
    // cap: the file then decodes at exactly the sum of its frames and is refused one byte short.
    [Fact]
    public void The_frames_decoded_count_against_the_decompressed_cap_together()
    {
        byte[] original = File("synth-animation-loops");
        var frames = Scan(original).Scan.Frames;
        Assert.Equal(2, frames.Count);
        var repeated = new MemoryStream();
        repeated.Write(original, 0, (int)frames[0].Offset);
        for (int i = 0; i < 64; i++)
            repeated.Write(original, (int)frames[0].Offset, (int)(frames[0].End - frames[0].Offset));
        repeated.Write(original, (int)frames[1].Offset, (int)(frames[1].End - frames[1].Offset));
        byte[] file = repeated.ToArray();
        var (scan, codec) = Scan(file);
        Assert.Equal(65, scan.Frames.Count);
        long total = scan.Frames.Sum(frame => JxlFrameDecoder.DecodedBytes(frame, codec));

        Assert.Equal(total, SmallestDecoding(file, nameof(DecodeLimits.MaxDecompressedBytes)));
        var (error, _) = Decode(file, With(nameof(DecodeLimits.MaxDecompressedBytes), total - 1));
        Assert.IsType<ImageLimitExceededException>(error);
        Assert.Contains($"needs {total} bytes for its first 65 frames", error.Message);
        using var sink = new BufferSink();
        var request = new DecodeRequest { Frame = 64, Limits = With(nameof(DecodeLimits.MaxDecompressedBytes), total - 1) };
        Assert.Throws<ImageLimitExceededException>(() =>
            new JpegXlCodec().Decode(ByteSource.FromMemory(file), request, sink, CancellationToken.None)
        );
    }

    // Each frame is charged for the planes it decodes, counted from them: those returned (colour, one for gray, and
    // every extra channel), a blended frame at the image's size. An LF frame keeps colour planes alone, three even for
    // gray, and is charged at their size as a frame of every channel. Two bytes for each sample it works on, blocks of
    // eight included and three colour planes for a gray VarDCT frame, are charged where they come to more.
    [Theory]
    [InlineData("synth-mc-gray8")]
    [InlineData("synth-mc-rgb16")]
    [InlineData("synth-float32")]
    [InlineData("synth-depth-thermal")]
    [InlineData("synth-vardct-gray")]
    [InlineData("synth-vardct-gray-alpha-plain")]
    [InlineData("synth-upsampling-8")]
    [InlineData("synth-lf-frame-2")]
    [InlineData("synth-lf-frame-gray")]
    [InlineData("synth-crop-empty-canvas")]
    public void A_frame_is_charged_for_the_planes_it_decodes(string caseId)
    {
        DecodeLimits limits = DecodeLimits.Default;
        var readLimits = new JxlReadLimits(limits.MaxMetadataBytes, limits.MaxItems);
        using IByteSource source = ByteSource.FromMemory(File(caseId));
        var codestream = JxlCodestream.Open(source, readLimits, CancellationToken.None);
        var header = JxlHeader.Read(codestream.Length, codestream.Fetch, readLimits, CancellationToken.None);
        var codec = header.Codec;
        var image = codec.Image;
        var scan = JxlFrameScan.Read(codestream, header, limits, CancellationToken.None);
        var budget = new JxlDecodeBudget(limits);
        var state = new JxlDecoderState();
        if (scan.Preview is { } preview)
            state.Index = state.Index.Next(preview.Header);
        long colorBytes = (image.BitDepth.BitsPerSample + 7) / 8;
        long extraBytes = image.ExtraChannels.Sum(extra => (long)(extra.BitDepth.BitsPerSample + 7) / 8);

        foreach (var frame in scan.Frames)
        {
            var decoded = JxlFrameDecoder.Decode(codestream, frame, header.Codec, budget, state, CancellationToken.None);
            long expected;
            long samples;
            if (decoded is not null)
            {
                Assert.Equal(image.ExtraChannels.Count, decoded.Extra.Length);
                samples = (long)decoded.Width * decoded.Height;
                expected = (long)decoded.Width * decoded.Height * ((decoded.Color.Length * colorBytes) + extraBytes);
            }
            else
            {
                Assert.True(frame.Header.DcLevel > 0, "a frame not returned that is no LF frame");
                float[][] planes = state.DcFrames[frame.Header.DcLevel - 1]!;
                long colors = image.ColorEncoding.ColorSpace == JxlColorSpace.Gray ? 1 : 3;
                samples = planes[0].Length;
                expected = samples * ((colors * colorBytes) + extraBytes);
            }

            Assert.InRange(frame.Header.Passes.NumPasses, 1, 3);
            bool gray = image.ColorEncoding.ColorSpace == JxlColorSpace.Gray && frame.Header.Encoding == JxlFrameEncoding.Modular;
            samples = Math.Max(samples, frame.Dimensions.XSizePadded * frame.Dimensions.YSizePadded);
            expected = Math.Max(expected, 2 * samples * ((gray ? 1 : 3) + image.ExtraChannels.Count));
            Assert.Equal(expected, JxlFrameDecoder.DecodedBytes(frame, codec));
        }
    }

    // Three passes are free; each one more is charged a byte a sample, since it may code every coefficient again.
    [Fact]
    public void Passes_past_the_third_are_charged()
    {
        var (scan, codec) = Scan(File("synth-vardct-groups"));
        var frame = scan.Frames[0];
        long samples = 3 * frame.Dimensions.XSizePadded * frame.Dimensions.YSizePadded;
        Assert.Equal(2 * samples, Bytes(3));
        Assert.Equal(3 * samples, Bytes(4));
        Assert.Equal(10 * samples, Bytes(11));

        long Bytes(int passes) =>
            JxlFrameDecoder.DecodedBytes(
                frame with
                {
                    Header = frame.Header with { Passes = frame.Header.Passes with { NumPasses = passes } },
                },
                codec
            );
    }

    // One patch of 8x8 drawn at (0, 0) again and again: 24 columns by 8 rows of three planes a copy, never given back.
    [Fact]
    public void Patches_over_the_work_cap_are_refused_before_they_are_applied()
    {
        const int Copies = 100;
        const long Work = Copies * (8 + 16) * 8;
        byte[] section = JxlHandBuilt.Section(1, 0, 7, 0, 0, 0, 0, Copies - 1, 0, 0);
        Assert.Equal(Work, Read(Work));
        var error = Assert.Throws<ImageLimitExceededException>(() => Read(Work - 1));
        Assert.Contains("patches take the decode's work", error.Message);

        long Read(long bytes)
        {
            var references = new JxlReferenceFrame?[4];
            references[0] = new JxlReferenceFrame(8, 8, [new float[64], new float[64], new float[64]], [], true);
            var budget = Budget(bytes);
            JxlPatches.Read(new JxlBitReader(section), 64, 64, 0, references, budget, CancellationToken.None);
            return budget.Work;
        }
    }

    // One spline from (0, 0) to (16, 16) whose sigma coefficients of 400 make most segments cover the whole frame.
    [Fact]
    public void Splines_over_the_work_cap_are_refused_before_they_are_drawn()
    {
        byte[] section = JxlHandBuilt.Splines(numSplinesMinusOne: 0, controlPoints: 1, deltaToken: 2 * 16, dctToken: 2 * 400);
        long work = Prepare(200, long.MaxValue);
        Assert.True(work > 10L * 200 * 216, $"{work} bytes for a segment or more over every pixel");
        Assert.Equal(work, Prepare(200, work));
        var error = Assert.Throws<ImageLimitExceededException>(() => Prepare(200, work - 1));
        Assert.Contains("splines take the decode's work", error.Message);
        Assert.True(Prepare(400, long.MaxValue) > work * 3 / 2, "a wider frame costs more");

        long Prepare(long width, long bytes)
        {
            var budget = Budget(bytes);
            JxlSplines
                .Read(new JxlBitReader(section), 1 << 20, budget, CancellationToken.None)
                .Prepare(width, 200, 0f, 0f, budget, CancellationToken.None);
            return budget.Work;
        }
    }

    // A chain of splits every pixel passes: 16 a sample are free, and a quarter of the rest is charged after each row, so
    // a tree far over the cap ends the decode within a row of it.
    [Fact]
    public void A_deep_tree_over_the_work_cap_is_refused()
    {
        const int Side = 64;
        const long Row = (40 - 16) * Side / 4;
        Assert.Equal(0, Decode(16, long.MaxValue));
        Assert.Equal(Row * Side, Decode(40, long.MaxValue));
        var error = Assert.Throws<ImageLimitExceededException>(() => Decode(1000, 100_000));
        Assert.Contains("tree steps take the decode's work", error.Message);

        static long Decode(int splits, long bytes)
        {
            var budget = Budget(bytes);
            DecodeStream(Chain(splits), [(Side, Side)], budget);
            return budget.Work;
        }
    }

    // The filter visits the whole tree for each channel of each stream: a chain of 40 splits is 81 nodes, and a channel of
    // one pixel has one of them free.
    [Fact]
    public void Tree_nodes_filtered_for_a_small_channel_are_charged()
    {
        var budget = Budget(long.MaxValue);
        DecodeStream(Chain(40), [(1, 1), (1, 1)], budget);
        Assert.Equal(2 * ((4 * (81 - 1)) + ((40 - 16) / 4)), budget.Work);
    }

    // Four transforms are free, each one more is charged the samples it writes; a delta palette with the weighted
    // predictor is charged four times its samples wherever it stands.
    [Fact]
    public void Repeated_transforms_over_the_work_cap_are_refused()
    {
        const int Side = 32;
        (int, int)[] channels = [(Side, Side), (Side, Side), (Side, Side)];
        Assert.Equal(0, Decode(4, false, long.MaxValue));
        Assert.Equal(2L * 3 * Side * Side, Decode(6, false, long.MaxValue));
        Assert.Equal(4L * Side * Side, Decode(1, true, long.MaxValue));
        var error = Assert.Throws<ImageLimitExceededException>(() => Decode(17, false, (3L * 4 * 3 * Side * Side) + 1));
        Assert.Contains("transforms take the decode's work", error.Message);

        long Decode(int count, bool weightedPalette, long bytes)
        {
            var budget = Budget(bytes);
            DecodeStream(Chain(0), channels, budget, count, weightedPalette);
            return budget.Work;
        }
    }

    [Fact]
    public void Tree_nodes_are_charged_at_their_size() =>
        Assert.Equal(System.Runtime.CompilerServices.Unsafe.SizeOf<JxlTreeNode>(), JxlMaTree.NodeBytes);

    // A tree whose splits every pixel passes (its column is over -1), each with one leaf beside it.
    private static JxlMaTree Chain(int splits)
    {
        var nodes = new List<JxlTreeNode>();
        for (int i = 0; i < splits; i++)
        {
            nodes.Add(new JxlTreeNode(3, -1, nodes.Count + 2, nodes.Count + 1, JxlPredictor.Zero, 0, 1));
            nodes.Add(new JxlTreeNode(-1, 0, i, 0, JxlPredictor.Zero, 0, 1));
        }

        nodes.Add(new JxlTreeNode(-1, 0, splits, 0, JxlPredictor.Zero, 0, 1));
        var code = JxlEntropyCode.Read(
            new JxlBitReader(JxlHandBuilt.Section(new uint[splits + 1])),
            splits + 1,
            long.MaxValue,
            charge: _ => { }
        );
        return new JxlMaTree([.. nodes], code, 0);
    }

    // A stream of channels all zero, through the global tree given: RCTs of the first three channels, or delta palettes of
    // the first with the weighted predictor.
    private static void DecodeStream(
        JxlMaTree tree,
        (int Width, int Height)[] channels,
        JxlDecodeBudget budget,
        int transforms = 0,
        bool weightedPalette = false
    )
    {
        var writer = new JxlBitWriter();
        writer.WriteBool(true);
        writer.WriteBool(true);
        if (transforms < 2)
        {
            writer.WriteBits((uint)transforms, 2);
        }
        else
        {
            writer.WriteBits(transforms < 18 ? 2u : 3, 2);
            writer.WriteBits((uint)(transforms - (transforms < 18 ? 2 : 18)), transforms < 18 ? 4 : 8);
        }

        for (int i = 0; i < transforms; i++)
        {
            writer.WriteBits(weightedPalette ? 1u : 0, 2);
            writer.WriteBits(0, 5);
            writer.WriteBits(0, 2);
            if (weightedPalette)
            {
                writer.WriteBits(0, 2);
                writer.WriteBits(1, 8);
                writer.WriteBits(1, 2);
                writer.WriteBits(0, 8);
                writer.WriteBits((uint)JxlPredictor.Weighted, 4);
            }
        }

        writer.ZeroPadToByte();
        var image = new JxlModularImage(channels[0].Width, channels[0].Height, 8);
        foreach (var (width, height) in channels)
            image.Channels.Add(JxlChannel.Placeholder(width, height, 0, 0));
        JxlModularDecoder.Decode(
            new JxlBitReader(writer.Written.ToArray()),
            image,
            0,
            1 << 10,
            1 << 10,
            tree,
            budget,
            CancellationToken.None
        );
    }

    private static (JxlFrameScan Scan, JxlCodecMetadata Codec) Scan(byte[] file)
    {
        var limits = DecodeLimits.Default;
        var readLimits = new JxlReadLimits(limits.MaxMetadataBytes, limits.MaxItems);
        using IByteSource source = ByteSource.FromMemory(file);
        var codestream = JxlCodestream.Open(source, readLimits, CancellationToken.None);
        var header = JxlHeader.Read(codestream.Length, codestream.Fetch, readLimits, CancellationToken.None);
        return (JxlFrameScan.Read(codestream, header, limits, CancellationToken.None), header.Codec);
    }

    private static JxlDecodeBudget Budget(long bytes) => new(DecodeLimits.Default with { MaxDecompressedBytes = bytes });

    // What reading the hand-built section of that many contexts, each one value 0, charges.
    private static long Histograms(int contexts)
    {
        long bytes = 0;
        JxlEntropyCode.Read(
            new JxlBitReader(JxlHandBuilt.Section(new uint[contexts])),
            contexts,
            long.MaxValue,
            charge: charged => bytes += charged
        );
        return bytes;
    }

    // Identify and ReadInfo hold the file to the size, frame, box and metadata caps without decoding a group.
    [Theory]
    [InlineData(nameof(DecodeLimits.MaxWidth), "synth-upsampling-8")]
    [InlineData(nameof(DecodeLimits.MaxFrames), "synth-crop-empty-canvas")]
    [InlineData(nameof(DecodeLimits.MaxItems), "synth-jxlp")]
    [InlineData(nameof(DecodeLimits.MaxMetadataBytes), "synth-brob")]
    public void Identify_refuses_one_past_each_header_cap(string cap, string caseId)
    {
        byte[] file = File(caseId);
        long smallest = SmallestDecoding(file, cap);
        var codec = new JpegXlCodec();
        using IByteSource source = ByteSource.FromMemory(file);
        Assert.Throws<ImageLimitExceededException>(() => codec.Identify(source, With(cap, smallest - 1), CancellationToken.None));
        Assert.Throws<ImageLimitExceededException>(() => codec.ReadInfo(source, With(cap, smallest - 1), CancellationToken.None));
        codec.Identify(source, With(cap, smallest), CancellationToken.None);
    }

    // The ICC profile, EXIF and XMP a decode keeps count against MaxMetadataBytes together: synth-brob's Brotli-compressed
    // Exif and xml boxes each fit under a cap their sum does not, and the file goes through at the sum and not below it.
    [Fact]
    public void The_metadata_blocks_kept_count_against_the_cap_together()
    {
        byte[] file = File("synth-brob");
        var readLimits = new JxlReadLimits(DecodeLimits.Default.MaxMetadataBytes, DecodeLimits.Default.MaxItems);
        using IByteSource source = ByteSource.FromMemory(file);
        var codestream = JxlCodestream.Open(source, readLimits, CancellationToken.None);
        long icc = JxlHeader.Read(codestream.Length, codestream.Fetch, readLimits, CancellationToken.None).Icc?.Length ?? 0;
        long[] blocks =
        [
            .. codestream
                .Boxes.Where(box => box.Type == JxlBoxes.Brob)
                .Select(box => Inflated(file.AsSpan((int)box.PayloadOffset + 4, (int)box.PayloadSize - 4))),
        ];

        Assert.Equal(2, blocks.Length);
        Assert.Equal(icc + blocks.Sum(), SmallestDecoding(file, nameof(DecodeLimits.MaxMetadataBytes)));
        Assert.True(Math.Max(icc, blocks.Max()) < icc + blocks.Sum() - 1);

        static long Inflated(ReadOnlySpan<byte> compressed)
        {
            using var brotli = new System.IO.Compression.BrotliStream(
                new MemoryStream(compressed.ToArray()),
                System.IO.Compression.CompressionMode.Decompress
            );
            using var output = new MemoryStream();
            brotli.CopyTo(output);
            return output.Length;
        }
    }

    private static byte[] File(string id)
    {
        var (corpus, row) = JxlCorpus.Find(id);
        return corpus.Read(row, "input.jxl").Data!;
    }

    // The smallest value of the cap at which the file goes through every entry, by bisection from the default.
    private static long SmallestDecoding(byte[] file, string cap)
    {
        long high = Get(DecodeLimits.Default, cap);
        Assert.Null(Decode(file, With(cap, high)).Error);
        long low = 0;
        while (high - low > 1)
        {
            long middle = low + ((high - low) / 2);
            if (Decode(file, With(cap, middle)).Error is null)
                high = middle;
            else
                low = middle;
        }
        return high;
    }

    private static long Get(DecodeLimits limits, string cap) =>
        cap switch
        {
            nameof(DecodeLimits.MaxWidth) => limits.MaxWidth,
            nameof(DecodeLimits.MaxHeight) => limits.MaxHeight,
            nameof(DecodeLimits.MaxPixels) => limits.MaxPixels,
            nameof(DecodeLimits.MaxFrames) => limits.MaxFrames,
            nameof(DecodeLimits.MaxItems) => limits.MaxItems,
            nameof(DecodeLimits.MaxMetadataBytes) => limits.MaxMetadataBytes,
            _ => limits.MaxDecompressedBytes,
        };

    private static DecodeLimits With(string cap, long value) =>
        cap switch
        {
            nameof(DecodeLimits.MaxWidth) => DecodeLimits.Default with { MaxWidth = (int)value },
            nameof(DecodeLimits.MaxHeight) => DecodeLimits.Default with { MaxHeight = (int)value },
            nameof(DecodeLimits.MaxPixels) => DecodeLimits.Default with { MaxPixels = value },
            nameof(DecodeLimits.MaxFrames) => DecodeLimits.Default with { MaxFrames = (int)value },
            nameof(DecodeLimits.MaxItems) => DecodeLimits.Default with { MaxItems = (int)value },
            nameof(DecodeLimits.MaxMetadataBytes) => DecodeLimits.Default with { MaxMetadataBytes = value },
            _ => DecodeLimits.Default with { MaxDecompressedBytes = value },
        };

    // Every entry under the limits; the error it ended with and the largest single request.
    private static (Exception? Error, long Largest) Decode(byte[] file, DecodeLimits limits)
    {
        long largest = 0;
        AllocationHook.Requested = bytes => largest = Math.Max(largest, bytes);
        try
        {
            var codec = new JpegXlCodec();
            using IByteSource source = ByteSource.FromMemory(file);
            var request = new DecodeRequest { Limits = limits };
            codec.DecodeFrames(source, request, new Frames(), CancellationToken.None);
            foreach (var channel in codec.DecodeExtraChannels(source, request, CancellationToken.None))
                channel.Dispose();
            using (var sink = new BufferSink())
                codec.DecodePreview(source, sink, limits, CancellationToken.None);
            using var jpeg = new MemoryStream();
            codec.TryReconstructJpeg(source, jpeg, limits, CancellationToken.None);
            return (null, largest);
        }
        catch (Exception e) when (e is FileFormatException)
        {
            return (e, largest);
        }
        finally
        {
            AllocationHook.Requested = null;
        }
    }

    private sealed class Frames : IFrameSink
    {
        public IPixelSink? BeginFrame(int index, TimeSpan delay) => new BufferSink();
    }
}
