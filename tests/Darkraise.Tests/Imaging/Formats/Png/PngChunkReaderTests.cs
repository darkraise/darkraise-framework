using System.Diagnostics;
using Darkraise.Imaging.Formats.Png;
using Darkraise.Imaging.Testing;
using Xunit;

namespace Darkraise.Imaging.Tests.Formats.Png;

[Collection(PngTimingCollectionDefinition.Name)]
public sealed class PngChunkReaderTests
{
    private static readonly byte[] Data = [1, 2, 3];

    private static byte[] Idat() => PngFixture.Chunk("IDAT", Data);

    private static byte[] Rgba(params byte[][] afterHeader) =>
        PngFixture.File([PngFixture.Ihdr(3, 2, 8, 6), .. afterHeader, PngFixture.Iend()]);

    private static void AssertMalformed(byte[] file) => Assert.Throws<MalformedFileException>(() => PngChunkReader.Read(file));

    [Fact]
    public void Read_AMinimalFile_ReturnsTheHeaderAndTheImageData()
    {
        var png = PngChunkReader.Read(Rgba(Idat()));

        Assert.Equal(new PngHeader(3, 2, 8, PngColorType.Rgba, Interlaced: false), png.Header);
        Assert.Equal(Data, Assert.Single(png.ImageData).ToArray());
        Assert.Null(png.Palette);
        Assert.Null(png.Transparency);
        Assert.Null(png.IccProfile);
        Assert.Null(png.Exif);
        Assert.Null(png.Xmp);
    }

