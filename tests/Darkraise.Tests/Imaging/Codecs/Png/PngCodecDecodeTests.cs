using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Codecs.Png;
using Darkraise.Imaging.Pixels;
using Darkraise.Imaging.Testing;
using Darkraise.IO;
using Xunit;
using static Darkraise.Imaging.Tests.Codecs.Png.PngDecoderTests;

namespace Darkraise.Imaging.Tests.Codecs.Png;

public sealed class PngCodecDecodeTests
{
    private const int W = 23;
    private const int H = 19;

    private static readonly PngCodec Codec = new();

    public static TheoryData<int, int, bool, string> Cases()
    {
        var data = new TheoryData<int, int, bool, string>();
        foreach (var (colorType, depth, interlaced) in PngFixture.EveryTypeDepthAndInterlace())
            data.Add(colorType, depth, interlaced, "none");
        foreach (var (colorType, depth, interlaced, kind) in PngFixture.TransparencyVariants())
            data.Add(colorType, depth, interlaced, kind);
        return data;
    }

    [Theory]
    [MemberData(nameof(Cases))]
    public void Decode_EmitsTheNativeFormat(int colorType, int depth, bool interlaced, string kind)
    {
        var sink = new MemoryPixelSink();

        ImageInfo info = Codec.Decode(
            Source(colorType, depth, interlaced, kind),
            new DecodeRequest(),
            sink,
            CancellationToken.None
        );

        PixelFormat expected = ExpectedFormat(colorType, depth, kind != "none");
        Assert.Equal(expected, sink.Header!.Format);
        Assert.Equal(expected, info.PixelFormat);
        Assert.Equal(depth, info.BitsPerSample);
        Assert.Equal(1, info.Orientation);
        Assert.Equal(1, sink.Header.Orientation);
        Assert.Equal(H, sink.RowsWritten);
    }

    [Theory]
    [MemberData(nameof(Cases))]
    public void Decode_ConvertedToBgra_EqualsTheCurrentDecoder(int colorType, int depth, bool interlaced, string kind)
    {
        var (file, samples, palette, transparency) = Fixture(colorType, depth, interlaced, kind);
        var converted = new MemoryPixelSink();

        Codec.Decode(
            ByteSource.FromMemory(file),
            new DecodeRequest(),
            new ConvertingSink(converted, f => f.SampleType == SampleType.UInt16 ? PixelFormat.Bgra16 : PixelFormat.Bgra8),
            CancellationToken.None
        );

        Assert.Equal(Expected(W, H, depth, colorType, samples, palette, transparency), converted.Pixels);
    }

    [Theory]
    [MemberData(nameof(Cases))]
    public void Decode_NativeThenConverted_EqualsTheCurrentDecoder(int colorType, int depth, bool interlaced, string kind)
    {
        var (file, samples, palette, transparency) = Fixture(colorType, depth, interlaced, kind);
        var native = new MemoryPixelSink();

        Codec.Decode(ByteSource.FromMemory(file), new DecodeRequest(), native, CancellationToken.None);

        PixelFormat from = native.Header!.Format;
        PixelFormat to = from.SampleType == SampleType.UInt16 ? PixelFormat.Bgra16 : PixelFormat.Bgra8;
        int width = native.Header.Extent.Width;
        var converted = new byte[to.MinStride(0, width) * H];
        PixelConverter.ConvertRows(
            from,
            native.Pixels,
            from.MinStride(0, width),
            to,
            converted,
            to.MinStride(0, width),
            width,
            H
        );
        Assert.Equal(Expected(W, H, depth, colorType, samples, palette, transparency), converted);
    }

