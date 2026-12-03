using System.Diagnostics;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Codecs.Png;
using Darkraise.Imaging.Testing;
using Darkraise.IO;
using Xunit;

namespace Darkraise.Imaging.Tests.Codecs.Png;

[Collection(PngTimingCollectionDefinition.Name)]
public sealed class PngChunkReaderTests
{
    private static readonly byte[] Data = [1, 2, 3];

    private static byte[] Idat() => PngFixture.Chunk("IDAT", Data);

    private static byte[] Rgba(params byte[][] afterHeader) =>
        PngFixture.File([PngFixture.Ihdr(3, 2, 8, 6), .. afterHeader, PngFixture.Iend()]);

    private static void AssertMalformed(byte[] file) => Assert.Throws<MalformedFileException>(() => Read(file));

    // 20,000 empty IDAT chunks: none is recorded as image data, and a token cancelled part-way through stops the walk.
    [Fact]
    public void ManyEmptyImageDataChunks_AreNotRecorded_AndTheWalkIsCancellable()
    {
        byte[] empty = PngFixture.Chunk("IDAT", []);
        byte[] file = PngFixture.File([
            PngFixture.Ihdr(1, 1, 8, 0),
            .. Enumerable.Repeat(empty, 20_000),
            PngFixture.Chunk("IDAT", PngFixture.Zlib([0, 7])),
            PngFixture.Iend(),
        ]);

        Assert.Single(PngChunkReader.Read(ByteSource.FromMemory(file)).ReadImageSegments());

        using var cts = new CancellationTokenSource();
        var source = new CancelAfterReads(ByteSource.FromMemory(file), 1_000, cts);
        Assert.Throws<OperationCanceledException>(() => PngChunkReader.Read(source, cts.Token));
    }

    private sealed class CancelAfterReads(IByteSource inner, int reads, CancellationTokenSource cts) : IByteSource
    {
        private int _reads;

        public long Length => inner.Length;

        public int ReadAt(long offset, Span<byte> destination)
        {
            if (++_reads == reads)
                cts.Cancel();
            return inner.ReadAt(offset, destination);
        }

        public void Dispose() => inner.Dispose();
    }

    private static PngFile Read(ReadOnlyMemory<byte> file) => PngChunkReader.Read(ByteSource.FromMemory(file));

    private static byte[][] Segments(byte[] file, PngFile png) =>
        [.. png.ReadImageSegments().Select(range => file.AsSpan((int)range.Offset, range.Length).ToArray())];

    [Fact]
    public void Read_AMinimalFile_ReturnsTheHeaderAndTheImageData()
    {
        byte[] file = Rgba(Idat());
        var png = Read(file);

        Assert.Equal(new PngHeader(3, 2, 8, PngColorType.Rgba, Interlaced: false), png.Header);
        Assert.Equal(Data, Assert.Single(Segments(file, png)));
        Assert.Null(png.Palette);
        Assert.Null(png.Transparency);
        Assert.Null(png.IccProfile);
        Assert.Null(png.Exif);
        Assert.Null(png.Xmp);
    }

    [Fact]
    public void Read_KeepsEveryNonEmptyIdatSegmentInFileOrder()
    {
        byte[] file = Rgba(PngFixture.Chunk("IDAT", [1]), PngFixture.Chunk("IDAT", []), PngFixture.Chunk("IDAT", [2, 3]));
        var png = Read(file);

        // An empty segment adds nothing to the image data, so it is not recorded.
        byte[][] expected =
        [
            [1],
            [2, 3],
        ];
        Assert.Equal(expected, Segments(file, png));
    }

    [Fact]
    public void Read_WithoutTheSignature_IsMalformed()
    {
        AssertMalformed([]);
        AssertMalformed([0x89, 0x50, 0x4E, 0x47]);
        AssertMalformed([.. "GIF89a__"u8, .. Rgba(Idat())]);
    }

