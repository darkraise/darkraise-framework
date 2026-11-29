using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Codecs.Bmp;
using Darkraise.Imaging.Codecs.Png;
using Darkraise.Imaging.Testing;
using Darkraise.IO;
using Xunit;

namespace Darkraise.Imaging.Tests.Codecs;

public sealed class CodecRobustnessTests
{
    private const int W = 23;
    private const int H = 19;
    private const int BiRgb = 0;
    private const int BiRle8 = 1;
    private const int BiRle4 = 2;
    private const int BiBitfields = 3;

    // Each call decodes at most a few KiB, so this only separates a wedged decode from a finished one; it is
    // shorter than HangGuard.Timeout because the sweeps make tens of thousands of calls.
    private static readonly TimeSpan CallDeadline = TimeSpan.FromSeconds(10);

    private static readonly IImageCodec Png = new PngCodec();
    private static readonly IImageCodec Bmp = new BmpCodec();

    [Fact]
    public async Task EveryTruncation_DecodesOrFailsCleanly()
    {
        var failures = new List<string>();
        foreach (var (name, codec, file) in Fixtures())
        {
            Assert.True(file.Length <= 64 * 1024, $"{name} is {file.Length} bytes");
            for (int length = 0; length < file.Length; length++)
            {
                Exception? thrown = await DecodeGuardedAsync(codec, file[..length], $"{name} cut to {length}");
                if (!IsClean(thrown))
                    failures.Add($"{name} cut to {length} bytes: {thrown}");
            }
        }

        Assert.True(failures.Count == 0, $"{failures.Count} unclean failures; first: {string.Join("\n", failures.Take(5))}");
    }

    [Fact]
    public async Task EverySingleByteCorruption_DecodesOrFailsCleanly()
    {
        (string, IImageCodec, byte[])[] files =
        [
            ("png 16x16 rgba", Png, PngFixture.Encode(16, 16, 8, 6, false, PngFixture.Samples(16, 16, 8, 6))),
            ("bmp 16x16 24-bit", Bmp, BmpFixture.Build(40, 16, 16, 24, BiRgb, BmpFixture.Rows(16, 16, 24, Colour24))),
        ];
        var failures = new List<string>();
        foreach (var (name, codec, file) in files)
        {
            for (int offset = 0; offset < Math.Min(512, file.Length); offset++)
            {
                byte[] corrupt = [.. file];
                corrupt[offset] ^= 0xFF;
                Exception? thrown = await DecodeGuardedAsync(codec, corrupt, $"{name} flipped at {offset}");
                if (!IsClean(thrown))
                    failures.Add($"{name} flipped at {offset}: {thrown}");
            }
        }

        Assert.True(failures.Count == 0, $"{failures.Count} unclean failures; first: {string.Join("\n", failures.Take(5))}");
    }

    public static TheoryData<string> TallImages() => ["png", "png interlaced", "bmp", "bmp rle8"];

    [Theory]
    [MemberData(nameof(TallImages))]
    public void CancelledFromTheFirstWriteRows_StopsTheDecode(string kind)
    {
        const int width = 64;
        const int height = 600;
        (IImageCodec codec, byte[] file) = kind switch
        {
            "png" => (Png, PngFixture.Encode(width, height, 8, 6, false, PngFixture.Samples(width, height, 8, 6))),
            "png interlaced" => (Png, PngFixture.Encode(width, height, 8, 6, true, PngFixture.Samples(width, height, 8, 6))),
            "bmp" => (Bmp, BmpFixture.Build(40, width, height, 24, BiRgb, BmpFixture.Rows(width, height, 24, Colour24))),
            _ => (Bmp, BmpFixture.Build(40, width, height, 8, BiRle8, Rle8Rows(width, height), BmpFixture.Palette(256, 4))),
        };
        using var cts = new CancellationTokenSource();
        var sink = new CancellingSink(cts);

        Assert.ThrowsAny<OperationCanceledException>(() =>
            codec.Decode(ByteSource.FromMemory(file), new DecodeRequest(), sink, cts.Token)
        );

        Assert.Equal(1, sink.Begins);
        Assert.Equal(1, sink.Writes);
    }

