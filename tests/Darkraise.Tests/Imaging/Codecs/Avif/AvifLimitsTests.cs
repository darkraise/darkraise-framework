using System.Buffers.Binary;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Codecs.Avif;
using Darkraise.Imaging.Codecs.Avif.Av1;
using Darkraise.Imaging.Codecs.Avif.Av1.Bitstream;
using Darkraise.Imaging.Codecs.Avif.Av1.Decoding;
using Darkraise.Imaging.Pixels;
using Darkraise.Imaging.Testing;
using Darkraise.IO;
using Xunit;

namespace Darkraise.Imaging.Tests.Codecs.Avif;

// A5 and D10: each cap refuses an input one past it with ImageLimitExceededException. Each row finds the smallest value
// of the cap at which a commit case still decodes, then decodes with one less: the size caps are refused before a plane
// of the image is requested, and the decompressed-bytes cap before any one request exceeds it (a codec refunds the
// working memory it lets go, so the requests of a grid's tiles add up to more than the cap they each fit under).
public sealed class AvifLimitsTests
{
    public static TheoryData<string, string> Caps() =>
        new()
        {
            { nameof(DecodeLimits.MaxWidth), "gen-intra-d10" },
            { nameof(DecodeLimits.MaxHeight), "gen-intra-d10" },
            { nameof(DecodeLimits.MaxPixels), "gen-intra-d10" },
            { nameof(DecodeLimits.MaxWidth), "gen-superres-d10" },
            { nameof(DecodeLimits.MaxWidth), "gen-grid" },
            { nameof(DecodeLimits.MaxPixels), "gen-grid-overhang" },
            { nameof(DecodeLimits.MaxItems), "gen-grid-alpha" },
            { nameof(DecodeLimits.MaxAuxiliaryItems), "gen-alpha-d8" },
            { nameof(DecodeLimits.MaxItemBytes), "gen-intra-d10" },
            { nameof(DecodeLimits.MaxInputBytes), "gen-grid" },
            { nameof(DecodeLimits.MaxInputBytes), "gen-sequence-intra-alpha" },
            { nameof(DecodeLimits.MaxFrames), "gen-sequence-d12-444" },
            { nameof(DecodeLimits.MaxNestingDepth), "gen-iden" },
            { nameof(DecodeLimits.MaxDecompressedBytes), "gen-intra-d12" },
            { nameof(DecodeLimits.MaxDecompressedBytes), "gen-grid-alpha" },
            { nameof(DecodeLimits.MaxDecompressedBytes), "gen-sequence-intra-alpha" },
        };

    [Theory]
    [MemberData(nameof(Caps))]
    public void One_past_each_cap_is_refused(string cap, string caseId)
    {
        byte[] file = File(caseId);
        long planeBytes = PlaneBytes(file);
        long smallest = SmallestDecoding(file, cap, identify: true);
        var (error, largest) = Decode(file, With(cap, smallest - 1), identify: true);
        Assert.True(
            error is ImageLimitExceededException,
            $"{cap} {smallest - 1}: {error?.GetType().Name ?? "decoded"}: {error?.Message}"
        );
        if (cap is nameof(DecodeLimits.MaxWidth) or nameof(DecodeLimits.MaxHeight) or nameof(DecodeLimits.MaxPixels))
            Assert.True(largest < planeBytes, $"{cap}: a {largest}-byte request before the refusal");
        if (cap == nameof(DecodeLimits.MaxDecompressedBytes))
            Assert.True(largest <= smallest - 1, $"{cap}: a {largest}-byte request under a cap of {smallest - 1}");
    }

    // DecodeFrames refuses on its own, with no Identify before it to refuse first.
    public static TheoryData<string, string> SizeCaps() =>
        new()
        {
            { nameof(DecodeLimits.MaxWidth), "gen-intra-d10" },
            { nameof(DecodeLimits.MaxHeight), "gen-intra-d10" },
            { nameof(DecodeLimits.MaxPixels), "gen-intra-d10" },
            { nameof(DecodeLimits.MaxWidth), "gen-superres-d10" },
            { nameof(DecodeLimits.MaxWidth), "gen-grid" },
            { nameof(DecodeLimits.MaxPixels), "gen-grid-overhang" },
            { nameof(DecodeLimits.MaxHeight), "gen-sequence-d12-444" },
        };

