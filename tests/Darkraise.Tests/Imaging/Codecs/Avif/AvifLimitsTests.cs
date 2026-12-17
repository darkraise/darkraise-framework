using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Codecs.Avif;
using Darkraise.Imaging.Codecs.Avif.Av1.Decoding;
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
        long planeBytes;
        using (IByteSource source = ByteSource.FromMemory(file))
        {
            ImageInfo info = new AvifCodec().Identify(source, DecodeLimits.Default, CancellationToken.None);
            planeBytes = 2L * info.Width * info.Height;
        }

        long smallest = SmallestDecoding(file, cap);
        var (error, largest) = Decode(file, With(cap, smallest - 1));
        Assert.True(
            error is ImageLimitExceededException,
            $"{cap} {smallest - 1}: {error?.GetType().Name ?? "decoded"}: {error?.Message}"
        );
        if (cap is nameof(DecodeLimits.MaxWidth) or nameof(DecodeLimits.MaxHeight) or nameof(DecodeLimits.MaxPixels))
            Assert.True(largest < planeBytes, $"{cap}: a {largest}-byte request before the refusal");
        if (cap == nameof(DecodeLimits.MaxDecompressedBytes))
            Assert.True(largest <= smallest - 1, $"{cap}: a {largest}-byte request under a cap of {smallest - 1}");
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
    private static long SmallestDecoding(byte[] file, string cap)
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
            _ => DecodeLimits.Default.MaxDecompressedBytes,
        };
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
            _ => DecodeLimits.Default with { MaxDecompressedBytes = value },
        };

    // Identify, then every frame; the error either ended with and the largest single request.
    private static (Exception? Error, long Largest) Decode(byte[] file, DecodeLimits limits)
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