    [Fact]
    public void EveryByteSource_GivesIdenticalDecodes()
    {
        string path = Path.Combine(Path.GetTempPath(), $"dr-codec-robustness-{Guid.NewGuid():N}");
        try
        {
            foreach (var (name, codec, file) in Fixtures())
            {
                MemoryPixelSink expected = DecodeFrom(codec, ByteSource.FromMemory(file));
                File.WriteAllBytes(path, file);
                (string Kind, Func<IByteSource> Open)[] sources =
                [
                    ("file", () => ByteSource.FromFile(path)),
                    ("seekable stream", () => ByteSource.FromStream(new MemoryStream(file), long.MaxValue)),
                    (
                        "non-seekable stream",
                        () => ByteSource.FromStream(new NonSeekableStream(new MemoryStream(file)), file.Length)
                    ),
                ];
                foreach (var (kind, open) in sources)
                {
                    MemoryPixelSink actual = DecodeFrom(codec, open());
                    Assert.True(expected.Header == actual.Header, $"{name} through a {kind}: header differs");
                    Assert.True(expected.Pixels.AsSpan().SequenceEqual(actual.Pixels), $"{name} through a {kind}: pixels differ");
                }
            }
        }
        finally
        {
            File.Delete(path);
        }
    }

    private static MemoryPixelSink DecodeFrom(IImageCodec codec, IByteSource source)
    {
        using (source)
        {
            var sink = new MemoryPixelSink();
            codec.Decode(source, new DecodeRequest(), sink, CancellationToken.None);
            return sink;
        }
    }

    private static async Task<Exception?> DecodeGuardedAsync(IImageCodec codec, byte[] file, string what)
    {
        var decode = Task.Run(() =>
        {
            try
            {
                codec.Decode(ByteSource.FromMemory(file), new DecodeRequest(), new MemoryPixelSink(), CancellationToken.None);
                return null;
            }
            catch (Exception ex)
            {
                return ex;
            }
        });
        try
        {
            return await decode.WaitAsync(CallDeadline, TestContext.Current.CancellationToken);
        }
        catch (TimeoutException)
        {
            Assert.Fail($"{what} did not finish within {CallDeadline.TotalSeconds} s");
            throw;
        }
    }

    private static bool IsClean(Exception? thrown) => thrown is null or MalformedFileException or ImageLimitExceededException;

    private static IEnumerable<(string Name, IImageCodec Codec, byte[] File)> Fixtures()
    {
        foreach (var (colorType, depth, interlaced) in PngFixture.EveryTypeDepthAndInterlace())
            yield return (PngName(colorType, depth, interlaced, "none"), Png, PngFile(colorType, depth, interlaced, "none"));
        foreach (var (colorType, depth, interlaced, kind) in PngFixture.TransparencyVariants())
            yield return (PngName(colorType, depth, interlaced, kind), Png, PngFile(colorType, depth, interlaced, kind));
        foreach (var fixture in BmpFixtures())
            yield return (fixture.Name, Bmp, fixture.File);
    }

    private static string PngName(int colorType, int depth, bool interlaced, string kind) =>
        $"png type {colorType} depth {depth}{(interlaced ? " interlaced" : "")} tRNS {kind}";

    private static byte[] PngFile(int colorType, int depth, bool interlaced, string kind)
    {
        int[] samples = PngFixture.Samples(W, H, depth, colorType);
        byte[]? palette = PngFixture.PaletteFor(colorType, depth);
        byte[]? transparency = kind == "none" ? null : PngFixture.Transparency(colorType, kind, samples, palette);
        return PngFixture.Encode(W, H, depth, colorType, interlaced, samples, palette: palette, transparency: transparency);
    }

