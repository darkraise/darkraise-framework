using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Codecs.Png;
using Darkraise.Imaging.Pixels;
using Darkraise.IO;
using Xunit;

namespace Darkraise.Imaging.Tests.Codecs.Png;

public sealed class ApngChunkWalkTests
{
    private static readonly PngCodec Codec = new();

    public static TheoryData<string> Defects =>
        [
            "position",
            "length-fctl",
            "length-fdat",
            "crc-actl",
            "crc-fctl",
            "range-field",
            "range-region",
            "range-frame0",
            "range-op",
            "sequence",
            "count-over",
            "count-under",
            "data-missing",
        ];

    // A 2x2 RGB8 APNG of three frames with IDAT as frame 0, delays 1/0, 1/3 and 1/256, two plays; `defect` breaks it.
    internal static byte[] Apng(string? defect = null)
    {
        byte[] full = PngStreamBuilder.Rows(new byte[12], 6);
        byte[] small = PngStreamBuilder.Rows(new byte[3], 3);
        var b = new PngStreamBuilder().Ihdr(2, 2, 8, PngColorType.Rgb);
        uint frames = defect switch
        {
            "count-over" => 2,
            "count-under" => 4,
            _ => 3,
        };
        if (defect == "crc-actl")
            b.Actl(frames, 2, crc: 0xDEADBEEF);
        else
            b.Actl(frames, defect == "range-field" ? 0x8000_0000u : 2);
        b.Fctl(defect == "range-frame0" ? 1u : 2, 2, delayNum: 1, delayDen: 0);
        if (defect == "position")
            b.Fctl(2, 2);
        b.Idat(full);
        if (defect == "length-fctl")
            b.Chunk("fcTL", new byte[25]);
        else if (defect == "crc-fctl")
            b.Fctl(2, 2, delayNum: 1, delayDen: 3, crc: 0xDEADBEEF);
        else
            b.Fctl(
                defect == "range-zero" ? 0u : 2,
                2,
                x: defect == "range-region" ? 1u : 0,
                delayNum: 1,
                delayDen: 3,
                dispose: defect == "range-op" ? (byte)3 : (byte)0,
                blend: defect == "range-blend" ? (byte)2 : (byte)0,
                sequence: defect == "sequence" ? 5u : null
            );
        if (defect == "length-fdat")
            b.Chunk("fdAT", new byte[3]);
        else if (defect != "data-missing")
            b.Fdat(full, sequence: defect == "sequence-fdat" ? 9u : null);
        b.Fctl(1, 1, delayNum: 1, delayDen: 256);
        b.Fdat(small);
        return b.Iend().Build();
    }

    [Fact]
    public void Identify_Apng_ReportsFramesDelaysAndCanvasFormat()
    {
        byte[] file = Apng();
        var source = new RecordingSource(file);

        var info = Codec.Identify(source, DecodeLimits.Default, CancellationToken.None);

        Assert.Equal(3, info.FrameCount);
        Assert.NotNull(info.Animation);
        Assert.Equal(2, info.Animation.LoopCount);
        Assert.Equal(
            [TimeSpan.FromTicks(100_000), TimeSpan.FromTicks(3_333_333), TimeSpan.FromTicks(39_063)],
            info.Animation.FrameDelays
        );
        Assert.Equal(PixelFormat.Rgba8, info.PixelFormat);
        Assert.Empty(info.Warnings);
        foreach (var (start, end) in DataPayloads(file))
            Assert.DoesNotContain(source.Reads, r => r.Offset < end && r.Offset + r.Length > start);
    }

    [Fact]
    public void Identify_IdatOutsideAnimation_FrameZeroIsFirstFctl()
    {
        byte[] full = PngStreamBuilder.Rows(new byte[12], 6);
        byte[] file = new PngStreamBuilder()
            .Ihdr(2, 2, 8, PngColorType.Rgb)
            .Actl(2)
            .Idat(full)
            .Fctl(2, 2, delayNum: 1, delayDen: 10)
            .Fdat(full)
            .Fctl(2, 2, delayNum: 2, delayDen: 10)
            .Fdat(full)
            .Iend()
            .Build();

        var info = Codec.Identify(ByteSource.FromMemory(file), DecodeLimits.Default, CancellationToken.None);

        Assert.Equal(2, info.FrameCount);
        Assert.Equal([TimeSpan.FromMilliseconds(100), TimeSpan.FromMilliseconds(200)], info.Animation!.FrameDelays);
        Assert.Empty(info.Warnings);
    }

