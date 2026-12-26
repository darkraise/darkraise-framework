using System.Buffers.Binary;
using System.Text.Json;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Codecs.Heic;
using Darkraise.Imaging.Codecs.Heic.Hevc;
using Darkraise.Imaging.Tests.Codecs.Avif;
using Darkraise.Imaging.Tests.Codecs.Heic.Hevc;
using Darkraise.Imaging.Tests.Codecs.Heif;
using Darkraise.IO;
using Xunit;

namespace Darkraise.Imaging.Tests.Codecs.Heic;

// A5 and D11: each cap refuses an input one past it with ImageLimitExceededException. Each row finds the smallest value
// of the cap at which a commit case still decodes, then decodes with one less: the size caps are refused before a plane
// of the image is requested, and the decompressed-bytes cap before any one request exceeds it (the codec refunds each
// tile's picture once its planes are copied out, so a grid's requests add up to more than the cap they each fit under).
public sealed class HeicLimitsTests
{
    public static TheoryData<string, string> Caps() =>
        new()
        {
            { nameof(DecodeLimits.MaxWidth), "single-10bit" },
            { nameof(DecodeLimits.MaxHeight), "single-10bit" },
            { nameof(DecodeLimits.MaxPixels), "single-10bit" },
            { nameof(DecodeLimits.MaxWidth), "grid-partial" },
            { nameof(DecodeLimits.MaxPixels), "grid-partial" },
            { nameof(DecodeLimits.MaxHeight), "alpha" },
            { nameof(DecodeLimits.MaxItems), "alpha-grid" },
            { nameof(DecodeLimits.MaxAuxiliaryItems), "alpha-depth" },
            { nameof(DecodeLimits.MaxItemBytes), "single-10bit" },
            { nameof(DecodeLimits.MaxInputBytes), "grid-partial" },
            { nameof(DecodeLimits.MaxNestingDepth), "iden" },
            { nameof(DecodeLimits.MaxMetadataBytes), "icc" },
            { nameof(DecodeLimits.MaxDecompressedBytes), "single-10bit" },
            { nameof(DecodeLimits.MaxDecompressedBytes), "alpha-grid" },
        };

    [Theory]
    [MemberData(nameof(Caps))]
    public void One_past_each_cap_is_refused(string cap, string caseId)
    {
        byte[] file = HeicCorpus.File(HeicCorpus.Row(caseId));
        long smallestPlane = SmallestPlaneBytes(file);
        long smallest = SmallestDecoding(file, cap, identify: true);
        var (error, largest) = Decode(file, With(cap, smallest - 1), identify: true);
        Assert.True(
            error is ImageLimitExceededException,
            $"{cap} {smallest - 1}: {error?.GetType().Name ?? "decoded"}: {error?.Message}"
        );
        if (cap is nameof(DecodeLimits.MaxWidth) or nameof(DecodeLimits.MaxHeight) or nameof(DecodeLimits.MaxPixels))
            AssertNoPlaneRequested(smallestPlane, largest);
        if (cap == nameof(DecodeLimits.MaxDecompressedBytes))
            Assert.True(largest <= smallest - 1, $"{cap}: a {largest}-byte request under a cap of {smallest - 1}");
    }

    // Decode refuses on its own, with no Identify before it to refuse first.
    public static TheoryData<string, string> SizeCaps() =>
        new()
        {
            { nameof(DecodeLimits.MaxWidth), "single-10bit" },
            { nameof(DecodeLimits.MaxHeight), "single-10bit" },
            { nameof(DecodeLimits.MaxPixels), "single-10bit" },
            { nameof(DecodeLimits.MaxWidth), "grid-partial" },
            { nameof(DecodeLimits.MaxPixels), "grid-partial" },
        };

    [Theory]
    [MemberData(nameof(SizeCaps))]
    public void Decoding_alone_refuses_one_past_each_size_cap(string cap, string caseId)
    {
        byte[] file = HeicCorpus.File(HeicCorpus.Row(caseId));
        long smallestPlane = SmallestPlaneBytes(file);
        long smallest = SmallestDecoding(file, cap, identify: false);
        var (error, largest) = Decode(file, With(cap, smallest - 1), identify: false);
        Assert.True(
            error is ImageLimitExceededException,
            $"{cap} {smallest - 1}: {error?.GetType().Name ?? "decoded"}: {error?.Message}"
        );
        AssertNoPlaneRequested(smallestPlane, largest);
    }

