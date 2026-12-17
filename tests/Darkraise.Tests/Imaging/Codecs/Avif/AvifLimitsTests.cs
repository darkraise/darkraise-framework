using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Codecs.Avif;
using Darkraise.Imaging.Codecs.Avif.Av1;
using Darkraise.Imaging.Codecs.Avif.Av1.Decoding;
using Darkraise.Imaging.Pixels;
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
        long planeBytes = PlaneBytes(file);
        long smallest = SmallestDecoding(file, cap, identify: false);
        var (error, largest) = Decode(file, With(cap, smallest - 1), identify: false);
        Assert.True(
            error is ImageLimitExceededException,
            $"{cap} {smallest - 1}: {error?.GetType().Name ?? "decoded"}: {error?.Message}"
        );
        Assert.True(largest < planeBytes, $"{cap}: a {largest}-byte request before the refusal");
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
        if (stream.AsSpan().StartsWith("version https://git-lfs"u8))
            Assert.Skip("the av1-streams cases are not fetched from Git LFS");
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
        using var encoded = new MemoryStream();
        using (
            Darkraise.Imaging.Pixels.PixelBuffer image = Darkraise.Imaging.Pixels.PixelBuffer.Allocate(24, 16, PixelFormat.Rgb8)
        )
        {
            image.GetPlane(0).Span.Fill(0x80);
            new AvifCodec().Encode(
                [.. Enumerable.Repeat(new EncodeFrame(image, TimeSpan.FromMilliseconds(100)), frameCount)],
                encoded,
                new AvifEncoderOptions { Speed = 9, Metadata = new ImageMetadata(IccProfile: icc) },
                CancellationToken.None
            );
        }

        byte[] file = encoded.ToArray();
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

    // The eight frame headers of one temporal unit are the most an item or sample may hold. The units go through one
    // decoder in order, since the sequence header is in the first.
    [Fact]
    public void A_ninth_frame_in_a_temporal_unit_is_refused()
    {
        using var corpus = AvifCorpus.Load("av1-streams");
        byte[] stream = System.IO.File.ReadAllBytes(Path.Combine(corpus.Directory, "cases", "compose-frame-cap.ivf"));
        if (stream.AsSpan().StartsWith("version https://git-lfs"u8))
            Assert.Skip("the av1-streams cases are not fetched from Git LFS");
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
        if (file.AsSpan().StartsWith("version https://git-lfs"u8))
            Assert.Skip("the avif-decode cases are not fetched from Git LFS");
        return file;
    }

    private sealed class NullFrames : IFrameSink
    {
        public IPixelSink? BeginFrame(int index, TimeSpan delay) => new BufferSink();
    }
}