    [Fact]
    public void Identify_A256MegapixelPng_AllocatesUnderOneMebibyte()
    {
        const int Size = 16_000;
        byte[] icc = [.. Enumerable.Range(0, 20_000).Select(i => (byte)(i * 7))];
        byte[] exif = [.. "MM\0*"u8, .. Enumerable.Range(0, 4_000).Select(i => (byte)i)];
        byte[] xmp =
        [
            .. "<x:xmpmeta xmlns:x=\"adobe:ns:meta/\">"u8,
            .. Enumerable.Repeat((byte)' ', 10_000),
            .. "</x:xmpmeta>"u8,
        ];
        byte[] scanlines = new byte[Size * (1 + ((Size + 7) / 8))];
        byte[] file = PngFixture.File(
            PngFixture.Ihdr(Size, Size, 1, 0),
            PngFixture.Iccp(icc),
            PngFixture.Chunk("eXIf", exif),
            PngFixture.ItxtXmp(xmp),
            PngFixture.Chunk("IDAT", PngFixture.Zlib(scanlines)),
            PngFixture.Iend()
        );
        using IByteSource source = ByteSource.FromMemory(file);
        Codec.Identify(source, DecodeLimits.Default, CancellationToken.None);

        long before = GC.GetAllocatedBytesForCurrentThread();
        ImageInfo info = Codec.Identify(source, DecodeLimits.Default, CancellationToken.None);
        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;

        Assert.True(allocated < 1_048_576, $"Identify allocated {allocated} bytes.");
        Assert.Equal(Size, info.Width);
        Assert.Equal(Size, info.Height);
        Assert.Equal(PixelFormat.Gray8, info.PixelFormat);
        Assert.Equal(1, info.BitsPerSample);
        Assert.Equal(1, info.FrameCount);
        Assert.Equal(1, info.Orientation);
        Assert.Equal(icc, info.IccProfile);
        Assert.Equal(exif, info.Exif);
        Assert.Equal(xmp, info.Xmp);
    }

    [Theory]
    [InlineData(65_536, 1)]
    [InlineData(1, 65_536)]
    [InlineData(20_000, 20_000)]
    public void DeclaredSizeOverTheLimits_FailsBeforeAllocating(int width, int height)
    {
        byte[] file = PngFixture.File(
            PngFixture.Ihdr(width, height, 8, 0),
            PngFixture.Chunk("IDAT", PngFixture.Zlib(new byte[64])),
            PngFixture.Iend()
        );
        int largest = 0;
        CodecBuffers.AcquiredForTests = length => largest = Math.Max(largest, length);
        try
        {
            Assert.Throws<ImageLimitExceededException>(() =>
                Codec.Identify(ByteSource.FromMemory(file), DecodeLimits.Default, CancellationToken.None)
            );
            Assert.Throws<ImageLimitExceededException>(() =>
                Codec.Decode(ByteSource.FromMemory(file), new DecodeRequest(), new MemoryPixelSink(), CancellationToken.None)
            );
        }
        finally
        {
            CodecBuffers.AcquiredForTests = null;
        }

        Assert.True(largest <= 64 * 1024, $"A buffer of {largest} bytes was acquired.");
    }

    // 4096 x 4096 RGBA16 inflates to 134,221,824 bytes, inside every axis and pixel limit.
    [Fact]
    public void DecompressedSizeOverTheLimit_FailsBeforeAllocating()
    {
        byte[] file = PngFixture.File(
            PngFixture.Ihdr(4096, 4096, 16, 6),
            PngFixture.Chunk("IDAT", PngFixture.Zlib(new byte[64])),
            PngFixture.Iend()
        );
        var request = new DecodeRequest { Limits = DecodeLimits.Default with { MaxDecompressedBytes = 134_221_823 } };
        int largest = 0;
        CodecBuffers.AcquiredForTests = length => largest = Math.Max(largest, length);
        try
        {
            Assert.Throws<ImageLimitExceededException>(() =>
                Codec.Decode(ByteSource.FromMemory(file), request, new MemoryPixelSink(), CancellationToken.None)
            );
        }
        finally
        {
            CodecBuffers.AcquiredForTests = null;
        }

        Assert.True(largest <= 64 * 1024, $"A buffer of {largest} bytes was acquired.");
    }