    // The HEVC layer holds the coded size to the caps itself. With every ispe of the file understating the size by two
    // pixels and the cap one below the SPS's size, the container passes the file and the coded size is refused, before
    // any plane is requested.
    [Theory]
    [InlineData(nameof(DecodeLimits.MaxWidth))]
    [InlineData(nameof(DecodeLimits.MaxHeight))]
    public void The_coded_size_is_held_to_each_cap_when_the_container_understates_it(string cap)
    {
        byte[] file = HeicCorpus.File(HeicCorpus.Row("single-10bit"));
        long smallestPlane = SmallestPlaneBytes(file);
        bool width = cap == nameof(DecodeLimits.MaxWidth);
        List<int> fields = [.. IsoEdit.FindAll(file, "ispe").Select(at => at + (width ? 12 : 16))];
        Assert.NotEmpty(fields);
        uint coded = 0;
        foreach (int at in fields)
        {
            uint size = BinaryPrimitives.ReadUInt32BigEndian(file.AsSpan(at));
            Assert.True(coded == 0 || coded == size, $"sizes {coded} and {size}");
            coded = size;
            BinaryPrimitives.WriteUInt32BigEndian(file.AsSpan(at), size - 2);
        }

        var (error, largest) = Decode(file, With(cap, coded - 1), identify: false);
        var refused = Assert.IsType<ImageLimitExceededException>(error);
        Assert.Contains($"{coded} pixels {(width ? "wide" : "tall")}", refused.Message, StringComparison.Ordinal);
        AssertNoPlaneRequested(smallestPlane, largest);
    }

    // HevcDecoder.Limits holds each SPS's picture size to the size caps before the picture's planes are allocated.
    [Theory]
    [InlineData(nameof(DecodeLimits.MaxWidth))]
    [InlineData(nameof(DecodeLimits.MaxHeight))]
    [InlineData(nameof(DecodeLimits.MaxPixels))]
    public void The_HEVC_decoder_refuses_a_stream_one_past_each_size_cap(string cap)
    {
        List<byte[]> units = HevcStreams.Split(HevcStreams.Read("hevc", HevcStreams.Row("hevc", "unfiltered-main-ctb64")));
        HevcPicture picture = DecodeStream(units, null);
        long at = cap switch
        {
            nameof(DecodeLimits.MaxWidth) => picture.Width,
            nameof(DecodeLimits.MaxHeight) => picture.Height,
            _ => (long)picture.Width * picture.Height,
        };

        DecodeStream(units, With(cap, at));
        long charged = 0;
        Exception? error = Record.Exception(() => DecodeStream(units, With(cap, at - 1), bytes => charged += bytes));
        Assert.True(error is ImageLimitExceededException, $"{cap} {at - 1}: {error?.GetType().Name ?? "decoded"}");
        Assert.Equal(0, charged);
    }

    // An auxiliary image is held to the caps by GetAuxiliaryImages, which counts them, and by DecodeAuxiliary, whose
    // request's limits bound it as they bound a decode.
    [Fact]
    public void Auxiliary_images_are_held_to_the_caps()
    {
        byte[] file = HeicCorpus.File(HeicCorpus.Row("alpha-depth"));
        var codec = new HeicCodec();
        using IByteSource source = ByteSource.FromMemory(file);
        IReadOnlyList<HeicAuxiliaryImage> listed = codec.GetAuxiliaryImages(source, DecodeLimits.Default, CancellationToken.None);
        Assert.Equal(2, listed.Count);
        Assert.Throws<ImageLimitExceededException>(() =>
            codec.GetAuxiliaryImages(source, DecodeLimits.Default with { MaxAuxiliaryItems = 1 }, CancellationToken.None)
        );

        HeicAuxiliaryImage depth = listed[1];
        foreach (
            DecodeLimits limits in new[]
            {
                DecodeLimits.Default with
                {
                    MaxWidth = depth.Width - 1,
                },
                DecodeLimits.Default with
                {
                    MaxPixels = ((long)depth.Width * depth.Height) - 1,
                },
                DecodeLimits.Default with
                {
                    MaxDecompressedBytes = (long)depth.Width * depth.Height,
                },
            }
        )
        {
            long largest = 0;
            using var sink = new BufferSink();
            AllocationHook.Requested = bytes => largest = Math.Max(largest, bytes);
            try
            {
                Assert.Throws<ImageLimitExceededException>(() =>
                    codec.DecodeAuxiliary(source, 1, new DecodeRequest { Limits = limits }, sink, CancellationToken.None)
                );
            }
            finally
            {
                AllocationHook.Requested = null;
            }
            Assert.True(largest <= (long)depth.Width * depth.Height, $"a {largest}-byte request");
        }
    }

