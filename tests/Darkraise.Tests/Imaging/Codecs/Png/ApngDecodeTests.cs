using System.Buffers.Binary;
using System.Runtime.InteropServices;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Codecs.Png;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Pixels;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Testing;
using Darkraise.Imaging.Tiles;
using Darkraise.IO;
using Xunit;
using RectI = Darkraise.Imaging.Primitives.RectI;

namespace Darkraise.Imaging.Tests.Codecs.Png;

public sealed class ApngDecodeTests
{
    private static readonly PngCodec Codec = new();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    // Rows of `width` copies of `pixel` (RGBA at `depth`, 16-bit big-endian), filtered and deflated.
    private static byte[] Solid(int width, int height, int depth, int[] pixel)
    {
        int bytes = depth / 8;
        var raw = new byte[width * height * 4 * bytes];
        for (int at = 0; at < raw.Length; at += 4 * bytes)
        for (int c = 0; c < 4; c++)
        {
            if (bytes == 2)
                BinaryPrimitives.WriteUInt16BigEndian(raw.AsSpan(at + (2 * c)), (ushort)pixel[c]);
            else
                raw[at + c] = (byte)pixel[c];
        }
        return PngStreamBuilder.Rows(raw, width * 4 * bytes);
    }

    public static TheoryData<int, byte, byte, byte> DisposeBlendCases()
    {
        var data = new TheoryData<int, byte, byte, byte>();
        foreach (int depth in new[] { 8, 16 })
        {
            for (byte dispose = 0; dispose < 3; dispose++)
            for (byte blend = 0; blend < 2; blend++)
                data.Add(depth, 0, dispose, blend);
            data.Add(depth, 2, 0, 0);
        }
        return data;
    }