    [Theory]
    [InlineData(0, 1)]
    [InlineData(0, 2)]
    [InlineData(0, 4)]
    [InlineData(0, 8)]
    [InlineData(0, 16)]
    [InlineData(2, 8)]
    [InlineData(2, 16)]
    [InlineData(3, 1)]
    [InlineData(3, 2)]
    [InlineData(3, 4)]
    [InlineData(3, 8)]
    [InlineData(4, 8)]
    [InlineData(4, 16)]
    [InlineData(6, 8)]
    [InlineData(6, 16)]
    public void Read_AcceptsEveryColourTypeAtItsDepths(int colorType, int depth)
    {
        byte[] file = PngFixture.File(
            PngFixture.Ihdr(5, 4, depth, colorType, interlaced: true),
            PngFixture.Chunk("PLTE", [1, 2, 3]),
            Idat(),
            PngFixture.Iend()
        );

        var header = Read(file).Header;

        Assert.Equal(new PngHeader(5, 4, depth, (PngColorType)colorType, Interlaced: true), header);
    }

    [Theory]
    [InlineData(0, 3)]
    [InlineData(0, 32)]
    [InlineData(2, 4)]
    [InlineData(3, 16)]
    [InlineData(4, 4)]
    [InlineData(6, 2)]
    [InlineData(1, 8)]
    [InlineData(5, 8)]
    [InlineData(7, 8)]
    public void Read_ADepthTheColourTypeCannotHave_IsMalformed(int colorType, int depth) =>
        AssertMalformed(PngFixture.File(PngFixture.Ihdr(5, 4, depth, colorType), Idat(), PngFixture.Iend()));

    [Theory]
    [InlineData(0, 4)]
    [InlineData(4, 0)]
    [InlineData(-1, 4)]
    [InlineData(4, -1)]
    public void Read_ASizeOutsideOneToIntMax_IsMalformed(int width, int height) =>
        AssertMalformed(PngFixture.File(PngFixture.Ihdr(width, height, 8, 6), Idat(), PngFixture.Iend()));

    [Fact]
    public void Read_AnUnknownCompressionFilterOrInterlaceMethod_IsMalformed()
    {
        AssertMalformed(PngFixture.File(PngFixture.Ihdr(3, 2, 8, 6, compression: 1), Idat(), PngFixture.Iend()));
        AssertMalformed(PngFixture.File(PngFixture.Ihdr(3, 2, 8, 6, filter: 1), Idat(), PngFixture.Iend()));
        AssertMalformed(PngFixture.File(PngFixture.Ihdr(3, 2, 8, 6, interlace: 2), Idat(), PngFixture.Iend()));
    }

    [Fact]
    public void Read_AnIhdrOfTheWrongLength_IsMalformed() =>
        AssertMalformed(PngFixture.File(PngFixture.Chunk("IHDR", new byte[12]), Idat(), PngFixture.Iend()));

    [Fact]
    public void Read_WhenTheFirstChunkIsNotIhdr_IsMalformed() =>
        AssertMalformed(PngFixture.File(Idat(), PngFixture.Ihdr(3, 2, 8, 6), PngFixture.Iend()));

    [Fact]
    public void Read_ASecondIhdr_IsMalformed() => AssertMalformed(Rgba(PngFixture.Ihdr(3, 2, 8, 6), Idat()));

    [Fact]
    public void Read_ACriticalChunkWithABadCrc_IsMalformed() =>
        AssertMalformed(PngFixture.File(PngFixture.ChunkWithBadCrc("IHDR", new byte[13]), Idat(), PngFixture.Iend()));

    [Fact]
    public void VerifyImageData_refuses_a_bad_IDAT_CRC()
    {
        var source = ByteSource.FromMemory(Rgba(PngFixture.ChunkWithBadCrc("IDAT", Data)));
        var png = PngChunkReader.Read(source);

        var refused = Assert.Throws<MalformedFileException>(() =>
            PngChunkReader.VerifyImageData(source, png, CancellationToken.None)
        );

        Assert.Equal("The PNG IDAT chunk fails its CRC check.", refused.Message);
    }