    private static HevcPicture DecodeStream(List<byte[]> units, DecodeLimits? limits, Action<long>? charged = null) =>
        new HevcDecoder { Limits = limits, Charge = charged is null ? null : (bytes, _) => charged(bytes) }.DecodePicture(
            units.Select(unit => (ReadOnlyMemory<byte>)unit),
            CancellationToken.None
        );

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
            nameof(DecodeLimits.MaxNestingDepth) => DecodeLimits.Default with { MaxNestingDepth = (int)value },
            nameof(DecodeLimits.MaxMetadataBytes) => DecodeLimits.Default with { MaxMetadataBytes = value },
            _ => DecodeLimits.Default with { MaxDecompressedBytes = value },
        };

    // A sample's NAL units are read one at a time: the first comes back before the rest of the sample is looked at, so
    // a sample of many tiny units costs no memory in proportion to their count.
    [Fact]
    public void A_sample_is_split_as_its_units_are_read()
    {
        byte[] sample = [0, 0, 0, 2, 0x46, 0x01, 0, 0];

        Assert.Equal([0x46, 0x01], HevcDecoder.SplitSample(sample, 4).First().ToArray());
        Assert.Throws<MalformedFileException>(() => HevcDecoder.SplitSample(sample, 4).ToList());
    }

    // Grid tiles with large hvcC records of empty NAL units: opening the file reads each record without making a list
    // of its units (eight times the record's size), so the open allocates in proportion to the file alone.
    [Fact]
    public void Large_hvcC_records_are_read_without_a_list_of_their_units()
    {
        JsonElement row = HevcStreams.Row("hevc", "filtered-400");
        byte[] sps = HevcStreams.Split(HevcStreams.Read("hevc", row)).First(unit => ((unit[0] >> 1) & 63) == 33);
        const ushort Empty = ushort.MaxValue;
        byte[] hvcC =
        [
            .. new byte[21],
            0xFF,
            2,
            0xA1,
            0,
            1,
            .. HeifTestFile.U16((ushort)sps.Length),
            .. sps,
            0x23,
            .. HeifTestFile.U16(Empty),
            .. new byte[2 * Empty],
        ];
        var heif = new HeifTestFile("heic") { Primary = 100 };
        heif.Item(100, "grid", HeifTestFile.Grid(4, 4, 256, 256), HeifTestFile.Ispe(256, 256));
        for (uint tile = 1; tile <= 16; tile++)
            heif.Item(tile, "hvc1", [0], HeifTestFile.Ispe(64, 64), HeifTestFile.Configuration("hvcC", hvcC));
        heif.Reference("dimg", 100, [.. Enumerable.Range(1, 16).Select(t => (uint)t)]);
        byte[] file = heif.Build();
        using IByteSource source = ByteSource.FromMemory(file);
        var codec = new HeicCodec();

        long before = GC.GetAllocatedBytesForCurrentThread();
        Assert.Throws<MalformedFileException>(() => codec.Identify(source, DecodeLimits.Default, CancellationToken.None));
        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;

        Assert.True(allocated < 4L * file.Length, $"opening a {file.Length}-byte file allocated {allocated} bytes");
    }

    // Identify when asked, then the decode and every auxiliary image; the error it ended with and the largest single
    // request.
    private static (Exception? Error, long Largest) Decode(byte[] file, DecodeLimits limits, bool identify)
    {
        long largest = 0;
        AllocationHook.Requested = bytes =>
        {
            largest = Math.Max(largest, bytes);
        };
        try
        {
            var codec = new HeicCodec();
            using IByteSource source = ByteSource.FromMemory(file);
            if (identify)
                codec.Identify(source, limits, CancellationToken.None);
            using (var sink = new BufferSink())
                codec.Decode(source, new DecodeRequest { Limits = limits }, sink, CancellationToken.None);
            int auxiliaries = codec.GetAuxiliaryImages(source, limits, CancellationToken.None).Count;
            for (int index = 0; index < auxiliaries; index++)
            {
                using var sink = new BufferSink();
                codec.DecodeAuxiliary(source, index, new DecodeRequest { Limits = limits }, sink, CancellationToken.None);
            }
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
}