    [Fact]
    public void Identify_OneFrameAnimation_IsAnimation()
    {
        byte[] file = new PngStreamBuilder()
            .Ihdr(2, 2, 8, PngColorType.Rgb)
            .Actl(1)
            .Fctl(2, 2)
            .Idat(PngStreamBuilder.Rows(new byte[12], 6))
            .Iend()
            .Build();

        var info = Codec.Identify(ByteSource.FromMemory(file), DecodeLimits.Default, CancellationToken.None);

        Assert.Equal(1, info.FrameCount);
        Assert.NotNull(info.Animation);
        Assert.Equal(PixelFormat.Rgba8, info.PixelFormat);
    }

    [Theory]
    [MemberData(nameof(Defects))]
    public void Defect_FallsBackWithOneWarning(string defect)
    {
        var info = Codec.Identify(ByteSource.FromMemory(Apng(defect)), DecodeLimits.Default, CancellationToken.None);

        Assert.Equal(1, info.FrameCount);
        Assert.Null(info.Animation);
        Assert.Equal(PixelFormat.Rgb8, info.PixelFormat);
        var warning = Assert.Single(info.Warnings);
        Assert.Equal("png.animation-ignored", warning.Code);
        Assert.Contains(defect, warning.Message, StringComparison.Ordinal);
        Assert.Matches(@"(at offset|sequence: number) \d+", warning.Message);
    }