    [Fact]
    public void Read_AnAncillaryChunkWithABadCrc_IsSkipped()
    {
        var png = Read(Rgba(PngFixture.ChunkWithBadCrc("tRNS", [0, 1]), PngFixture.ChunkWithBadCrc("eXIf", [4, 5]), Idat()));

        Assert.Null(png.Transparency);
        Assert.Null(png.Exif);
        Assert.Single(png.ReadImageSegments());
    }

    [Fact]
    public void Read_AnUnknownCriticalChunk_IsMalformed() => AssertMalformed(Rgba(PngFixture.Chunk("XYZa", [1]), Idat()));

    [Fact]
    public void Read_UnknownAncillaryAndAnimationChunks_AreSkipped()
    {
        byte[] file = Rgba(
            PngFixture.Chunk("xYZa", [1]),
            PngFixture.Chunk("gAMA", [0, 0, 0xB1, 0x8F]),
            PngFixture.Chunk("acTL", new byte[8]),
            PngFixture.Chunk("fcTL", new byte[26]),
            Idat(),
            PngFixture.Chunk("fdAT", [0, 0, 0, 1, 9, 9, 9])
        );
        var png = Read(file);

        Assert.Equal(Data, Assert.Single(Segments(file, png)));
    }

    [Fact]
    public void Read_AChunkTypeThatIsNotFourLetters_IsMalformed() => AssertMalformed(Rgba(PngFixture.Chunk("ID4T", Data)));

    [Fact]
    public void Read_AFileCutOffAfterItsImageData_StillReads()
    {
        byte[] whole = Rgba(Idat(), PngFixture.Chunk("IDAT", [4, 5, 6, 7]));
        int secondIdat = 8 + 25 + 15;

        // No IEND, a few stray bytes, a second IDAT that runs past the end of the file.
        Assert.Single(Read(whole.AsMemory(0, secondIdat)).ReadImageSegments());
        Assert.Single(Read(whole.AsMemory(0, secondIdat + 5)).ReadImageSegments());
        Assert.Single(Read(whole.AsMemory(0, secondIdat + 14)).ReadImageSegments());
    }

    [Fact]
    public void Read_AFileCutOffBeforeAnyImageData_IsMalformed()
    {
        byte[] whole = Rgba(Idat());

        AssertMalformed(whole[..(8 + 25)]);
        AssertMalformed(whole[..(8 + 25 + 13)]);
    }

    [Fact]
    public void Read_WithoutImageData_IsMalformed() => AssertMalformed(Rgba());

    [Fact]
    public void Read_WithoutImageData_ReadsNoIdatBytes()
    {
        byte[] profile = [.. Enumerable.Range(0, 200).Select(i => (byte)i)];
        byte[] file = Rgba(
            PngFixture.Iccp(profile),
            PngFixture.Chunk("IDAT", new byte[40_000]),
            PngFixture.Chunk("IDAT", new byte[40_000]),
            PngFixture.Chunk("IDAT", new byte[40_000])
        );
        using var source = new CountingSource(file);

        var png = PngChunkReader.Read(source);

        Assert.Equal(new PngHeader(3, 2, 8, PngColorType.Rgba, Interlaced: false), png.Header);
        Assert.Equal(profile, png.IccProfile);
        Assert.True(source.BytesRequested < 2_000, $"Read requested {source.BytesRequested} bytes.");

        var withData = PngChunkReader.Read(ByteSource.FromMemory(file));
        Assert.Equal(3, withData.ReadImageSegments().Count);
        Assert.Equal(120_000, withData.ReadImageSegments().Sum(range => range.Length));
    }

    [Fact]
    public void Read_ChunksAfterIend_AreIgnored()
    {
        byte[] file = [.. Rgba(Idat()), .. PngFixture.Chunk("IDAT", [7, 7]), .. PngFixture.Chunk("XYZa", [1])];

        Assert.Single(Read(file).ReadImageSegments());
    }

    [Fact]
    public void Read_KeepsThePaletteThatPrecedesTheImageData()
    {
        byte[] first = [10, 20, 30, 40, 50, 60];
        byte[] file = PngFixture.File(
            PngFixture.Ihdr(3, 2, 8, 3),
            PngFixture.Chunk("PLTE", first),
            PngFixture.Chunk("PLTE", [1, 2, 3]),
            Idat(),
            PngFixture.Iend()
        );

        Assert.Equal(first, Read(file).Palette);
    }