    // The header sizes, bit counts and compressions BmpCodecTests builds.
    private static IEnumerable<(string Name, byte[] File)> BmpFixtures()
    {
        uint[] bgra8888 = [0x00FF0000, 0x0000FF00, 0x000000FF, 0xFF000000];
        yield return ("bmp 24-bit", BmpFixture.Build(40, W, H, 24, BiRgb, BmpFixture.Rows(W, H, 24, Colour24)));
        yield return (
            "bmp 24-bit top-down",
            BmpFixture.Build(40, W, -H, 24, BiRgb, BmpFixture.Rows(W, H, 24, Colour24, topDown: true))
        );
        yield return ("bmp 24-bit core header", BmpFixture.Build(12, W, H, 24, BiRgb, BmpFixture.Rows(W, H, 24, Colour24)));
        yield return ("bmp 32-bit rgb", BmpFixture.Build(40, W, H, 32, BiRgb, BmpFixture.Rows(W, H, 32, Colour32)));
        foreach (int headerSize in (int[])[108, 124])
            yield return (
                $"bmp 32-bit bitfields header {headerSize}",
                BmpFixture.Build(headerSize, W, H, 32, BiBitfields, BmpFixture.Rows(W, H, 32, Colour32), masks: bgra8888)
            );
        yield return ("bmp 16-bit rgb", BmpFixture.Build(40, W, H, 16, BiRgb, BmpFixture.Rows(W, H, 16, Colour16)));
        yield return (
            "bmp 16-bit bitfields 565",
            BmpFixture.Build(40, W, H, 16, BiBitfields, BmpFixture.Rows(W, H, 16, Colour16), masks: [0xF800, 0x07E0, 0x001F])
        );
        foreach (int headerSize in (int[])[40, 12])
        foreach (int bits in (int[])[1, 4, 8])
        {
            int entrySize = headerSize == 12 ? 3 : 4;
            yield return (
                $"bmp {bits}-bit indexed header {headerSize}",
                BmpFixture.Build(
                    headerSize,
                    W,
                    H,
                    bits,
                    BiRgb,
                    BmpFixture.Rows(W, H, bits, (x, y) => Index(x, y, bits)),
                    BmpFixture.Palette(1 << bits, entrySize)
                )
            );
        }
        yield return ("bmp rle8", BmpFixture.Build(40, W, H, 8, BiRle8, Rle8Rows(W, H), BmpFixture.Palette(256, 4)));
        // Five alternating 1, 2; three literal pixels 4, 5, 6; end of line; jump right 3; six alternating 9, 10;
        // end of bitmap.
        yield return (
            "bmp rle4",
            BmpFixture.Build(
                40,
                W,
                H,
                4,
                BiRle4,
                [5, 0x12, 0, 3, 0x45, 0x60, 0, 0, 0, 2, 3, 0, 6, 0x9A, 0, 1],
                BmpFixture.Palette(16, 4)
            )
        );
    }

    // Each row one encoded run of its own colour, then an absolute run of three on the last row, then end of bitmap.
    private static byte[] Rle8Rows(int width, int height)
    {
        var stream = new List<byte>();
        for (int y = 0; y < height; y++)
        {
            int run = width;
            while (run > 0)
            {
                int count = Math.Min(run, 255);
                stream.AddRange([(byte)count, (byte)(y % 256)]);
                run -= count;
            }
            if (y < height - 1)
                stream.AddRange([0, 0]);
        }
        stream.AddRange([0, 0, 0, 3, 7, 8, 9, 0, 0, 1]);
        return [.. stream];
    }

    private static uint Colour24(int x, int y) => (uint)((x * 0x0A0B0C) + (y * 0x030507) + 0x102030) & 0xFFFFFF;

    private static uint Colour32(int x, int y) => (uint)((x * 0x01030507) + (y * 0x0B0D1113)) | 0x10000000u;

    private static uint Colour16(int x, int y) => (uint)((x * 0x0731) + (y * 0x1B05)) & 0xFFFF;

    private static uint Index(int x, int y, int bits) => (uint)(((x * 7) + (y * 13) + 5) % (1 << bits));

    private sealed class CancellingSink(CancellationTokenSource cts) : IPixelSink
    {
        public int Begins { get; private set; }
        public int Writes { get; private set; }

        public void Begin(ImageHeader header) => Begins++;

        public void WriteRows(int plane, int y, int rowCount, ReadOnlySpan<byte> rows, int stride)
        {
            Writes++;
            cts.Cancel();
        }
    }

    private sealed class NonSeekableStream(Stream inner) : Stream
    {
        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();

        public override long Position
        {
            get => throw new NotSupportedException();
            set => throw new NotSupportedException();
        }

        public override int Read(byte[] buffer, int offset, int count) => inner.Read(buffer, offset, Math.Min(count, 997));

        public override void Flush() { }

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        protected override void Dispose(bool disposing)
        {
            if (disposing)
                inner.Dispose();
            base.Dispose(disposing);
        }
    }
}