    [Theory]
    [MemberData(nameof(SizeCaps))]
    public void Decoding_alone_refuses_one_past_each_size_cap(string cap, string caseId)
    {
        byte[] file = File(caseId);
        long smallestPlane = SmallestPlaneBytes(file);
        long smallest = SmallestDecoding(file, cap, identify: false);
        var (error, largest) = Decode(file, With(cap, smallest - 1), identify: false);
        Assert.True(
            error is ImageLimitExceededException,
            $"{cap} {smallest - 1}: {error?.GetType().Name ?? "decoded"}: {error?.Message}"
        );
        AssertNoPlaneRequested(smallestPlane, largest);
    }

    // The AV1 layer holds the coded size to the caps itself. With every ispe and tkhd of the file understating the
    // size by two pixels and the cap one below the coded size, the container passes the file and the coded size is
    // refused, before any plane is requested.
    public static TheoryData<string, string> UnderstatedSizes() =>
        new()
        {
            { nameof(DecodeLimits.MaxWidth), "gen-intra-d10" },
            { nameof(DecodeLimits.MaxHeight), "gen-intra-d10" },
            { nameof(DecodeLimits.MaxWidth), "gen-superres-d10" },
            { nameof(DecodeLimits.MaxWidth), "gen-sequence-d12-444" },
            { nameof(DecodeLimits.MaxHeight), "gen-sequence-d12-444" },
        };

    [Theory]
    [MemberData(nameof(UnderstatedSizes))]
    public void The_coded_size_is_held_to_each_cap_when_the_container_understates_it(string cap, string caseId)
    {
        byte[] file = File(caseId);
        long smallestPlane = SmallestPlaneBytes(file);
        bool width = cap == nameof(DecodeLimits.MaxWidth);
        // ispe holds the size as integers; tkhd as 16.16 fixed point after 76 payload bytes (84 in version 1).
        List<(int At, bool Fixed)> fields =
        [
            .. IsoEdit.FindAll(file, "ispe").Select(at => (at + (width ? 12 : 16), false)),
            .. IsoEdit.FindAll(file, "tkhd").Select(at => (at + (file[at + 8] == 1 ? 96 : 84) + (width ? 0 : 4), true)),
        ];
        Assert.NotEmpty(fields);
        uint coded = 0;
        foreach ((int at, bool tkhd) in fields)
        {
            uint value = BinaryPrimitives.ReadUInt32BigEndian(file.AsSpan(at));
            uint size = tkhd ? value >> 16 : value;
            Assert.True(coded == 0 || coded == size, $"{caseId}: sizes {coded} and {size}");
            coded = size;
            BinaryPrimitives.WriteUInt32BigEndian(file.AsSpan(at), tkhd ? (size - 2) << 16 : size - 2);
        }

        var (error, largest) = Decode(file, With(cap, coded - 1), identify: false);
        var refused = Assert.IsType<ImageLimitExceededException>(error);
        Assert.Contains($"{coded} pixels {(width ? "wide" : "tall")}", refused.Message, StringComparison.Ordinal);
        AssertNoPlaneRequested(smallestPlane, largest);
    }

    // Before a size refusal the only requests are reads of the file's own data (boxes, the coded payload), each smaller
    // than the smallest plane any coded item of the file could need: 16-bit samples, chroma at half the item's ispe.
    private static long SmallestPlaneBytes(byte[] file)
    {
        List<int> ispe = IsoEdit.FindAll(file, "ispe");
        Assert.NotEmpty(ispe);
        return ispe.Min(at =>
            2L
            * ((BinaryPrimitives.ReadUInt32BigEndian(file.AsSpan(at + 12)) + 1) / 2)
            * ((BinaryPrimitives.ReadUInt32BigEndian(file.AsSpan(at + 16)) + 1) / 2)
        );
    }