    [Fact]
    public void Read_APaletteAfterTheImageData_IsIgnored() =>
        Assert.Null(Read(Rgba(Idat(), PngFixture.Chunk("PLTE", [1, 2, 3]))).Palette);

    [Theory]
    [InlineData(0)]
    [InlineData(4)]
    [InlineData(257 * 3)]
    public void Read_APaletteOfAnInvalidLength_IsMalformed(int length) =>
        AssertMalformed(Rgba(PngFixture.Chunk("PLTE", new byte[length]), Idat()));

    [Fact]
    public void Read_APaletteImageWithoutAPalette_IsMalformed() =>
        AssertMalformed(PngFixture.File(PngFixture.Ihdr(3, 2, 8, 3), Idat(), PngFixture.Iend()));

    [Fact]
    public void Read_KeepsTransparencyAndExifAsWritten()
    {
        var png = Read(Rgba(PngFixture.Chunk("tRNS", [0, 7]), PngFixture.Chunk("eXIf", [0x4D, 0x4D, 0, 42]), Idat()));

        Assert.Equal(new byte[] { 0, 7 }, png.Transparency);
        Assert.Equal(new byte[] { 0x4D, 0x4D, 0, 42 }, png.Exif);
    }

    [Fact]
    public void Read_AnEmptyExifChunk_IsNoExif() => Assert.Null(Read(Rgba(PngFixture.Chunk("eXIf", []), Idat())).Exif);

    [Fact]
    public void Read_InflatesTheIccProfile()
    {
        byte[] profile = [.. Enumerable.Range(0, 600).Select(i => (byte)(i * 7))];

        Assert.Equal(profile, Read(Rgba(PngFixture.Iccp(profile), Idat())).IccProfile);
    }

    [Fact]
    public void Read_ADamagedIccChunk_IsNoProfile()
    {
        byte[] profile = [1, 2, 3, 4, 5];

        Assert.Null(Read(Rgba(PngFixture.Iccp(profile, name: ""), Idat())).IccProfile);
        Assert.Null(Read(Rgba(PngFixture.Iccp(profile, name: new string('n', 80)), Idat())).IccProfile);
        Assert.Null(Read(Rgba(PngFixture.Iccp(profile, method: 1), Idat())).IccProfile);
        Assert.Null(Read(Rgba(PngFixture.Chunk("iCCP", [(byte)'n', 0, 0, 0x78, 0x9C, 0xFF, 0xFF]), Idat())).IccProfile);
        Assert.Null(Read(Rgba(PngFixture.Chunk("iCCP", [(byte)'n', 0, 0]), Idat())).IccProfile);
    }

    private static byte[] Noise(int length, int seed)
    {
        var bytes = new byte[length];
        new Random(seed).NextBytes(bytes);
        return bytes;
    }

    // ZLibStream returns what it inflated from a stream cut short without an error; the metadata must not be kept.
    [Fact]
    public void Read_AnIccChunkCutShort_IsNoProfile()
    {
        byte[] stream = PngFixture.Zlib(Noise(4000, 42));

        Assert.Null(Read(Rgba(PngFixture.Chunk("iCCP", [(byte)'n', 0, 0, .. stream[..(stream.Length / 2)]]), Idat())).IccProfile);
    }

    [Fact]
    public void Read_AnIccChunkMissingItsChecksum_IsNoProfile()
    {
        byte[] stream = PngFixture.Zlib(Noise(4000, 42));

        Assert.Null(Read(Rgba(PngFixture.Chunk("iCCP", [(byte)'n', 0, 0, .. stream[..^4]]), Idat())).IccProfile);
    }

    [Fact]
    public void Read_AnIccChunkWithAWrongChecksumOverIntactData_IsNoProfile()
    {
        byte[] stream = PngFixture.Zlib(Noise(4000, 42));
        stream[^1] ^= 0xFF;

        Assert.Null(Read(Rgba(PngFixture.Chunk("iCCP", [(byte)'n', 0, 0, .. stream]), Idat())).IccProfile);
    }