    // 16000 x 16000 RGB16 is inside the default limits, but 64 bytes of deflate can never inflate to 1.5 GB: the
    // decode is refused before the sink allocates for the declared size.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ImageDataTooSmallForTheDeclaredSize_FailsBeforeTheSinkBegins(bool interlaced)
    {
        byte[] file = PngFixture.File(
            PngFixture.Ihdr(16_000, 16_000, 16, 2, interlaced: interlaced),
            PngFixture.Chunk("IDAT", PngFixture.Zlib(new byte[64])),
            PngFixture.Iend()
        );
        var sink = new MemoryPixelSink();
        int largest = 0;
        CodecBuffers.AcquiredForTests = length => largest = Math.Max(largest, length);
        try
        {
            Assert.Throws<MalformedFileException>(() =>
                Codec.Decode(ByteSource.FromMemory(file), new DecodeRequest(), sink, CancellationToken.None)
            );
        }
        finally
        {
            CodecBuffers.AcquiredForTests = null;
        }

        Assert.Null(sink.Header);
        Assert.True(largest <= 64 * 1024, $"A buffer of {largest} bytes was acquired.");
    }

    // A zlib stream whose header sets FDICT (a preset dictionary, which PNG forbids), followed by a dictionary id and
    // the original deflate data. zlib stops at the header and asks for the dictionary.
    private static byte[] WithPresetDictionary(byte[] zlib) => [0x78, 0x20, 0, 0, 0, 1, .. zlib.AsSpan(2)];

    [Fact]
    public void A_preset_dictionary_in_the_image_data_is_refused()
    {
        byte[] file = PngFixture.File(
            PngFixture.Ihdr(4, 4, 8, 6),
            PngFixture.Chunk("IDAT", WithPresetDictionary(PngFixture.Zlib(new byte[4 * (1 + 16)]))),
            PngFixture.Iend()
        );

        Assert.Throws<MalformedFileException>(() =>
            Codec.Decode(ByteSource.FromMemory(file), new DecodeRequest(), new MemoryPixelSink(), CancellationToken.None)
        );
    }

    [Fact]
    public void A_preset_dictionary_in_a_profile_drops_the_profile()
    {
        byte[] profile = [.. Enumerable.Range(0, 300).Select(i => (byte)i)];
        byte[] file = PngFixture.File(
            PngFixture.Ihdr(4, 4, 8, 6),
            PngFixture.Chunk("iCCP", [.. "icc"u8, 0, 0, .. WithPresetDictionary(PngFixture.Zlib(profile))]),
            PngFixture.Chunk("IDAT", PngFixture.Zlib(new byte[4 * (1 + 16)])),
            PngFixture.Iend()
        );

        ImageInfo identified = Codec.Identify(ByteSource.FromMemory(file), DecodeLimits.Default, CancellationToken.None);
        ImageInfo decoded = Codec.Decode(
            ByteSource.FromMemory(file),
            new DecodeRequest(),
            new MemoryPixelSink(),
            CancellationToken.None
        );

        Assert.Null(identified.IccProfile);
        Assert.Null(decoded.IccProfile);
    }

    [Fact]
    public void A_preset_dictionary_split_across_image_data_chunks_is_refused()
    {
        byte[] zlib = WithPresetDictionary(PngFixture.Zlib(new byte[4 * (1 + 16)]));
        byte[] file = PngFixture.File(
            PngFixture.Ihdr(4, 4, 8, 6),
            PngFixture.Chunk("IDAT", zlib[..1]),
            PngFixture.Chunk("IDAT", zlib[1..]),
            PngFixture.Iend()
        );

        Assert.Throws<MalformedFileException>(() =>
            Codec.Decode(ByteSource.FromMemory(file), new DecodeRequest(), new MemoryPixelSink(), CancellationToken.None)
        );
    }