    private static void AssertNoPlaneRequested(long smallestPlane, long largest) =>
        Assert.True(
            largest < smallestPlane,
            $"a {largest}-byte request before the refusal; the smallest plane is {smallestPlane} bytes"
        );

    // The frame cap is checked before any walk of the samples: a track whose tables declare 2^32 - 1 samples, with no
    // stss to mark one as not a sync sample, is refused at once. A walk asking each sample whether it is a sync sample
    // would run until the token cancels it.
    [Fact]
    public void A_track_declaring_billions_of_samples_is_refused_before_any_walk()
    {
        byte[] file = Encode(2);
        Assert.Throws<InvalidOperationException>(() => IsoEdit.Find(file, $"{IsoEdit.SampleTable}/stss"));
        (int stco, _) = IsoEdit.Find(file, $"{IsoEdit.SampleTable}/stco");
        uint chunks = BinaryPrimitives.ReadUInt32BigEndian(file.AsSpan(stco + 12));
        (int stsz, _) = IsoEdit.Find(file, $"{IsoEdit.SampleTable}/stsz");
        uint sampleSize = BinaryPrimitives.ReadUInt32BigEndian(file.AsSpan(stsz + 12));
        if (sampleSize == 0)
            sampleSize = BinaryPrimitives.ReadUInt32BigEndian(file.AsSpan(stsz + 20));
        const uint count = uint.MaxValue;
        file = IsoEdit.ReplaceInSampleTable(file, "stts", Box("stts", 0, 1, count, 100));
        file = IsoEdit.ReplaceInSampleTable(file, "stsz", Box("stsz", 0, sampleSize, count));
        file = IsoEdit.ReplaceInSampleTable(file, "stsc", Box("stsc", 0, 1, 1, (uint)((count + (ulong)chunks - 1) / chunks), 1));

        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        using IByteSource source = ByteSource.FromMemory(file);
        var refused = Assert.Throws<ImageLimitExceededException>(() =>
            new AvifCodec().DecodeFrames(source, new DecodeRequest(), new NullFrames(), timeout.Token)
        );
        Assert.Contains($"{count} frames", refused.Message, StringComparison.Ordinal);
    }

    private static byte[] Box(string type, params uint[] fields)
    {
        byte[] box = new byte[8 + (4 * fields.Length)];
        BinaryPrimitives.WriteUInt32BigEndian(box, (uint)box.Length);
        System.Text.Encoding.ASCII.GetBytes(type).CopyTo(box, 4);
        for (int i = 0; i < fields.Length; i++)
            BinaryPrimitives.WriteUInt32BigEndian(box.AsSpan(8 + (4 * i)), fields[i]);
        return box;
    }

    // Av1Decoder.Limits holds the sequence header's maximum frame size to the size caps. A frame larger than that
    // maximum is refused by FrameHeaderReader, so the sequence check is the one a stream meets first; a superres frame
    // is held to its upscaled width, which is the maximum, not to its narrower coded width.
    public static TheoryData<string, string> StreamCaps() =>
        new()
        {
            { nameof(DecodeLimits.MaxWidth), "gen-intra-d10--item-1" },
            { nameof(DecodeLimits.MaxHeight), "gen-intra-d10--item-1" },
            { nameof(DecodeLimits.MaxPixels), "gen-intra-d10--item-1" },
            { nameof(DecodeLimits.MaxWidth), "gen-superres-d10--item-1" },
            { nameof(DecodeLimits.MaxPixels), "gen-superres-d10--item-1" },
            { nameof(DecodeLimits.MaxWidth), "gen-sequence-d12-444--track-1" },
        };