    [Fact]
    public void Read_AnXmpChunkCutShort_IsNoPacket()
    {
        byte[] stream = PngFixture.Zlib(Noise(4000, 7));
        byte[] chunk = PngFixture.Chunk("iTXt", [.. "XML:com.adobe.xmp"u8, 0, 1, 0, 0, 0, .. stream[..(stream.Length / 2)]]);

        Assert.Null(Read(Rgba(chunk, Idat())).Xmp);
    }

    [Fact]
    public void Read_AProfileThatInflatesPastTheCap_IsALimitException()
    {
        byte[] file = Rgba(PngFixture.Iccp(new byte[MaxMetadataBytes + 1]), Idat());

        Assert.True(file.Length < 1024 * 1024);
        Assert.Throws<ImageLimitExceededException>(() => Read(file));
    }

    private static readonly int MaxMetadataBytes = (int)DecodeLimits.Default.MaxMetadataBytes;

    private static (PngFile Png, List<int> Requests) ReadRecordingBuffers(byte[] file)
    {
        var requests = new List<int>();
        CodecBuffers.AcquiredForTests = requests.Add;
        try
        {
            return (Read(file), requests);
        }
        finally
        {
            CodecBuffers.AcquiredForTests = null;
        }
    }

    [Theory]
    [InlineData("iCCP")]
    [InlineData("iTXt")]
    public void Metadata_inflate_acquires_its_buffers_through_CodecBuffers(string chunk)
    {
        const int Scratch = 65_536;
        byte[] metadata = [.. Enumerable.Range(0, 300_000).Select(i => (byte)(i * 7))];
        byte[] file = Rgba(chunk == "iCCP" ? PngFixture.Iccp(metadata) : PngFixture.ItxtXmp(metadata, compressed: true), Idat());

        var (png, requests) = ReadRecordingBuffers(file);

        Assert.Equal(metadata, chunk == "iCCP" ? png.IccProfile : png.Xmp);
        int scratch = requests.IndexOf(Scratch);
        Assert.True(scratch >= 0, $"No scratch request among [{string.Join(", ", requests)}].");
        int result = requests.IndexOf(metadata.Length, scratch + 1);
        Assert.True(result >= 0, $"No result request after the scratch among [{string.Join(", ", requests)}].");
        var growth = requests[(scratch + 1)..result];
        Assert.True(growth.Count >= 2, $"Growth requests: [{string.Join(", ", growth)}].");
        Assert.True(growth[0] <= Scratch, $"The first growth request is {growth[0]} bytes.");
        Assert.All(requests, length => Assert.True(length <= MaxMetadataBytes + Scratch));
    }

    [Fact]
    public void A_metadata_stream_past_the_cap_is_a_limit_exception()
    {
        byte[] file = Rgba(PngFixture.Iccp(new byte[MaxMetadataBytes + 1]), Idat());
        var requests = new List<int>();
        CodecBuffers.AcquiredForTests = requests.Add;
        try
        {
            Assert.Throws<ImageLimitExceededException>(() => Read(file));
        }
        finally
        {
            CodecBuffers.AcquiredForTests = null;
        }

        Assert.Contains(MaxMetadataBytes, requests);
        Assert.All(requests, length => Assert.True(length <= MaxMetadataBytes));
    }

    [Fact]
    public void An_uncompressed_XMP_packet_is_allocated_through_CodecBuffers()
    {
        byte[] packet = [.. Enumerable.Range(0, 100_000).Select(i => (byte)('a' + i % 26))];

        var (png, requests) = ReadRecordingBuffers(Rgba(PngFixture.ItxtXmp(packet), Idat()));

        Assert.Equal(packet, png.Xmp);
        Assert.Single(requests, length => length == packet.Length);
    }

    [Fact]
    [Trait("Category", "Timing")]
    public void Read_RepeatedOversizedIccChunks_StopAtTheFirst()
    {
        byte[] bomb = PngFixture.Iccp(new byte[MaxMetadataBytes + 1]);
        byte[] file = Rgba([.. Enumerable.Repeat(bomb, 1000), Idat()]);

        var clock = Stopwatch.StartNew();
        Assert.Throws<ImageLimitExceededException>(() => Read(file));
        clock.Stop();

        Assert.True(clock.Elapsed < TimeSpan.FromSeconds(3), $"Reading took {clock.Elapsed}.");
    }