    [Fact]
    public void Read_KeepsEveryIdatSegmentInFileOrder()
    {
        var png = PngChunkReader.Read(
            Rgba(PngFixture.Chunk("IDAT", [1]), PngFixture.Chunk("IDAT", []), PngFixture.Chunk("IDAT", [2, 3]))
        );

        byte[][] expected =
        [
            [1],
            [],
            [2, 3],
        ];
        Assert.Equal(expected, png.ImageData.Select(segment => segment.ToArray()).ToArray());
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

        var header = PngChunkReader.Read(file).Header;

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
    public void Read_ACriticalChunkWithABadCrc_IsMalformed()
    {
        AssertMalformed(Rgba(PngFixture.ChunkWithBadCrc("IDAT", Data)));
        AssertMalformed(PngFixture.File(PngFixture.ChunkWithBadCrc("IHDR", new byte[13]), Idat(), PngFixture.Iend()));
    }

    [Fact]
    public void Read_AnAncillaryChunkWithABadCrc_IsSkipped()
    {
        var png = PngChunkReader.Read(
            Rgba(PngFixture.ChunkWithBadCrc("tRNS", [0, 1]), PngFixture.ChunkWithBadCrc("eXIf", [4, 5]), Idat())
        );

        Assert.Null(png.Transparency);
        Assert.Null(png.Exif);
        Assert.Single(png.ImageData);
    }

    [Fact]
    public void Read_AnUnknownCriticalChunk_IsMalformed() => AssertMalformed(Rgba(PngFixture.Chunk("XYZa", [1]), Idat()));

    [Fact]
    public void Read_UnknownAncillaryAndAnimationChunks_AreSkipped()
    {
        var png = PngChunkReader.Read(
            Rgba(
                PngFixture.Chunk("xYZa", [1]),
                PngFixture.Chunk("gAMA", [0, 0, 0xB1, 0x8F]),
                PngFixture.Chunk("acTL", new byte[8]),
                PngFixture.Chunk("fcTL", new byte[26]),
                Idat(),
                PngFixture.Chunk("fdAT", [0, 0, 0, 1, 9, 9, 9])
            )
        );

        Assert.Equal(Data, Assert.Single(png.ImageData).ToArray());
    }

    [Fact]
    public void Read_AChunkTypeThatIsNotFourLetters_IsMalformed() => AssertMalformed(Rgba(PngFixture.Chunk("ID4T", Data)));

    [Fact]
    public void Read_AFileCutOffAfterItsImageData_StillReads()
    {
        byte[] whole = Rgba(Idat(), PngFixture.Chunk("IDAT", [4, 5, 6, 7]));
        int secondIdat = 8 + 25 + 15;

        // No IEND, a few stray bytes, a second IDAT that runs past the end of the file.
        Assert.Single(PngChunkReader.Read(whole.AsMemory(0, secondIdat)).ImageData);
        Assert.Single(PngChunkReader.Read(whole.AsMemory(0, secondIdat + 5)).ImageData);
        Assert.Single(PngChunkReader.Read(whole.AsMemory(0, secondIdat + 14)).ImageData);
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
    public void Read_ChunksAfterIend_AreIgnored()
    {
        byte[] file = [.. Rgba(Idat()), .. PngFixture.Chunk("IDAT", [7, 7]), .. PngFixture.Chunk("XYZa", [1])];

        Assert.Single(PngChunkReader.Read(file).ImageData);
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

        Assert.Equal(first, PngChunkReader.Read(file).Palette);
    }

    [Fact]
    public void Read_APaletteAfterTheImageData_IsIgnored() =>
        Assert.Null(PngChunkReader.Read(Rgba(Idat(), PngFixture.Chunk("PLTE", [1, 2, 3]))).Palette);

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
        var png = PngChunkReader.Read(
            Rgba(PngFixture.Chunk("tRNS", [0, 7]), PngFixture.Chunk("eXIf", [0x4D, 0x4D, 0, 42]), Idat())
        );

        Assert.Equal(new byte[] { 0, 7 }, png.Transparency);
        Assert.Equal(new byte[] { 0x4D, 0x4D, 0, 42 }, png.Exif);
    }

    [Fact]
    public void Read_AnEmptyExifChunk_IsNoExif() =>
        Assert.Null(PngChunkReader.Read(Rgba(PngFixture.Chunk("eXIf", []), Idat())).Exif);

    [Fact]
    public void Read_InflatesTheIccProfile()
    {
        byte[] profile = [.. Enumerable.Range(0, 600).Select(i => (byte)(i * 7))];

        Assert.Equal(profile, PngChunkReader.Read(Rgba(PngFixture.Iccp(profile), Idat())).IccProfile);
    }

    [Fact]
    public void Read_ADamagedIccChunk_IsNoProfile()
    {
        byte[] profile = [1, 2, 3, 4, 5];

        Assert.Null(PngChunkReader.Read(Rgba(PngFixture.Iccp(profile, name: ""), Idat())).IccProfile);
        Assert.Null(PngChunkReader.Read(Rgba(PngFixture.Iccp(profile, name: new string('n', 80)), Idat())).IccProfile);
        Assert.Null(PngChunkReader.Read(Rgba(PngFixture.Iccp(profile, method: 1), Idat())).IccProfile);
        Assert.Null(
            PngChunkReader.Read(Rgba(PngFixture.Chunk("iCCP", [(byte)'n', 0, 0, 0x78, 0x9C, 0xFF, 0xFF]), Idat())).IccProfile
        );
        Assert.Null(PngChunkReader.Read(Rgba(PngFixture.Chunk("iCCP", [(byte)'n', 0, 0]), Idat())).IccProfile);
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

        Assert.Null(
            PngChunkReader
                .Read(Rgba(PngFixture.Chunk("iCCP", [(byte)'n', 0, 0, .. stream[..(stream.Length / 2)]]), Idat()))
                .IccProfile
        );
    }

    [Fact]
    public void Read_AnIccChunkMissingItsChecksum_IsNoProfile()
    {
        byte[] stream = PngFixture.Zlib(Noise(4000, 42));

        Assert.Null(PngChunkReader.Read(Rgba(PngFixture.Chunk("iCCP", [(byte)'n', 0, 0, .. stream[..^4]]), Idat())).IccProfile);
    }

    [Fact]
    public void Read_AnIccChunkWithAWrongChecksumOverIntactData_IsNoProfile()
    {
        byte[] stream = PngFixture.Zlib(Noise(4000, 42));
        stream[^1] ^= 0xFF;

        Assert.Null(PngChunkReader.Read(Rgba(PngFixture.Chunk("iCCP", [(byte)'n', 0, 0, .. stream]), Idat())).IccProfile);
    }

    [Fact]
    public void Read_AnXmpChunkCutShort_IsNoPacket()
    {
        byte[] stream = PngFixture.Zlib(Noise(4000, 7));
        byte[] chunk = PngFixture.Chunk("iTXt", [.. "XML:com.adobe.xmp"u8, 0, 1, 0, 0, 0, .. stream[..(stream.Length / 2)]]);

        Assert.Null(PngChunkReader.Read(Rgba(chunk, Idat())).Xmp);
    }

    [Fact]
    public void Read_AProfileThatInflatesPastTheCap_IsNoProfile()
    {
        byte[] file = Rgba(PngFixture.Iccp(new byte[PngChunkReader.MaxMetadataBytes + 1]), Idat());

        Assert.True(file.Length < 1024 * 1024);
        Assert.Null(PngChunkReader.Read(file).IccProfile);
    }

    [Fact]
    [Trait("Category", "Timing")]
    public void Read_RepeatedOversizedIccChunks_AreInflatedOnlyOnce()
    {
        byte[] bomb = PngFixture.Iccp(new byte[PngChunkReader.MaxMetadataBytes + 1]);
        byte[] file = Rgba([.. Enumerable.Repeat(bomb, 1000), Idat()]);

        var clock = Stopwatch.StartNew();
        var png = PngChunkReader.Read(file);
        clock.Stop();

        Assert.Null(png.IccProfile);
        Assert.True(clock.Elapsed < TimeSpan.FromSeconds(3), $"Reading took {clock.Elapsed}.");
    }

    [Fact]
    [Trait("Category", "Timing")]
    public void Read_RepeatedOversizedXmpChunks_AreInflatedOnlyOnce()
    {
        byte[] bomb = PngFixture.ItxtXmp(new byte[PngChunkReader.MaxMetadataBytes + 1], compressed: true);
        byte[] file = Rgba([.. Enumerable.Repeat(bomb, 1000), Idat()]);

        var clock = Stopwatch.StartNew();
        var png = PngChunkReader.Read(file);
        clock.Stop();

        Assert.Null(png.Xmp);
        Assert.True(clock.Elapsed < TimeSpan.FromSeconds(3), $"Reading took {clock.Elapsed}.");
    }

    [Fact]
    public void Read_OnlyTheFirstIccChunkCounts()
    {
        byte[] damaged = PngFixture.Iccp([1, 2, 3], method: 1);

        var png = PngChunkReader.Read(Rgba(damaged, PngFixture.Iccp([4, 5, 6]), Idat()));

        Assert.Null(png.IccProfile);
    }

    [Fact]
    public void Read_OtherTextChunksBeforeTheXmpPacket_AreSkipped()
    {
        byte[] packet = [.. "<x:xmpmeta/>"u8];

        var png = PngChunkReader.Read(Rgba(PngFixture.ItxtXmp(packet, keyword: "Comment"), PngFixture.ItxtXmp(packet), Idat()));

        Assert.Equal(packet, png.Xmp);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Read_ReturnsTheXmpPacket(bool compressed)
    {
        byte[] packet = [.. "<x:xmpmeta xmlns:x=\"adobe:ns:meta/\"/>"u8];

        Assert.Equal(packet, PngChunkReader.Read(Rgba(PngFixture.ItxtXmp(packet, compressed), Idat())).Xmp);
    }

    [Fact]
    public void Read_OtherTextChunks_AreNotXmp()
    {
        byte[] packet = [.. "<x:xmpmeta/>"u8];

        Assert.Null(PngChunkReader.Read(Rgba(PngFixture.ItxtXmp(packet, keyword: "Comment"), Idat())).Xmp);
        Assert.Null(PngChunkReader.Read(Rgba(PngFixture.ItxtXmp([]), Idat())).Xmp);
        Assert.Null(PngChunkReader.Read(Rgba(PngFixture.Chunk("iTXt", [.. "XML:com.adobe.xmp"u8, 0, 0]), Idat())).Xmp);
        Assert.Null(
            PngChunkReader.Read(Rgba(PngFixture.Chunk("iTXt", [.. "XML:com.adobe.xmp"u8, 0, 1, 0, 0, 0, 0xFF, 0xFF]), Idat())).Xmp
        );
    }

    [Fact]
    public void Read_KeepsTheFirstOfARepeatedAncillaryChunk()
    {
        var png = PngChunkReader.Read(Rgba(PngFixture.Chunk("tRNS", [0, 1]), PngFixture.Chunk("tRNS", [0, 2]), Idat()));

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
}