    [Theory]
    [MemberData(nameof(StreamCaps))]
    public void The_AV1_decoder_refuses_a_stream_one_past_each_size_cap(string cap, string id)
    {
        List<byte[]> units = StreamUnits(id);
        Av1Picture first = DecodeStream(units, null)[0].Picture;
        long at = cap switch
        {
            nameof(DecodeLimits.MaxWidth) => first.Y.Width,
            nameof(DecodeLimits.MaxHeight) => first.Y.Height,
            _ => (long)first.Y.Width * first.Y.Height,
        };

        Assert.NotEmpty(DecodeStream(units, With(cap, at)));
        Exception? error = Record.Exception(() => DecodeStream(units, With(cap, at - 1)));
        Assert.True(error is ImageLimitExceededException, $"{id} {cap} {at - 1}: {error?.GetType().Name ?? "decoded"}");
    }

    // Raised limits let the size through, but no array holds the superblock-aligned luma plane.
    [Fact]
    public void An_AV1_plane_that_no_array_holds_is_a_limit()
    {
        var sequence = new SequenceHeader();
        static FrameHeader Frame(int width, int height) =>
            new()
            {
                UpscaledWidth = width,
                FrameHeight = height,
                MiCols = (width + 3) / 4,
                MiRows = (height + 3) / 4,
            };

        Av1Decoder.CheckPlane(sequence, Frame(46_272, 46_336));
        Assert.Throws<ImageLimitExceededException>(() => Av1Decoder.CheckPlane(sequence, Frame(46_336, 46_345)));
        Assert.Throws<ImageLimitExceededException>(() => Av1Decoder.CheckPlane(sequence, Frame(50_000, 50_000)));
    }

    private static List<Av1DecodedFrame> DecodeStream(List<byte[]> units, DecodeLimits? limits)
    {
        var decoder = new Av1Decoder { Limits = limits };
        var shown = new List<Av1DecodedFrame>();
        foreach (byte[] unit in units)
            shown.AddRange(decoder.Decode(unit, 0, unit.Length, CancellationToken.None));
        return shown;
    }

    private static List<byte[]> StreamUnits(string id)
    {
        using var corpus = AvifCorpus.Load("av1-streams");
        var row = corpus.Cases.Single(c => c.GetProperty("id").GetString() == id);
        string name = row.GetProperty("file").GetString()!;
        byte[] stream = System.IO.File.ReadAllBytes(Path.Combine(corpus.Directory, name));
        Fetched(stream, "av1-streams");
        return name.EndsWith(".ivf", StringComparison.Ordinal) ? IvfFile.Units(stream) : [stream];
    }

    // The colour item's or colour track's ICC profile counts against MaxMetadataBytes: with no other metadata the file
    // decodes at a cap of the profile's length and is refused one below it, by the item reader for a still and by the
    // track reader, from the sample entry, for a sequence.
    [Theory]
    [InlineData(1, "ICC profile takes")]
    [InlineData(2, "box 'colr'")]
    public void An_ICC_profile_over_MaxMetadataBytes_is_refused(int frameCount, string site)
    {
        byte[] icc = [.. Enumerable.Range(0, 300).Select(i => (byte)((i * 37) + 11))];
        byte[] file = Encode(frameCount, new ImageMetadata(IccProfile: icc));
        const string cap = nameof(DecodeLimits.MaxMetadataBytes);
        Assert.Equal(icc.Length, SmallestDecoding(file, cap, identify: true));
        DecodeLimits under = With(cap, icc.Length - 1);
        using (IByteSource source = ByteSource.FromMemory(file))
        {
            var identified = Assert.Throws<ImageLimitExceededException>(() =>
                new AvifCodec().Identify(source, under, CancellationToken.None)
            );
            Assert.Contains(site, identified.Message, StringComparison.Ordinal);
        }

        var refused = Assert.IsType<ImageLimitExceededException>(Decode(file, under, identify: false).Error);
        Assert.Contains(site, refused.Message, StringComparison.Ordinal);
    }