    // The image data is cut off halfway down: a region in the top rows still decodes because the codec stops after
    // the region's last row, while a full decode reaches the cut.
    [Fact]
    public void ARegionAboveTruncatedImageData_DecodesWithoutReadingFurther()
    {
        const int width = 64;
        const int height = 2000;
        var raw = new byte[height * (1 + (width * 4))];
        new Random(7).NextBytes(raw);
        for (int y = 0; y < height; y++)
            raw[y * (1 + (width * 4))] = 0;
        byte[] compressed = PngFixture.Zlib(raw);
        byte[] file = PngFixture.File(
            PngFixture.Ihdr(width, height, 8, 6),
            PngFixture.Chunk("IDAT", compressed[..(compressed.Length / 2)]),
            PngFixture.Iend()
        );

        IImageCodec codec = Codec;
        using global::Darkraise.Imaging.Pixels.PixelBuffer region = codec.DecodeRegion(
            ByteSource.FromMemory(file),
            0,
            new global::Darkraise.Imaging.Primitives.RectI(0, 0, width, 10),
            DecodeLimits.Default,
            CancellationToken.None
        );
        Assert.Equal(raw.AsSpan(1, width * 4).ToArray(), region.GetRow(0, 0).ToArray());
        Assert.Throws<MalformedFileException>(() =>
            Codec.Decode(ByteSource.FromMemory(file), new DecodeRequest(), new MemoryPixelSink(), CancellationToken.None)
        );
    }

    [Fact]
    public void Sniff_IsContentOnly()
    {
        Assert.True(Codec.Sniff(PngFixture.Signature));
        Assert.False(Codec.Sniff(PngFixture.Signature.AsSpan(0, 7)));
        Assert.False(Codec.Sniff([0xFF, 0xD8, 0xFF, 0xE0, 0x00, 0x10, 0x4A, 0x46]));
    }

    private static PixelFormat ExpectedFormat(int colorType, int depth, bool transparency) =>
        (colorType, depth == 16, transparency) switch
        {
            (0, false, false) => PixelFormat.Gray8,
            (0, true, false) => PixelFormat.Gray16,
            (0, false, true) => PixelFormat.GrayAlpha8,
            (0, true, true) => PixelFormat.GrayAlpha16,
            (2, false, false) => PixelFormat.Rgb8,
            (2, true, false) => PixelFormat.Rgb16,
            (2, false, true) => PixelFormat.Rgba8,
            (2, true, true) => PixelFormat.Rgba16,
            (3, _, false) => PixelFormat.Rgb8,
            (3, _, true) => PixelFormat.Rgba8,
            (4, false, _) => PixelFormat.GrayAlpha8,
            (4, true, _) => PixelFormat.GrayAlpha16,
            (_, false, _) => PixelFormat.Rgba8,
            _ => PixelFormat.Rgba16,
        };

    private static IByteSource Source(int colorType, int depth, bool interlaced, string kind) =>
        ByteSource.FromMemory(Fixture(colorType, depth, interlaced, kind).File);

    private static (byte[] File, int[] Samples, byte[]? Palette, byte[]? Transparency) Fixture(
        int colorType,
        int depth,
        bool interlaced,
        string kind
    )
    {
        int[] samples = PngFixture.Samples(W, H, depth, colorType);
        byte[]? palette = PngFixture.PaletteFor(colorType, depth);
        byte[]? transparency = kind == "none" ? null : PngFixture.Transparency(colorType, kind, samples, palette);
        byte[] file = PngFixture.Encode(
            W,
            H,
            depth,
            colorType,
            interlaced,
            samples,
            palette: palette,
            transparency: transparency
        );
        return (file, samples, palette, transparency);
    }