    // Frame 0 fills the 4x4 canvas with D; frame 1 puts S at (1,1) 2x2; frame 2 puts K at (0,0).
    [Theory]
    [MemberData(nameof(DisposeBlendCases))]
    public void DisposeBlend_HandComputed(int depth, byte frame0Dispose, byte dispose, byte blend)
    {
        bool wide = depth == 16;
        int[] d = wide ? [2570, 5140, 7710, 51400] : [10, 20, 30, 200];
        int[] s = wide ? [51400, 25700, 12850, 32896] : [200, 100, 50, 128];
        int[] b = wide ? [30030, 16702, 10600, 58495] : [116, 64, 41, 227];
        int[] k = wide ? [0, 0, 0, 65535] : [0, 0, 0, 255];
        int[] clear = [0, 0, 0, 0];
        byte[] file = new PngStreamBuilder()
            .Ihdr(4, 4, depth, PngColorType.Rgba)
            .Actl(3)
            .Fctl(4, 4, dispose: frame0Dispose)
            .Idat(Solid(4, 4, depth, d))
            .Fctl(2, 2, 1, 1, dispose: dispose, blend: blend)
            .Fdat(Solid(2, 2, depth, s))
            .Fctl(1, 1)
            .Fdat(Solid(1, 1, depth, k))
            .Iend()
            .Build();
        var frames = new Frames();

        Codec.DecodeFrames(ByteSource.FromMemory(file), new DecodeRequest(), frames, Ct);

        static bool Inside(int x, int y) => x is 1 or 2 && y is 1 or 2;
        int[] frame1Inside = blend == 1 ? b : s;
        int[] outside1 = frame0Dispose == 2 ? clear : d;
        int[] inside2 = dispose switch
        {
            0 => frame1Inside,
            1 => clear,
            _ => outside1,
        };
        Assert.Equal(3, frames.Delivered.Count);
        for (int y = 0; y < 4; y++)
        for (int x = 0; x < 4; x++)
        {
            Assert.Equal(d, Pixel(frames.Delivered[0], x, y, wide));
            Assert.Equal(Inside(x, y) ? frame1Inside : outside1, Pixel(frames.Delivered[1], x, y, wide));
            int[] want =
                x == 0 && y == 0 ? k
                : Inside(x, y) ? inside2
                : outside1;
            Assert.Equal(want, Pixel(frames.Delivered[2], x, y, wide));
        }
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    public void Decode_FrameN_EqualsNthOfDecodeFrames(int n)
    {
        byte[] file = ThreeFrames(16, dispose: 2, blend: 1);
        var frames = new Frames();
        Codec.DecodeFrames(ByteSource.FromMemory(file), new DecodeRequest(), frames, Ct);
        var sink = new MemoryPixelSink();

        Codec.Decode(ByteSource.FromMemory(file), new DecodeRequest { Frame = n }, sink, Ct);

        Assert.Equal(frames.Delivered[n].Header, sink.Header);
        Assert.Equal(frames.Delivered[n].Pixels, sink.Pixels);
    }

    [Fact]
    public void DecodeFrames_FromFrameTwo_SinkStopsAtThree()
    {
        byte[] file = Tall(frames: 5, height: 300);
        var log = new List<string>();
        var stopping = new LoggingFrames(log, stopAt: 3);

        Codec.DecodeFrames(ByteSource.FromMemory(file), new DecodeRequest { Frame = 2 }, stopping, Ct);

        Assert.Equal(
            [
                "begin 2",
                "header 2",
                $"rows 2 0 {PngCodec.BandRows}",
                $"rows 2 {PngCodec.BandRows} {300 - PngCodec.BandRows}",
                "begin 3",
            ],
            log
        );
    }

    [Fact]
    public void DecodeFrames_Region_CropsEveryFrame()
    {
        var region = new RectI(1, 1, 2, 2);
        var full = new Frames();
        var cropped = new Frames();
        byte[] small = ThreeFrames(8, dispose: 0, blend: 1);
        Codec.DecodeFrames(ByteSource.FromMemory(small), new DecodeRequest(), full, Ct);
        Codec.DecodeFrames(ByteSource.FromMemory(small), new DecodeRequest { Region = region }, cropped, Ct);
        Assert.Equal(3, cropped.Delivered.Count);
        for (int i = 0; i < 3; i++)
        {
            Assert.Equal(region, cropped.Delivered[i].Header!.Extent);
            Assert.Equal(new SizeI(4, 4), cropped.Delivered[i].Header!.Size);
            for (int y = 0; y < 2; y++)
            for (int x = 0; x < 2; x++)
                Assert.Equal(full.Delivered[i].Pixel8At(x + 1, y + 1), cropped.Delivered[i].Pixel8At(x, y));
        }
    }

    [Fact]
    public void IdatOutsideAnimation_DeliversFctlFramesOnly()
    {
        int[] red = [255, 0, 0, 255];
        int[] green = [0, 255, 0, 255];
        int[] blue = [0, 0, 255, 255];
        byte[] file = new PngStreamBuilder()
            .Ihdr(2, 2, 8, PngColorType.Rgba)
            .Actl(2)
            .Idat(Solid(2, 2, 8, red))
            .Fctl(2, 2, delayNum: 1, delayDen: 10)
            .Fdat(Solid(2, 2, 8, green))
            .Fctl(1, 1, 1, 1, delayNum: 2, delayDen: 10)
            .Fdat(Solid(1, 1, 8, blue))
            .Iend()
            .Build();
        var frames = new Frames();

        ImageInfo info = Codec.DecodeFrames(ByteSource.FromMemory(file), new DecodeRequest(), frames, Ct);

        Assert.Equal(2, info.FrameCount);
        Assert.Equal([0, 1], frames.Indices);
        Assert.Equal([TimeSpan.FromMilliseconds(100), TimeSpan.FromMilliseconds(200)], frames.Delays);
        Assert.Equal(green, Pixel(frames.Delivered[0], 0, 0, wide: false));
        Assert.Equal(green, Pixel(frames.Delivered[1], 0, 0, wide: false));
        Assert.Equal(blue, Pixel(frames.Delivered[1], 1, 1, wide: false));
    }

    public static TheoryData<string> Corruptions => ["crc", "zlib"];

    [Theory]
    [MemberData(nameof(Corruptions))]
    public void FrameThreeCorrupt_EarlierFramesDecode(string corruption)
    {
        var b = new PngStreamBuilder().Ihdr(2, 2, 8, PngColorType.Rgba).Actl(5).Fctl(2, 2).Idat(Solid(2, 2, 8, [1, 2, 3, 4]));
        for (int i = 1; i < 5; i++)
        {
            b.Fctl(2, 2);
            byte[] data = Solid(2, 2, 8, [i, i, i, 255]);
            if (i == 3 && corruption == "crc")
                b.Fdat(data, crc: 0xDEADBEEF);
            else if (i == 3)
                b.Fdat([0x78, 0x9C, 0x07, 0xFF, 0xFF, 0xFF]);
            else
                b.Fdat(data);
        }
        byte[] file = b.Iend().Build();

        for (int frame = 0; frame < 3; frame++)
            Codec.Decode(ByteSource.FromMemory(file), new DecodeRequest { Frame = frame }, new MemoryPixelSink(), Ct);
        foreach (int frame in new[] { 3, 4 })
        {
            Assert.Throws<MalformedFileException>(() =>
                Codec.Decode(ByteSource.FromMemory(file), new DecodeRequest { Frame = frame }, new MemoryPixelSink(), Ct)
            );
        }
        var frames = new Frames();
        Assert.Throws<MalformedFileException>(() =>
            Codec.DecodeFrames(ByteSource.FromMemory(file), new DecodeRequest(), frames, Ct)
        );
        Assert.Equal(3, frames.Delivered.Count(f => f.RowsWritten == 2));
    }

    public static TheoryData<string> LimitCases => ["raw-sum", "canvas-previous-adam7", "canvas-max-length", "canvas-wide"];

    [Theory]
    [MemberData(nameof(LimitCases))]
    public void Limits(string name)
    {
        switch (name)
        {
            case "raw-sum":
            {
                // Each 64x64 RGBA8 frame inflates to 64 * 257 = 16,448 bytes; the canvas is 16,384.
                byte[] file = FullFrames(64, 64, frames: 3, dispose: 0, interlaced: false);
                var limits = new DecodeLimits { MaxDecompressedBytes = 20_000 };
                Codec.Identify(ByteSource.FromMemory(file), limits, Ct);
                Codec.Decode(ByteSource.FromMemory(file), new DecodeRequest { Limits = limits }, new MemoryPixelSink(), Ct);
                Assert.Throws<ImageLimitExceededException>(() =>
                    Codec.Decode(
                        ByteSource.FromMemory(file),
                        new DecodeRequest { Frame = 1, Limits = limits },
                        new MemoryPixelSink(),
                        Ct
                    )
                );
                break;
            }
            case "canvas-previous-adam7":
            {
                // Canvas 16,384 bytes, doubled for PREVIOUS, plus the Adam7 even rows (32 x 256 = 8,192) is 40,960.
                var limits = new DecodeLimits { MaxDecompressedBytes = 40_000 };
                byte[] keep = FullFrames(64, 64, frames: 2, dispose: 0, interlaced: true);
                byte[] previous = FullFrames(64, 64, frames: 2, dispose: 2, interlaced: true);
                Codec.Decode(ByteSource.FromMemory(keep), new DecodeRequest { Limits = limits }, new MemoryPixelSink(), Ct);
                Codec.Identify(ByteSource.FromMemory(previous), limits, Ct);
                Assert.Throws<ImageLimitExceededException>(() =>
                    Codec.Decode(
                        ByteSource.FromMemory(previous),
                        new DecodeRequest { Limits = limits },
                        new MemoryPixelSink(),
                        Ct
                    )
                );
                break;
            }
            default:
            {
                // A 32768 x 16385 RGBA16 canvas needs 4,295,229,440 bytes, past Array.MaxLength; a 2^28-wide RGBA16 row
                // alone needs 2^31 bytes, past int.MaxValue.
                var (width, height) = name == "canvas-wide" ? (1 << 28, 1) : (32768, 16385);
                byte[] tiny = PngStreamBuilder.Zlib(new byte[9]);
                byte[] file = new PngStreamBuilder()
                    .Ihdr(width, height, 16, PngColorType.Rgba)
                    .Actl(1)
                    .Fctl((uint)width, (uint)height)
                    .Idat(tiny)
                    .Iend()
                    .Build();
                var limits = new DecodeLimits
                {
                    MaxWidth = int.MaxValue,
                    MaxPixels = long.MaxValue,
                    MaxDecompressedBytes = long.MaxValue,
                };
                long largest = 0;
                AllocationHook.Requested = bytes => largest = Math.Max(largest, bytes);
                try
                {
                    Codec.Identify(ByteSource.FromMemory(file), limits, Ct);
                    Assert.Throws<ImageLimitExceededException>(() =>
                        Codec.Decode(
                            ByteSource.FromMemory(file),
                            new DecodeRequest { Limits = limits },
                            new MemoryPixelSink(),
                            Ct
                        )
                    );
                }
                finally
                {
                    AllocationHook.Requested = null;
                }
                Assert.True(largest < 1024 * 1024, $"A request of {largest} bytes.");
                break;
            }
        }
    }

    [Fact]
    public void Limits_LongAnimation_IdentifiesAndOpensFrameZero()
    {
        // 500 frames of 16 x 65 = 1,040 raw bytes each sum to 520,000.
        byte[] file = FullFrames(16, 16, frames: 500, dispose: 0, interlaced: false);
        var limits = new DecodeLimits { MaxDecompressedBytes = 100_000 };

        ImageInfo info = Codec.Identify(ByteSource.FromMemory(file), limits, Ct);
        Codec.Decode(ByteSource.FromMemory(file), new DecodeRequest { Limits = limits }, new MemoryPixelSink(), Ct);

        Assert.Equal(500, info.FrameCount);
        Assert.Throws<ImageLimitExceededException>(() =>
            Codec.Decode(
                ByteSource.FromMemory(file),
                new DecodeRequest { Frame = 499, Limits = limits },
                new MemoryPixelSink(),
                Ct
            )
        );
    }

    [Theory]
    [InlineData("still")]
    [InlineData("fallback")]
    public void DecodeFrames_StillOrFallback_CropsToRegion(string kind)
    {
        byte[] pixels = [.. Enumerable.Range(0, 4 * 4 * 4).Select(i => (byte)i)];
        var builder = new PngStreamBuilder().Ihdr(4, 4, 8, PngColorType.Rgba);
        if (kind == "fallback")
            builder.Actl(2, 0, crc: 0xDEADBEEF);
        byte[] file = builder.Idat(PngStreamBuilder.Rows(pixels, 16)).Iend().Build();
        var region = new RectI(1, 1, 2, 2);
        var full = new Frames();
        var cropped = new Frames();

        Codec.DecodeFrames(ByteSource.FromMemory(file), new DecodeRequest(), full, Ct);
        ImageInfo info = Codec.DecodeFrames(ByteSource.FromMemory(file), new DecodeRequest { Region = region }, cropped, Ct);

        Assert.Equal(kind == "fallback" ? 1 : 0, info.Warnings.Count);
        var frame = Assert.Single(cropped.Delivered);
        Assert.Equal(region, frame.Header!.Extent);
        Assert.Equal(new SizeI(4, 4), frame.Header.Size);
        for (int y = 0; y < 2; y++)
        for (int x = 0; x < 2; x++)
            Assert.Equal(full.Delivered[0].Pixel8At(x + 1, y + 1), frame.Pixel8At(x, y));
    }

    [Fact]
    public void DecodeFrames_RegionOffTheCanvas_IsArgumentOutOfRange()
    {
        byte[] animated = ThreeFrames(8, dispose: 0, blend: 0);
        byte[] still = new PngStreamBuilder().Ihdr(8, 8, 8, PngColorType.Rgba).Idat(Solid(8, 8, 8, [1, 2, 3, 4])).Iend().Build();
        var outside = new DecodeRequest { Region = new RectI(8, 8, 2, 2) };

        foreach (byte[] file in new[] { animated, still })
        {
            var frames = new Frames();
            Assert.Throws<ArgumentOutOfRangeException>(() =>
                Codec.DecodeFrames(ByteSource.FromMemory(file), outside, frames, Ct)
            );
            Assert.Empty(frames.Delivered);
        }
    }

    [Fact]
    public void FrameIndexPastCount_IsArgumentOutOfRange()
    {
        byte[] file = ThreeFrames(8, dispose: 0, blend: 0);
        byte[] still = new PngStreamBuilder().Ihdr(1, 1, 8, PngColorType.Rgba).Idat(Solid(1, 1, 8, [1, 2, 3, 4])).Iend().Build();

        Assert.Throws<ArgumentOutOfRangeException>(() =>
            Codec.Decode(ByteSource.FromMemory(file), new DecodeRequest { Frame = 3 }, new MemoryPixelSink(), Ct)
        );
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            Codec.Decode(ByteSource.FromMemory(still), new DecodeRequest { Frame = 1 }, new MemoryPixelSink(), Ct)
        );
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            Codec.DecodeFrames(ByteSource.FromMemory(file), new DecodeRequest { Frame = 3 }, new Frames(), Ct)
        );
    }

    [Fact]
    public void CancelInFrameTwoRowsOrCompositing()
    {
        byte[] file = Tall(frames: 4, height: 600);

        using (var cts = new CancellationTokenSource())
        {
            var frames = new Frames
            {
                OnRows = (index, _) =>
                {
                    if (index == 2)
                        cts.Cancel();
                },
            };
            Assert.ThrowsAny<OperationCanceledException>(() =>
                Codec.DecodeFrames(ByteSource.FromMemory(file), new DecodeRequest(), frames, cts.Token)
            );
            Assert.Equal(3, frames.Delivered.Count);
            Assert.Equal(256, frames.Delivered[2].RowsWritten);
        }

        using (var cts = new CancellationTokenSource())
        {
            // The walk reads only fdAT's 4-byte sequence number; a read past it is frame 2's data being verified or inflated.
            var (payload, end) = Frame2Payload(frames: 4, height: 600);
            var source = new ObservedSource(file)
            {
                OnRead = (offset, count) =>
                {
                    if (offset < end && offset + count > payload)
                        cts.Cancel();
                },
            };
            var frames = new Frames();
            Assert.ThrowsAny<OperationCanceledException>(() =>
                Codec.DecodeFrames(source, new DecodeRequest(), frames, cts.Token)
            );
            Assert.Equal(600, frames.Delivered[0].RowsWritten);
            Assert.Equal(600, frames.Delivered[1].RowsWritten);
            Assert.All(frames.Delivered.Skip(2), f => Assert.Equal(0, f.RowsWritten));
        }
    }

    [Fact]
    public void ParallelDecodes_EqualSerial()
    {
        string[] files =
        [
            "png/cases/basn2c08.png",
            "png/cases/basi0g16.png",
            "png/cases/basn3p04.png",
            "png/cases/basi6a16.png",
            "png-apng/cases/rgba-8-previous-over.png",
            "png-apng/cases/rgba-16-i-background-over.png",
            "png-apng/cases/pal-4-i-none-over.png",
            "png-apng/cases/graya-16-none-over.png",
        ];
        var gates = ConformanceGates.Parse(Environment.GetEnvironmentVariable("DARKRAISE_CONFORMANCE_GATES"));
        var bytes = new byte[files.Length][];
        for (int i = 0; i < files.Length; i++)
        {
            string path = VerificationAssets.Path(Path.Combine("conformance", files[i]));
            byte[] content = File.ReadAllBytes(path);
            if (content.AsSpan().StartsWith("version https://git-lfs.github.com/spec/v1"u8))
            {
                if (gates is ConformanceGates.Only)
                    Assert.Fail($"LFS object missing: {files[i]}");
                Assert.Skip($"LFS object not fetched: {files[i]}");
            }
            bytes[i] = content;
        }
        byte[][] serial = [.. bytes.Select(DecodeAll)];

        var parallel = new byte[bytes.Length][];
        Parallel.For(0, bytes.Length, new ParallelOptions { MaxDegreeOfParallelism = 8 }, i => parallel[i] = DecodeAll(bytes[i]));

        for (int i = 0; i < files.Length; i++)
            Assert.True(serial[i].AsSpan().SequenceEqual(parallel[i]), files[i]);
        Assert.True(bytes.Skip(4).All(b => Codec.Identify(ByteSource.FromMemory(b), DecodeLimits.Default, Ct).FrameCount > 1));
    }

    [Fact]
    public async Task Open_Apng_IsCompositedFrameZero()
    {
        int[] red = [255, 0, 0, 255];
        int[] green = [10, 200, 30, 255];
        byte[] file = new PngStreamBuilder()
            .Ihdr(4, 2, 8, PngColorType.Rgba)
            .Actl(1)
            .Idat(Solid(4, 2, 8, red))
            .Fctl(2, 1, 1, 1)
            .Fdat(Solid(2, 1, 8, green))
            .Iend()
            .Build();
        string path = Path.Combine(Path.GetTempPath(), $"darkraise-apng-frame0-{Guid.NewGuid():N}.png");
        await File.WriteAllBytesAsync(path, file, Ct);
        try
        {
            await using var engine = EngineRuntime.Create(new EngineOptions { WorkerThreads = 1, Gpu = GpuMode.Off });

            var revision = (await engine.Documents.OpenAsync(path, ct: Ct)).Document.CurrentRevision;

            Assert.Equal(new SizeI(4, 2), revision.CanvasSize);
            var surface = Assert.IsType<RasterLayer>(Assert.Single(revision.Root.Children)).Surface;
            using var lease = surface.ReadTile(new TileIndex(0, 0));
            int bpp = surface.Format.BytesPerPixel;
            byte[] Bgra(int x, int y) => lease.Pixels.Slice(((y * TileFormat.TileSize) + x) * bpp, bpp).ToArray();
            for (int y = 0; y < 2; y++)
            for (int x = 0; x < 4; x++)
            {
                byte[] want = y == 1 && x is 1 or 2 ? [30, 200, 10, 255] : [0, 0, 0, 0];
                Assert.Equal(want, Bgra(x, y));
            }
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void Frames_CarryExifOrientation()
    {
        byte[] exif = ExifOrientation.Stamp(null, 6)!;
        byte[] file = new PngStreamBuilder()
            .Ihdr(2, 1, 8, PngColorType.Rgba)
            .Exif(exif)
            .Actl(2)
            .Fctl(2, 1)
            .Idat(Solid(2, 1, 8, [1, 2, 3, 4]))
            .Fctl(1, 1)
            .Fdat(Solid(1, 1, 8, [5, 6, 7, 8]))
            .Iend()
            .Build();
        var frames = new Frames();

        Codec.DecodeFrames(ByteSource.FromMemory(file), new DecodeRequest(), frames, Ct);

        Assert.Equal(2, frames.Delivered.Count);
        Assert.All(frames.Delivered, f => Assert.Equal(6, f.Header!.Orientation));
    }

    [Fact]
    public void FormatOffers()
    {
        byte[] rgb = new PngStreamBuilder()
            .Ihdr(1, 1, 8, PngColorType.Rgb)
            .Actl(1)
            .Fctl(1, 1)
            .Idat(PngStreamBuilder.Rows([10, 20, 30], 3))
            .Iend()
            .Build();
        byte[] gray = new PngStreamBuilder()
            .Ihdr(1, 1, 16, PngColorType.Gray)
            .Actl(1)
            .Fctl(1, 1)
            .Idat(PngStreamBuilder.Rows([0x12, 0x34], 2))
            .Iend()
            .Build();
        var rgbSink = new ChoosingSink(PixelFormat.Bgra8);
        var graySink = new ChoosingSink(null);

        Codec.Decode(ByteSource.FromMemory(rgb), new DecodeRequest(), rgbSink, Ct);
        Codec.Decode(ByteSource.FromMemory(gray), new DecodeRequest(), graySink, Ct);

        Assert.Equal(PixelFormat.Rgba8, rgbSink.Native);
        Assert.Equal([PixelFormat.Rgba8, PixelFormat.Bgra8], rgbSink.Offered);
        Assert.Equal(PixelFormat.Bgra8, rgbSink.Header!.Format);
        Assert.Equal([30, 20, 10, 255], rgbSink.Pixels);
        Assert.Equal(PixelFormat.GrayAlpha16, graySink.Native);
        Assert.Equal([PixelFormat.GrayAlpha16], graySink.Offered);
        Assert.Equal(PixelFormat.GrayAlpha16, graySink.Header!.Format);
        Assert.Equal([0x1234, 0xFFFF], MemoryMarshal.Cast<byte, ushort>(graySink.Pixels).ToArray());
    }

    // The DisposeBlend file at one depth with frame 1's ops, frame 0 dispose NONE.
    private static byte[] ThreeFrames(int depth, byte dispose, byte blend)
    {
        bool wide = depth == 16;
        int[] d = wide ? [2570, 5140, 7710, 51400] : [10, 20, 30, 200];
        int[] s = wide ? [51400, 25700, 12850, 32896] : [200, 100, 50, 128];
        int[] k = wide ? [0, 0, 0, 65535] : [0, 0, 0, 255];
        return new PngStreamBuilder()
            .Ihdr(4, 4, depth, PngColorType.Rgba)
            .Actl(3)
            .Fctl(4, 4)
            .Idat(Solid(4, 4, depth, d))
            .Fctl(2, 2, 1, 1, dispose: dispose, blend: blend)
            .Fdat(Solid(2, 2, depth, s))
            .Fctl(1, 1)
            .Fdat(Solid(1, 1, depth, k))
            .Iend()
            .Build();
    }

    // `frames` whole-canvas RGBA8 frames, IDAT first, each a different solid colour.
    private static byte[] FullFrames(int width, int height, int frames, byte dispose, bool interlaced)
    {
        var b = new PngStreamBuilder().Ihdr(width, height, 8, PngColorType.Rgba, interlaced).Actl((uint)frames);
        for (int i = 0; i < frames; i++)
        {
            b.Fctl((uint)width, (uint)height, dispose: dispose);
            byte[] data = interlaced
                ? Interlaced(width, height, [i & 0xFF, 1, 2, 255])
                : Solid(width, height, 8, [i & 0xFF, 1, 2, 255]);
            if (i == 0)
                b.Idat(data);
            else
                b.Fdat(data);
        }
        return b.Iend().Build();
    }

    // Adam7 passes of a solid RGBA8 image, every row filter 0.
    private static byte[] Interlaced(int width, int height, int[] pixel)
    {
        (int X0, int Y0, int Dx, int Dy)[] adam7 =
        [
            (0, 0, 8, 8),
            (4, 0, 8, 8),
            (0, 4, 4, 8),
            (2, 0, 4, 4),
            (0, 2, 2, 4),
            (1, 0, 2, 2),
            (0, 1, 1, 2),
        ];
        var raw = new MemoryStream();
        foreach (var (x0, y0, dx, dy) in adam7)
        {
            int w = width > x0 ? (width - x0 + dx - 1) / dx : 0;
            int h = height > y0 ? (height - y0 + dy - 1) / dy : 0;
            if (w == 0 || h == 0)
                continue;
            for (int r = 0; r < h; r++)
            {
                raw.WriteByte(0);
                for (int x = 0; x < w; x++)
                for (int c = 0; c < 4; c++)
                    raw.WriteByte((byte)pixel[c]);
            }
        }
        return PngStreamBuilder.Zlib(raw.ToArray());
    }

    // A 4-wide RGBA8 canvas `height` rows tall, every frame covering it.
    private static byte[] Tall(int frames, int height) => TallBuilder(frames, height, out _).Build();

    // Frame 2's fdAT payload, after its sequence number and before its CRC.
    private static (long Start, long End) Frame2Payload(int frames, int height)
    {
        TallBuilder(frames, height, out var payload);
        return payload;
    }

    private static PngStreamBuilder TallBuilder(int frames, int height, out (long Start, long End) frame2Payload)
    {
        frame2Payload = default;
        var b = new PngStreamBuilder().Ihdr(4, height, 8, PngColorType.Rgba).Actl((uint)frames);
        for (int i = 0; i < frames; i++)
        {
            b.Fctl(4, (uint)height);
            byte[] data = Solid(4, height, 8, [i, 2, 3, 255]);
            long start = b.Position;
            if (i == 0)
                b.Idat(data);
            else
                b.Fdat(data);
            if (i == 2)
                frame2Payload = (start + 12, b.Position - 4);
        }
        return b.Iend();
    }

    private static byte[] DecodeAll(byte[] file)
    {
        var frames = new Frames();
        Codec.DecodeFrames(ByteSource.FromMemory(file), new DecodeRequest(), frames, CancellationToken.None);
        return [.. frames.Delivered.SelectMany(f => f.Pixels)];
    }

    private static int[] Pixel(MemoryPixelSink sink, int x, int y, bool wide) =>
        wide ? [.. sink.Pixel16At(x, y).Select(v => (int)v)] : [.. sink.Pixel8At(x, y).Select(v => (int)v)];

    // Collects every delivered frame as host-order samples.
    private sealed class Frames : IFrameSink
    {
        public List<MemoryPixelSink> Delivered { get; } = [];
        public List<int> Indices { get; } = [];
        public List<TimeSpan> Delays { get; } = [];
        public Action<int, int>? OnRows { get; init; }

        public IPixelSink? BeginFrame(int index, TimeSpan delay)
        {
            Indices.Add(index);
            Delays.Add(delay);
            var sink = new MemoryPixelSink();
            Delivered.Add(sink);
            return OnRows is null ? sink : new RowsHook(sink, rows => OnRows(index, rows));
        }
    }

    private sealed class RowsHook(MemoryPixelSink inner, Action<int> onRows) : IPixelSink
    {
        public void Begin(ImageHeader header) => inner.Begin(header);

        public void WriteRows(int plane, int y, int rowCount, ReadOnlySpan<byte> rows, int stride)
        {
            inner.WriteRows(plane, y, rowCount, rows, stride);
            onRows(rowCount);
        }
    }

    // Logs each call in order and returns null from BeginFrame(stopAt).
    private sealed class LoggingFrames(List<string> log, int stopAt) : IFrameSink
    {
        public IPixelSink? BeginFrame(int index, TimeSpan delay)
        {
            log.Add($"begin {index}");
            return index == stopAt ? null : new LoggingSink(log, index);
        }
    }

    private sealed class LoggingSink(List<string> log, int index) : IPixelSink
    {
        public void Begin(ImageHeader header) => log.Add($"header {index}");

        public void WriteRows(int plane, int y, int rowCount, ReadOnlySpan<byte> rows, int stride) =>
            log.Add($"rows {index} {y} {rowCount}");
    }

    // Records the offer and picks `pick` when given, else the native format.
    private sealed class ChoosingSink(PixelFormat? pick) : IFormatChoosingSink
    {
        private readonly MemoryPixelSink _inner = new();

        public PixelFormat? Native { get; private set; }
        public IReadOnlyList<PixelFormat> Offered { get; private set; } = [];
        public ImageHeader? Header => _inner.Header;
        public byte[] Pixels => _inner.Pixels;

        public PixelFormat ChooseFormat(PixelFormat native, IReadOnlyList<PixelFormat> available)
        {
            Native = native;
            Offered = [.. available];
            return pick ?? native;
        }

        public void Begin(ImageHeader header) => _inner.Begin(header);

        public void WriteRows(int plane, int y, int rowCount, ReadOnlySpan<byte> rows, int stride) =>
            _inner.WriteRows(plane, y, rowCount, rows, stride);
    }

    private sealed class ObservedSource(byte[] bytes) : IByteSource
    {
        public Action<long, int>? OnRead { get; init; }

        public long Length => bytes.Length;

        public int ReadAt(long offset, Span<byte> destination)
        {
            int count = (int)Math.Clamp(bytes.Length - offset, 0, destination.Length);
            bytes.AsSpan((int)offset, count).CopyTo(destination);
            OnRead?.Invoke(offset, count);
            return count;
        }

        public void Dispose() { }
    }
}