    [Fact]
    [Trait("Category", "Timing")]
    public void Read_RepeatedOversizedXmpChunks_StopAtTheFirst()
    {
        byte[] bomb = PngFixture.ItxtXmp(new byte[MaxMetadataBytes + 1], compressed: true);
        byte[] file = Rgba([.. Enumerable.Repeat(bomb, 1000), Idat()]);

        var clock = Stopwatch.StartNew();
        Assert.Throws<ImageLimitExceededException>(() => Read(file));
        clock.Stop();

        Assert.True(clock.Elapsed < TimeSpan.FromSeconds(3), $"Reading took {clock.Elapsed}.");
    }

    [Fact]
    public void Read_OnlyTheFirstIccChunkCounts()
    {
        byte[] damaged = PngFixture.Iccp([1, 2, 3], method: 1);

        var png = Read(Rgba(damaged, PngFixture.Iccp([4, 5, 6]), Idat()));

        Assert.Null(png.IccProfile);
    }

    [Fact]
    public void Read_OtherTextChunksBeforeTheXmpPacket_AreSkipped()
    {
        byte[] packet = [.. "<x:xmpmeta/>"u8];

        var png = Read(Rgba(PngFixture.ItxtXmp(packet, keyword: "Comment"), PngFixture.ItxtXmp(packet), Idat()));

        Assert.Equal(packet, png.Xmp);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Read_ReturnsTheXmpPacket(bool compressed)
    {
        byte[] packet = [.. "<x:xmpmeta xmlns:x=\"adobe:ns:meta/\"/>"u8];

        Assert.Equal(packet, Read(Rgba(PngFixture.ItxtXmp(packet, compressed), Idat())).Xmp);
    }

    [Fact]
    public void Read_OtherTextChunks_AreNotXmp()
    {
        byte[] packet = [.. "<x:xmpmeta/>"u8];

        Assert.Null(Read(Rgba(PngFixture.ItxtXmp(packet, keyword: "Comment"), Idat())).Xmp);
        Assert.Null(Read(Rgba(PngFixture.ItxtXmp([]), Idat())).Xmp);
        Assert.Null(Read(Rgba(PngFixture.Chunk("iTXt", [.. "XML:com.adobe.xmp"u8, 0, 0]), Idat())).Xmp);
        Assert.Null(Read(Rgba(PngFixture.Chunk("iTXt", [.. "XML:com.adobe.xmp"u8, 0, 1, 0, 0, 0, 0xFF, 0xFF]), Idat())).Xmp);
    }

    [Fact]
    public void Read_KeepsTheFirstOfARepeatedAncillaryChunk()
    {
        var png = Read(Rgba(PngFixture.Chunk("tRNS", [0, 1]), PngFixture.Chunk("tRNS", [0, 2]), Idat()));

        Assert.Equal(new byte[] { 0, 1 }, png.Transparency);
    }

    [Theory]
    [InlineData(0, 1, 9, 1, 1, 2)]
    [InlineData(0, 16, 3, 1, 2, 6)]
    [InlineData(2, 8, 4, 3, 3, 12)]
    [InlineData(2, 16, 3, 3, 6, 18)]
    [InlineData(3, 4, 5, 1, 1, 3)]
    [InlineData(4, 8, 4, 2, 2, 8)]
    [InlineData(4, 16, 4, 2, 4, 16)]
    [InlineData(6, 8, 4, 4, 4, 16)]
    [InlineData(6, 16, 1, 4, 8, 8)]
    public void Header_DerivesChannelsFilterUnitAndRowBytes(
        int colorType,
        int depth,
        int width,
        int channels,
        int unit,
        int rowBytes
    )
    {
        var header = new PngHeader(width, 1, depth, (PngColorType)colorType, Interlaced: false);

        Assert.Equal(channels, header.Channels);
        Assert.Equal(unit, header.FilterUnit);
        Assert.Equal(rowBytes, header.RowBytes(width));
    }

    private sealed class CountingSource(byte[] bytes) : IByteSource
    {
        private readonly IByteSource _inner = ByteSource.FromMemory(bytes);

        public long BytesRequested { get; private set; }

        public long Length => _inner.Length;

        public int ReadAt(long offset, Span<byte> destination)
        {
            BytesRequested += destination.Length;
            return _inner.ReadAt(offset, destination);
        }

        public void Dispose() => _inner.Dispose();
    }

    [Fact]
    public void Read_checks_a_large_unknown_critical_chunk_in_slices()
    {
        byte[] file = Rgba(PngFixture.Chunk("CUST", Noise(200_000, 5)), Idat());
        var requests = new List<int>();
        CodecBuffers.AcquiredForTests = requests.Add;
        MalformedFileException refused;
        try
        {
            refused = Assert.Throws<MalformedFileException>(() => Read(file));
        }
        finally
        {
            CodecBuffers.AcquiredForTests = null;
        }

        Assert.Equal("The PNG file has an unknown critical chunk CUST.", refused.Message);
        Assert.NotEmpty(requests);
        Assert.All(requests, length => Assert.True(length <= 65_536, $"A buffer of {length} bytes was acquired."));
    }

    [Fact]
    public void VerifyImageData_folds_a_large_IDAT_in_slices()
    {
        byte[] payload = Noise(200_000, 3);
        byte[] good = Rgba(PngFixture.Chunk("IDAT", payload));
        byte[] bad = Rgba(PngFixture.ChunkWithBadCrc("IDAT", payload));
        using var source = ByteSource.FromMemory(good);
        var png = PngChunkReader.Read(source);
        var requests = new List<int>();
        CodecBuffers.AcquiredForTests = requests.Add;
        try
        {
            PngChunkReader.VerifyImageData(source, png, CancellationToken.None);
        }
        finally
        {
            CodecBuffers.AcquiredForTests = null;
        }

        Assert.NotEmpty(requests);
        Assert.All(requests, length => Assert.True(length <= 65_536, $"A buffer of {length} bytes was acquired."));
        using var badSource = ByteSource.FromMemory(bad);
        var refused = Assert.Throws<MalformedFileException>(() =>
            PngChunkReader.VerifyImageData(badSource, PngChunkReader.Read(badSource), CancellationToken.None)
        );
        Assert.Equal("The PNG IDAT chunk fails its CRC check.", refused.Message);
    }

    // A non-empty IEND ends the file unread: its body and CRC, here wrong, are never looked at.
    [Fact]
    public void Read_NonEmptyIend_EndsWithoutReadingItsBody()
    {
        byte[] file = new PngStreamBuilder()
            .Ihdr(1, 1, 8, PngColorType.Rgba)
            .Idat(PngStreamBuilder.Rows([1, 2, 3, 4], 4))
            .Chunk("IEND", new byte[4096], crc: 0xDEADBEEF)
            .Build();

        var sink = new MemoryPixelSink();
        new PngCodec().Decode(ByteSource.FromMemory(file), new DecodeRequest(), sink, CancellationToken.None);

        Assert.Equal(new byte[] { 1, 2, 3, 4 }, sink.Pixels);
    }

    [Fact]
    public void Decode_RowOverOneBuffer_IsALimitUnderRaisedLimits()
    {
        byte[] file = new PngStreamBuilder()
            .Ihdr(1 << 28, 1, 16, PngColorType.Rgba)
            .Idat(PngStreamBuilder.Rows([0, 0, 0, 0, 0, 0, 0, 0], 8))
            .Iend()
            .Build();
        var limits = DecodeLimits.Default with { MaxWidth = int.MaxValue, MaxPixels = long.MaxValue };

        Assert.Throws<ImageLimitExceededException>(() =>
            new PngCodec().Decode(
                ByteSource.FromMemory(file),
                new DecodeRequest { Limits = limits },
                new MemoryPixelSink(),
                CancellationToken.None
            )
        );
    }
}