    [Theory]
    [InlineData(70_000, 70_000, typeof(ImageLimitExceededException))]
    [InlineData(4_000, 4_000, typeof(MalformedFileException))]
    public void A_refused_size_reads_no_image_data(int width, int height, Type refusal)
    {
        byte[] file = PngFixture.File(
            PngFixture.Ihdr(width, height, 8, 6),
            PngFixture.Chunk("IDAT", new byte[1_000]),
            PngFixture.Iend()
        );
        var source = new RecordingSource(file);

        Assert.Throws(refusal, () => Codec.Decode(source, new DecodeRequest(), new MemoryPixelSink(), CancellationToken.None));

        var payloads = IdatPayloads(file);
        Assert.DoesNotContain(
            source.Reads,
            read =>
                payloads.Any(payload =>
                    read.Offset < payload.Offset + payload.Length && payload.Offset < read.Offset + read.Length
                )
        );
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_bad_IDAT_CRC_is_refused_before_the_sink_begins(bool emptyChunk)
    {
        byte[] valid = PngFixture.Encode(W, H, 8, 6, false, PngFixture.Samples(W, H, 8, 6));
        var (idatOffset, idatLength) = IdatPayloads(valid)[0];
        byte[] file;
        if (emptyChunk)
        {
            int chunkStart = (int)idatOffset - 8;
            file = [.. valid.AsSpan(0, chunkStart), .. PngFixture.ChunkWithBadCrc("IDAT", []), .. valid.AsSpan(chunkStart)];
        }
        else
        {
            file = (byte[])valid.Clone();
            file[idatOffset + idatLength] ^= 0x01;
        }
        var sink = new MemoryPixelSink();

        var refused = Assert.Throws<MalformedFileException>(() =>
            Codec.Decode(ByteSource.FromMemory(file), new DecodeRequest(), sink, CancellationToken.None)
        );

        Assert.Equal("The PNG IDAT chunk fails its CRC check.", refused.Message);
        Assert.Null(sink.Header);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(64)]
    public void Cancelling_during_the_CRC_pass_stops_before_the_sink(int segments)
    {
        const int DataBytes = 4 * 1024 * 1024;
        var data = new byte[DataBytes];
        new Random(5).NextBytes(data);
        int segment = DataBytes / segments;
        byte[] file = PngFixture.File([
            PngFixture.Ihdr(1024, 1024, 8, 6),
            .. Enumerable.Range(0, segments).Select(i => PngFixture.Chunk("IDAT", data[(i * segment)..((i + 1) * segment)])),
            PngFixture.Iend(),
        ]);
        using var cts = new CancellationTokenSource();
        var source = new CancelPastPayload(file, IdatPayloads(file), 2 * 1024 * 1024, cts);
        var sink = new MemoryPixelSink();

        Assert.ThrowsAny<OperationCanceledException>(() => Codec.Decode(source, new DecodeRequest(), sink, cts.Token));

        Assert.Null(sink.Header);
        Assert.True(
            source.FurthestPayloadByte <= (3 * 1024 * 1024) + 65_536,
            $"read {source.FurthestPayloadByte} bytes of image data"
        );
    }

    // The IDAT payloads of a well-formed file, as (offset, length) ranges.
    private static List<(long Offset, int Length)> IdatPayloads(byte[] file)
    {
        var payloads = new List<(long Offset, int Length)>();
        for (int pos = 8; pos + 12 <= file.Length; )
        {
            int length = System.Buffers.Binary.BinaryPrimitives.ReadInt32BigEndian(file.AsSpan(pos));
            if (file.AsSpan(pos + 4, 4).SequenceEqual("IDAT"u8))
                payloads.Add((pos + 8, length));
            pos += 12 + length;
        }
        return payloads;
    }

    private sealed class RecordingSource(byte[] file) : IByteSource
    {
        private readonly IByteSource _inner = ByteSource.FromMemory(file);

        public List<(long Offset, int Length)> Reads { get; } = [];

        public long Length => _inner.Length;

        public int ReadAt(long offset, Span<byte> destination)
        {
            Reads.Add((offset, destination.Length));
            return _inner.ReadAt(offset, destination);
        }

        public void Dispose() => _inner.Dispose();
    }

    // Cancels once a read reaches past the given count of image-data bytes, counted across IDAT segments.
    private sealed class CancelPastPayload(
        byte[] file,
        List<(long Offset, int Length)> payloads,
        long cancelPast,
        CancellationTokenSource cts
    ) : IByteSource
    {
        private readonly IByteSource _inner = ByteSource.FromMemory(file);

        public long FurthestPayloadByte { get; private set; }

        public long Length => _inner.Length;

        public int ReadAt(long offset, Span<byte> destination)
        {
            long before = 0;
            foreach (var (start, length) in payloads)
            {
                long end = Math.Min(offset + destination.Length, start + length);
                if (offset < start + length && start < offset + destination.Length)
                    FurthestPayloadByte = Math.Max(FurthestPayloadByte, before + (end - start));
                before += length;
            }
            if (FurthestPayloadByte > cancelPast)
                cts.Cancel();
            return _inner.ReadAt(offset, destination);
        }

        public void Dispose() => _inner.Dispose();
    }

    // Passes 1 to 5 of a 512 x 6,000 RGBA8 image hold 3,077,250 filtered bytes; pass 6 is 3,000 rows of 1,025.
    // Incompressible samples keep image-data offsets within a fraction of a percent of filtered-stream offsets.
    [Fact]
    public void Cancelling_inside_an_Adam7_pass_stops_within_the_pass()
    {
        const int Width = 512;
        const int Height = 6_000;
        const long PassSixStart = 3_077_250;
        const int PassSixRowBytes = 1_025;
        var random = new Random(11);
        int[] samples = new int[Width * Height * 4];
        for (int i = 0; i < samples.Length; i++)
            samples[i] = random.Next(256);
        byte[] file = PngFixture.Encode(Width, Height, 8, 6, interlaced: true, samples);
        using var cts = new CancellationTokenSource();
        var source = new CancelPastPayloadOnceArmed(file, IdatPayloads(file), PassSixStart + (1_000L * PassSixRowBytes), cts);
        var sink = new ArmingSink(() => source.Armed = true);

        Assert.ThrowsAny<OperationCanceledException>(() => Codec.Decode(source, new DecodeRequest(), sink, cts.Token));

        Assert.True(source.Armed);
        Assert.Equal(0, sink.WriteRowsCalls);
        Assert.True(
            source.RequestedAfterCancel < (256L * PassSixRowBytes) + 65_536,
            $"{source.RequestedAfterCancel} bytes were requested after the cancel."
        );
    }

    private sealed class ArmingSink(Action begin) : IPixelSink
    {
        public int WriteRowsCalls { get; private set; }

        public void Begin(ImageHeader header) => begin();

        public void WriteRows(int plane, int y, int rowCount, ReadOnlySpan<byte> rows, int stride) => WriteRowsCalls++;
    }

    // Once armed, cancels when a read reaches past the given count of image-data bytes, counted across IDAT segments,
    // and from then on counts the bytes each read requests.
    private sealed class CancelPastPayloadOnceArmed(
        byte[] file,
        List<(long Offset, int Length)> payloads,
        long cancelPast,
        CancellationTokenSource cts
    ) : IByteSource
    {
        private readonly IByteSource _inner = ByteSource.FromMemory(file);

        public bool Armed { get; set; }

        public long RequestedAfterCancel { get; private set; }

        public long Length => _inner.Length;

        public int ReadAt(long offset, Span<byte> destination)
        {
            if (cts.IsCancellationRequested)
            {
                RequestedAfterCancel += destination.Length;
            }
            else if (Armed)
            {
                long before = 0;
                foreach (var (start, length) in payloads)
                {
                    long end = Math.Min(offset + destination.Length, start + length);
                    if (offset < start + length && start < offset + destination.Length && before + (end - start) > cancelPast)
                        cts.Cancel();
                    before += length;
                }
            }
            return _inner.ReadAt(offset, destination);
        }

        public void Dispose() => _inner.Dispose();
    }
}