    // Rows beyond the defect list: a blend_op of 2, a zero-width frame and an fdAT out of sequence.
    [Theory]
    [InlineData("range-blend", "range-op")]
    [InlineData("range-zero", "range-region")]
    [InlineData("sequence-fdat", "sequence")]
    public void FieldDefect_FallsBackNamingTheDefect(string row, string defect)
    {
        var info = Codec.Identify(ByteSource.FromMemory(Apng(row)), DecodeLimits.Default, CancellationToken.None);

        Assert.Equal(1, info.FrameCount);
        Assert.Null(info.Animation);
        var warning = Assert.Single(info.Warnings);
        Assert.Equal("png.animation-ignored", warning.Code);
        Assert.Contains(defect, warning.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("length-actl")]
    [InlineData("range-field")]
    public void ActlDefect_FallsBackWithOneWarning(string defect)
    {
        var b = new PngStreamBuilder().Ihdr(2, 2, 8, PngColorType.Rgb);
        long actlAt = b.Position;
        if (defect == "length-actl")
            b.Chunk("acTL", new byte[7]);
        else
            b.Actl(0, 2);
        byte[] file = b.Fctl(2, 2).Idat(PngStreamBuilder.Rows(new byte[12], 6)).Iend().Build();

        var info = Codec.Identify(ByteSource.FromMemory(file), DecodeLimits.Default, CancellationToken.None);

        Assert.Equal(1, info.FrameCount);
        Assert.Null(info.Animation);
        Assert.Equal(PixelFormat.Rgb8, info.PixelFormat);
        var warning = Assert.Single(info.Warnings);
        Assert.Equal("png.animation-ignored", warning.Code);
        Assert.Contains(defect, warning.Message, StringComparison.Ordinal);
        Assert.Contains($"at offset {actlAt}", warning.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void FctlLength64MiB_FallsBackWithoutAllocating()
    {
        // The broken length swallows the rest of the file, so the still image must come before it.
        byte[] file = new PngStreamBuilder()
            .Ihdr(1, 1, 8, PngColorType.Gray)
            .Actl(1)
            .Idat(PngStreamBuilder.Rows(new byte[1], 1))
            .Chunk("fcTL", new byte[26], length: 67_108_864)
            .Build();
        long largest = 0;

        ImageInfo info;
        AllocationHook.Requested = bytes => largest = Math.Max(largest, bytes);
        try
        {
            info = Codec.Identify(ByteSource.FromMemory(file), DecodeLimits.Default, CancellationToken.None);
        }
        finally
        {
            AllocationHook.Requested = null;
        }

        Assert.Null(info.Animation);
        Assert.Contains("length-fctl", Assert.Single(info.Warnings).Message, StringComparison.Ordinal);
        Assert.True(largest < 1024, $"largest allocation {largest}");
    }

    [Fact]
    public void NumFramesOverMaxFrames_IsLimitException()
    {
        var limits = DecodeLimits.Default with { MaxFrames = 64 };
        byte[] over = new PngStreamBuilder().Ihdr(2, 2, 8, PngColorType.Rgb).Actl(65).Build();
        long largest = 0;
        AllocationHook.Requested = bytes => largest = Math.Max(largest, bytes);
        try
        {
            Assert.Throws<ImageLimitExceededException>(() => Codec.Identify(ByteSource.FromMemory(over), limits, default));
        }
        finally
        {
            AllocationHook.Requested = null;
        }
        Assert.True(largest < 64, $"largest allocation {largest}");

        byte[] badCrc = new PngStreamBuilder()
            .Ihdr(2, 2, 8, PngColorType.Rgb)
            .Actl(1_000_000_000, crc: 0xDEADBEEF)
            .Idat(PngStreamBuilder.Rows(new byte[12], 6))
            .Iend()
            .Build();
        var info = Codec.Identify(ByteSource.FromMemory(badCrc), limits, CancellationToken.None);
        Assert.Contains("crc-actl", Assert.Single(info.Warnings).Message, StringComparison.Ordinal);
    }

    [Fact]
    public void ManyTinyIdatChunks_HeapProportionalToFrames()
    {
        byte[] stream = PaddedZlib([0, 0x7F], emptyBlocks: 10_000);
        var split = new PngStreamBuilder().Ihdr(1, 1, 8, PngColorType.Gray);
        for (int i = 0; i < stream.Length; i++)
            split.Idat(stream.AsSpan(i, 1));
        byte[] file = split.Iend().Build();
        byte[] whole = new PngStreamBuilder()
            .Ihdr(1, 1, 8, PngColorType.Gray)
            .Idat(PngStreamBuilder.Rows([0x7F], 1))
            .Iend()
            .Build();
        long largest = 0;
        int reports = 0;
        long allocated;

        AllocationHook.Requested = bytes =>
        {
            reports++;
            largest = Math.Max(largest, bytes);
        };
        try
        {
            long before = GC.GetAllocatedBytesForCurrentThread();
            PngChunkReader.Read(ByteSource.FromMemory(file));
            allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        }
        finally
        {
            AllocationHook.Requested = null;
        }

        Assert.True(stream.Length >= 50_000, $"only {stream.Length} chunks");
        Assert.True(reports > 0, "the walk allocated its kept bodies outside AllocationHook");
        Assert.True(largest < 100_000, $"largest allocation {largest}");
        Assert.True(allocated < 100_000, $"the walk allocated {allocated} bytes for {stream.Length} chunks");
        var registry = new CodecRegistryBuilder().Add(Codec).Build();
        using var a = registry.DecodeToBuffer(ByteSource.FromMemory(file));
        using var b = registry.DecodeToBuffer(ByteSource.FromMemory(whole));
        Assert.Equal(b.GetRow(0, 0).ToArray(), a.GetRow(0, 0).ToArray());
    }

    // A zlib stream of `emptyBlocks` empty stored blocks (5 bytes each) and then one final stored block of `raw`.
    private static byte[] PaddedZlib(byte[] raw, int emptyBlocks)
    {
        var bytes = new List<byte> { 0x78, 0x01 };
        for (int i = 0; i < emptyBlocks; i++)
            bytes.AddRange([0x00, 0x00, 0x00, 0xFF, 0xFF]);
        bytes.AddRange([0x01, (byte)raw.Length, (byte)(raw.Length >> 8), (byte)~raw.Length, (byte)(~raw.Length >> 8)]);
        bytes.AddRange(raw);
        uint a = 1,
            b = 0;
        foreach (byte v in raw)
        {
            a = (a + v) % 65521;
            b = (b + a) % 65521;
        }
        uint adler = (b << 16) | a;
        bytes.AddRange([(byte)(adler >> 24), (byte)(adler >> 16), (byte)(adler >> 8), (byte)adler]);
        return [.. bytes];
    }

    // The payload ranges no Identify may read: every IDAT body and every fdAT body after its sequence number.
    private static IEnumerable<(long Start, long End)> DataPayloads(byte[] file)
    {
        for (long pos = 8; pos + 12 <= file.Length; )
        {
            int length = System.Buffers.Binary.BinaryPrimitives.ReadInt32BigEndian(file.AsSpan((int)pos));
            string type = System.Text.Encoding.ASCII.GetString(file, (int)pos + 4, 4);
            if (type == "IDAT")
                yield return (pos + 8, pos + 8 + length);
            else if (type == "fdAT")
                yield return (pos + 12, pos + 8 + length);
            pos += 12L + length;
        }
    }

    private sealed class RecordingSource(byte[] data) : IByteSource
    {
        private readonly IByteSource _inner = ByteSource.FromMemory(data);

        public List<(long Offset, int Length)> Reads { get; } = [];

        public long Length => _inner.Length;

        public int ReadAt(long offset, Span<byte> destination)
        {
            Reads.Add((offset, destination.Length));
            return _inner.ReadAt(offset, destination);
        }

        public void Dispose() => _inner.Dispose();
    }
}