    // Only the ICC profile the colour comes from is metadata: a still or a sequence whose colour is an nclx box decodes
    // under a MaxMetadataBytes of 0.
    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public void An_nclx_box_is_not_charged_as_metadata(int frameCount)
    {
        var (error, _) = Decode(Encode(frameCount), With(nameof(DecodeLimits.MaxMetadataBytes), 0), identify: true);
        Assert.True(error is null, $"{error?.GetType().Name}: {error?.Message}");
    }

    // The eight frame headers of one temporal unit are the most an item or sample may hold. The units go through one
    // decoder in order, since the sequence header is in the first.
    [Fact]
    public void A_ninth_frame_in_a_temporal_unit_is_refused()
    {
        using var corpus = AvifCorpus.Load("av1-streams");
        byte[] stream = System.IO.File.ReadAllBytes(Path.Combine(corpus.Directory, "cases", "compose-frame-cap.ivf"));
        Fetched(stream, "av1-streams");
        List<byte[]> units = IvfFile.Units(stream);
        int over = units.FindIndex(u => Headers(u) > Av1Decoder.MaxFramesPerUnit);
        Assert.True(over > 0, "no unit after the first holds more than eight frame headers");
        var decoder = new Av1Decoder();
        foreach (byte[] unit in units[..over])
            decoder.Decode(unit, 0, unit.Length, CancellationToken.None);
        Assert.Throws<ImageLimitExceededException>(() =>
            decoder.Decode(units[over], 0, units[over].Length, CancellationToken.None)
        );
    }

    private static int Headers(byte[] unit)
    {
        int count = 0;
        for (int at = 0; at < unit.Length; )
        {
            var obu = Darkraise.Imaging.Codecs.Avif.Av1.Bitstream.ObuReader.Read(unit, at);
            if (obu.Type is 3 or 6)
                count++;
            at = obu.End;
        }
        return count;
    }

    // The smallest value of the cap at which the file decodes, by bisection from the default.
    private static long SmallestDecoding(byte[] file, string cap, bool identify)
    {
        long high = cap switch
        {
            nameof(DecodeLimits.MaxWidth) => DecodeLimits.Default.MaxWidth,
            nameof(DecodeLimits.MaxHeight) => DecodeLimits.Default.MaxHeight,
            nameof(DecodeLimits.MaxPixels) => DecodeLimits.Default.MaxPixels,
            nameof(DecodeLimits.MaxItems) => DecodeLimits.Default.MaxItems,
            nameof(DecodeLimits.MaxAuxiliaryItems) => DecodeLimits.Default.MaxAuxiliaryItems,
            nameof(DecodeLimits.MaxItemBytes) => DecodeLimits.Default.MaxItemBytes,
            nameof(DecodeLimits.MaxInputBytes) => DecodeLimits.Default.MaxInputBytes,
            nameof(DecodeLimits.MaxFrames) => DecodeLimits.Default.MaxFrames,
            nameof(DecodeLimits.MaxNestingDepth) => DecodeLimits.Default.MaxNestingDepth,
            nameof(DecodeLimits.MaxMetadataBytes) => DecodeLimits.Default.MaxMetadataBytes,
            _ => DecodeLimits.Default.MaxDecompressedBytes,
        };
        Assert.Null(Decode(file, With(cap, high), identify).Error);
        long low = 0;
        while (high - low > 1)
        {
            long middle = low + ((high - low) / 2);
            if (Decode(file, With(cap, middle), identify).Error is null)
                high = middle;
            else
                low = middle;
        }
        return high;
    }

    private static DecodeLimits With(string cap, long value) =>
        cap switch
        {
            nameof(DecodeLimits.MaxWidth) => DecodeLimits.Default with { MaxWidth = (int)value },
            nameof(DecodeLimits.MaxHeight) => DecodeLimits.Default with { MaxHeight = (int)value },
            nameof(DecodeLimits.MaxPixels) => DecodeLimits.Default with { MaxPixels = value },
            nameof(DecodeLimits.MaxItems) => DecodeLimits.Default with { MaxItems = (int)value },
            nameof(DecodeLimits.MaxAuxiliaryItems) => DecodeLimits.Default with { MaxAuxiliaryItems = (int)value },
            nameof(DecodeLimits.MaxItemBytes) => DecodeLimits.Default with { MaxItemBytes = value },
            nameof(DecodeLimits.MaxInputBytes) => DecodeLimits.Default with { MaxInputBytes = value },
            nameof(DecodeLimits.MaxFrames) => DecodeLimits.Default with { MaxFrames = (int)value },
            nameof(DecodeLimits.MaxNestingDepth) => DecodeLimits.Default with { MaxNestingDepth = (int)value },
            nameof(DecodeLimits.MaxMetadataBytes) => DecodeLimits.Default with { MaxMetadataBytes = value },
            _ => DecodeLimits.Default with { MaxDecompressedBytes = value },
        };

    // Identify when asked, then every frame; the error either ended with and the largest single request.
    private static (Exception? Error, long Largest) Decode(byte[] file, DecodeLimits limits, bool identify)
    {
        long largest = 0;
        AllocationHook.Requested = bytes =>
        {
            largest = Math.Max(largest, bytes);
        };
        try
        {
            var codec = new AvifCodec();
            using IByteSource source = ByteSource.FromMemory(file);
            if (identify)
                codec.Identify(source, limits, CancellationToken.None);
            codec.DecodeFrames(source, new DecodeRequest { Limits = limits }, new NullFrames(), CancellationToken.None);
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

    // A case left as a Git LFS pointer (these corpora are the commit gate's) fails when DARKRAISE_CONFORMANCE_GATES
    // names the commit gate, as the CI jobs do, and is skipped otherwise, as in a filtered tools/test.sh run on a
    // checkout without LFS.
    private static void Fetched(byte[] file, string corpus)
    {
        if (!file.AsSpan().StartsWith("version https://git-lfs"u8))
            return;
        string missing = $"the {corpus} cases are not fetched from Git LFS";
        ConformanceGates gates = ConformanceGates.Parse(Environment.GetEnvironmentVariable("DARKRAISE_CONFORMANCE_GATES"));
        if (gates is ConformanceGates.Unknown unknown)
            Assert.Fail($"unknown gate {unknown.Name} in DARKRAISE_CONFORMANCE_GATES");
        if (gates is ConformanceGates.Only only && !only.Gates.Contains(AssetGate.Commit))
            Assert.Skip("gate commit not selected");
        if (gates is ConformanceGates.Only)
            Assert.Fail(missing);
        Assert.Skip(missing);
    }

    private static byte[] Encode(int frameCount, ImageMetadata? metadata = null)
    {
        using var encoded = new MemoryStream();
        using Darkraise.Imaging.Pixels.PixelBuffer image = Darkraise.Imaging.Pixels.PixelBuffer.Allocate(
            24,
            16,
            PixelFormat.Rgb8
        );
        image.GetPlane(0).Span.Fill(0x80);
        new AvifCodec().Encode(
            [.. Enumerable.Repeat(new EncodeFrame(image, TimeSpan.FromMilliseconds(100)), frameCount)],
            encoded,
            new AvifEncoderOptions { Speed = 9, Metadata = metadata },
            CancellationToken.None
        );
        return encoded.ToArray();
    }

    private static long PlaneBytes(byte[] file)
    {
        using IByteSource source = ByteSource.FromMemory(file);
        ImageInfo info = new AvifCodec().Identify(source, DecodeLimits.Default, CancellationToken.None);
        return 2L * info.Width * info.Height;
    }

    private static byte[] File(string caseId)
    {
        using var corpus = AvifCorpus.Load("avif-decode");
        var row = corpus.Cases.Single(c => c.GetProperty("id").GetString() == caseId);
        byte[] file = System.IO.File.ReadAllBytes(Path.Combine(corpus.Directory, row.GetProperty("file").GetString()!));
        Fetched(file, "avif-decode");
        return file;
    }

    private sealed class NullFrames : IFrameSink
    {
        public IPixelSink? BeginFrame(int index, TimeSpan delay) => new BufferSink();
    }
}
