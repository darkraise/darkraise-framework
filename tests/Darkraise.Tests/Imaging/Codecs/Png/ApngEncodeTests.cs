using System.Buffers.Binary;
using System.Collections;
using System.Text;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Codecs.Png;
using Darkraise.Imaging.Pixels;
using Darkraise.Imaging.Testing;
using Darkraise.IO;
using Xunit;
using PixelBuffer = Darkraise.Imaging.Pixels.PixelBuffer;

namespace Darkraise.Imaging.Tests.Codecs.Png;

public sealed class ApngEncodeTests
{
    private static readonly PngCodec Codec = new();

    [Fact]
    public void ThreeFrames_WriteApng()
    {
        using PixelBuffer first = Frame(8, 8, PixelFormat.Rgba8, seed: 1);
        using PixelBuffer second = Copy(first);
        SetPixel(second, 2, 3, [9, 8, 7, 255]);
        SetPixel(second, 5, 6, [1, 2, 3, 4]);
        using PixelBuffer third = Copy(second);
        EncodeFrame[] frames =
        [
            new(first, TimeSpan.FromMilliseconds(40)),
            new(second, TimeSpan.FromSeconds(1.5)),
            new(third, TimeSpan.FromSeconds(70)),
        ];

        byte[] file = Encode(frames, new PngEncoderOptions { LoopCount = 3 });

        var chunks = Chunks(file);
        Assert.Equal(
            ["IHDR", "acTL", "fcTL", "IDAT", "fcTL", "fdAT", "fcTL", "fdAT", "IEND"],
            chunks.Where(c => c.Type is not ("PLTE" or "tRNS")).Select(c => c.Type)
        );
        byte[] actl = chunks.Single(c => c.Type == "acTL").Body;
        Assert.Equal((3, 3), (BinaryPrimitives.ReadInt32BigEndian(actl), BinaryPrimitives.ReadInt32BigEndian(actl.AsSpan(4))));

        var fctl = chunks.Where(c => c.Type == "fcTL").Select(c => Fctl(c.Body)).ToArray();
        Assert.Equal((40, 1000), (fctl[0].DelayNum, fctl[0].DelayDen));
        Assert.Equal((1500, 1000), (fctl[1].DelayNum, fctl[1].DelayDen));
        Assert.Equal((70, 1), (fctl[2].DelayNum, fctl[2].DelayDen));
        Assert.Equal((8, 8, 0, 0), (fctl[0].Width, fctl[0].Height, fctl[0].X, fctl[0].Y));
        Assert.Equal((4, 4, 2, 3), (fctl[1].Width, fctl[1].Height, fctl[1].X, fctl[1].Y));
        Assert.Equal((1, 1, 0, 0), (fctl[2].Width, fctl[2].Height, fctl[2].X, fctl[2].Y));
        Assert.All(fctl, f => Assert.Equal((0, 0), (f.Dispose, f.Blend)));
        int[] sequence =
        [
            .. chunks.Where(c => c.Type is "fcTL" or "fdAT").Select(c => BinaryPrimitives.ReadInt32BigEndian(c.Body)),
        ];
        Assert.Equal([0, 1, 2, 3, 4], sequence);

        var (info, decoded, delays) = DecodeAll(file);
        try
        {
            Assert.Equal(3, info.FrameCount);
            Assert.Equal(3, info.Animation!.LoopCount);
            TimeSpan[] expected = [TimeSpan.FromMilliseconds(40), TimeSpan.FromMilliseconds(1500), TimeSpan.FromSeconds(70)];
            Assert.Equal(expected, info.Animation.FrameDelays);
            Assert.Equal(expected, delays);
            Assert.Equal(3, decoded.Count);
            for (int i = 0; i < 3; i++)
                Assert.Equal(Rgba8(frames[i].Buffer), Rgba8(decoded[i]));
        }
        finally
        {
            decoded.ForEach(b => b.Dispose());
        }
    }

    public static TheoryData<string> FrameErrorRows() =>
        [
            "size",
            "format",
            "unencodable",
            "form",
            "delay-negative",
            "delay-long",
            "empty",
            "forced-one",
            "one-delay-negative",
            "one-delay-long",
        ];

    [Theory]
    [MemberData(nameof(FrameErrorRows))]
    public void FrameErrors_WriteNothing(string row)
    {
        using PixelBuffer a = Frame(8, 8, PixelFormat.Rgba8, seed: 2);
        using PixelBuffer gray = GrayFrame(8, 8);
        using PixelBuffer wider = Frame(9, 8, PixelFormat.Rgba8, seed: 3);
        using PixelBuffer bgra = Frame(8, 8, PixelFormat.Bgra8, seed: 4);
        using PixelBuffer cmyk = PixelBuffer.Allocate(8, 8, PixelFormat.Cmyk8);
        var options = new PngEncoderOptions();
        var forcedGray = new PngEncoderOptions { ColorType = PngColorType.Gray, BitDepth = 8 };
        TimeSpan tenth = TimeSpan.FromMilliseconds(100);
        (EncodeFrame[] Frames, PngEncoderOptions Options) input = row switch
        {
            "size" => ([new(a, tenth), new(a, tenth), new(wider, tenth)], options),
            "format" => ([new(a, tenth), new(a, tenth), new(bgra, tenth)], options),
            "unencodable" => ([new(a, tenth), new(a, tenth), new(cmyk, tenth)], options),
            "form" => ([new(gray, tenth), new(gray, tenth), new(a, tenth)], forcedGray),
            "delay-negative" => ([new(a, tenth), new(a, tenth), new(a, TimeSpan.FromMilliseconds(-1))], options),
            "delay-long" => ([new(a, tenth), new(a, tenth), new(a, TimeSpan.FromSeconds(65_536))], options),
            "empty" => ([], options),
            "one-delay-negative" => ([new(a, TimeSpan.FromMilliseconds(-1))], options),
            "one-delay-long" => ([new(a, TimeSpan.FromSeconds(65_536))], options),
            _ => ([new(a)], forcedGray),
        };

        foreach (IEnumerable<EncodeFrame> frames in new[] { input.Frames.ToList(), Iterate(input.Frames) })
        {
            using var output = new MemoryStream();
            Assert.Throws<ArgumentException>(() => Codec.Encode(frames, output, input.Options, CancellationToken.None));
            Assert.Equal(0, output.Length);
        }
    }

    [Fact]
    public void CountedOneYieldingTwo_ThrowsAfterWriting()
    {
        using PixelBuffer first = Frame(8, 8, PixelFormat.Rgba8, seed: 5);
        using PixelBuffer second = Frame(8, 8, PixelFormat.Rgba8, seed: 6);
        using var output = new MemoryStream();

        var thrown = Assert.Throws<ArgumentException>(() =>
            Codec.Encode(
                new MisCounted([new EncodeFrame(first), new EncodeFrame(second)], count: 1),
                output,
                new PngEncoderOptions(),
                CancellationToken.None
            )
        );

        Assert.Equal("frames", thrown.ParamName);
        byte[] file = output.ToArray();
        Assert.DoesNotContain("acTL", Chunks(file).Select(c => c.Type));
        Assert.Equal("IEND", Chunks(file)[^1].Type);
        using var sink = new BufferSink();
        ImageInfo info = Codec.Decode(ByteSource.FromMemory(file), new DecodeRequest(), sink, CancellationToken.None);
        using PixelBuffer decoded = sink.TakeBuffer();
        Assert.Equal(1, info.FrameCount);
        Assert.Equal(Rgba8(first), Rgba8(decoded));
    }

    public static TheoryData<bool> CountedRows() => [true, false];

    [Theory]
    [MemberData(nameof(CountedRows))]
    public void OneFrame_WritesNoAnimationChunks(bool counted)
    {
        using PixelBuffer frame = Frame(8, 8, PixelFormat.Rgba8, seed: 7);
        EncodeFrame[] frames = [new(frame, TimeSpan.FromMilliseconds(40))];

        byte[] file = Encode(counted ? frames.ToList() : Iterate(frames), new PngEncoderOptions { LoopCount = 2 });

        string[] types = [.. Chunks(file).Select(c => c.Type)];
        Assert.DoesNotContain("acTL", types);
        Assert.DoesNotContain("fcTL", types);
        Assert.DoesNotContain("fdAT", types);
        var (info, decoded, _) = DecodeAll(file);
        try
        {
            Assert.Null(info.Animation);
            Assert.Equal(Rgba8(frame), Rgba8(Assert.Single(decoded)));
        }
        finally
        {
            decoded.ForEach(b => b.Dispose());
        }
    }

    [Fact]
    public void Registry_ThreeFrameIterator_EnumeratedOnce()
    {
        using PixelBuffer first = Frame(8, 8, PixelFormat.Rgba8, seed: 8);
        using PixelBuffer second = Frame(8, 8, PixelFormat.Rgba8, seed: 9);
        using PixelBuffer third = Frame(8, 8, PixelFormat.Rgba8, seed: 10);
        var sequence = new CountingSequence([
            new(first, TimeSpan.FromMilliseconds(10)),
            new(second, TimeSpan.FromMilliseconds(20)),
            new(third, TimeSpan.FromMilliseconds(30)),
        ]);
        using var output = new MemoryStream();

        CodecRegistry.CreateDefault().Encode("png", sequence, output, new PngEncoderOptions());

        Assert.Equal(1, sequence.Enumerations);
        Assert.Equal(3, sequence.Yielded);
        var (_, decoded, _) = DecodeAll(output.ToArray());
        try
        {
            Assert.Equal([Rgba8(first), Rgba8(second), Rgba8(third)], decoded.Select(Rgba8));
        }
        finally
        {
            decoded.ForEach(b => b.Dispose());
        }
    }

    [Fact]
    public void OneCountedFrame_CopiesNothing()
    {
        using PixelBuffer frame = Frame(64, 64, PixelFormat.Rgba8, seed: 11);
        var requests = new List<long>();
        using var output = new MemoryStream();
        AllocationHook.Requested = requests.Add;
        try
        {
            Codec.Encode([new EncodeFrame(frame)], output, new PngEncoderOptions(), CancellationToken.None);
        }
        finally
        {
            AllocationHook.Requested = null;
        }

        // The fixed 1 MiB IDAT gather buffer is the one request a frame of any size makes (amendment A16); seeing it
        // proves the encode ran on this thread, where the hook listens.
        const long IdatGather = 1024 * 1024;
        Assert.Contains(IdatGather, requests);
        Assert.DoesNotContain(requests, r => r >= 64 * 64 * 4 && r != IdatGather);
    }

    // "copies": cancelled while the frames are pulled; "analysis": a counted frame is never copied, so only the form
    // analysis sees the token.
    [Theory]
    [InlineData("copies")]
    [InlineData("analysis")]
    public void Encode_ChecksTokenWhileCopyingAndAnalysing(string phase)
    {
        using PixelBuffer a = Frame(4, 600, PixelFormat.Rgba8, seed: 12);
        using PixelBuffer b = Frame(4, 600, PixelFormat.Rgba8, seed: 13);
        using PixelBuffer c = Frame(4, 600, PixelFormat.Rgba8, seed: 14);
        using var cancel = new CancellationTokenSource();
        using var output = new MemoryStream();

        IEnumerable<EncodeFrame> Frames()
        {
            yield return new EncodeFrame(a);
            yield return new EncodeFrame(b);
            cancel.Cancel();
            yield return new EncodeFrame(c);
        }

        if (phase == "analysis")
            cancel.Cancel();
        IEnumerable<EncodeFrame> frames = phase == "copies" ? Frames() : [new EncodeFrame(a)];
        Assert.Throws<OperationCanceledException>(() => Codec.Encode(frames, output, new PngEncoderOptions(), cancel.Token));
        Assert.Equal(0, output.Length);
    }

    [Theory]
    [InlineData(19_999L, 1, 1000)]
    [InlineData(65_535L * TimeSpan.TicksPerMillisecond, 65_535, 1000)]
    [InlineData(65_536L * TimeSpan.TicksPerMillisecond, 65, 1)]
    [InlineData(65_535L * TimeSpan.TicksPerSecond, 65_535, 1)]
    public void Delay_IsWrittenInMillisecondsThenSeconds(long ticks, int num, int den)
    {
        using PixelBuffer a = Frame(2, 2, PixelFormat.Rgba8, seed: 15);
        TimeSpan delay = TimeSpan.FromTicks(ticks);

        byte[] file = Encode([new(a, delay), new(a, delay)], new PngEncoderOptions());

        var fctl = Chunks(file).Where(c => c.Type == "fcTL").Select(c => Fctl(c.Body)).ToArray();
        Assert.All(fctl, f => Assert.Equal((num, den), (f.DelayNum, f.DelayDen)));
    }

    private static byte[] Encode(IEnumerable<EncodeFrame> frames, PngEncoderOptions options)
    {
        using var output = new MemoryStream();
        Codec.Encode(frames, output, options, CancellationToken.None);
        return output.ToArray();
    }

    private static IEnumerable<EncodeFrame> Iterate(IEnumerable<EncodeFrame> frames)
    {
        foreach (EncodeFrame frame in frames)
            yield return frame;
    }

    private static (ImageInfo Info, List<PixelBuffer> Frames, List<TimeSpan> Delays) DecodeAll(byte[] file)
    {
        var sink = new CollectingFrames();
        ImageInfo info = Codec.DecodeFrames(ByteSource.FromMemory(file), new DecodeRequest(), sink, CancellationToken.None);
        return (info, sink.Take(), sink.Delays);
    }

    // Any pixel format converted to tight RGBA 8, so frames compare whatever form the encoder chose.
    private static byte[] Rgba8(PixelBuffer buffer)
    {
        int stride = PixelFormat.Rgba8.MinStride(0, buffer.Width);
        byte[] rgba = new byte[stride * buffer.Height];
        PixelConverter.ConvertRows(
            buffer.Format,
            buffer.GetPlane(0).Span,
            buffer.GetStride(0),
            PixelFormat.Rgba8,
            rgba,
            stride,
            buffer.Width,
            buffer.Height
        );
        return rgba;
    }

    // Random colours from a small set, with alpha 0, 128 or 255, so the image is neither gray nor opaque.
    private static PixelBuffer Frame(int width, int height, PixelFormat format, int seed)
    {
        var buffer = PixelBuffer.Allocate(width, height, format);
        var random = new Random(seed);
        byte[] alphas = [0, 128, 255];
        for (int y = 0; y < height; y++)
        {
            Span<byte> row = buffer.GetRow(0, y);
            for (int x = 0; x < width; x++)
            {
                row[x * 4] = (byte)(random.Next(4) * 60);
                row[(x * 4) + 1] = (byte)(random.Next(4) * 50);
                row[(x * 4) + 2] = (byte)(random.Next(4) * 40);
                row[(x * 4) + 3] = alphas[random.Next(3)];
            }
        }
        return buffer;
    }

    private static PixelBuffer GrayFrame(int width, int height)
    {
        var buffer = PixelBuffer.Allocate(width, height, PixelFormat.Rgba8);
        for (int y = 0; y < height; y++)
        {
            Span<byte> row = buffer.GetRow(0, y);
            for (int x = 0; x < width; x++)
            {
                row.Slice(x * 4, 3).Fill((byte)((x + y) * 16));
                row[(x * 4) + 3] = 255;
            }
        }
        return buffer;
    }

    private static PixelBuffer Copy(PixelBuffer source)
    {
        var copy = PixelBuffer.Allocate(source.Width, source.Height, source.Format);
        for (int y = 0; y < source.Height; y++)
            source.GetRow(0, y).CopyTo(copy.GetRow(0, y));
        return copy;
    }

    private static void SetPixel(PixelBuffer buffer, int x, int y, byte[] rgba) => rgba.CopyTo(buffer.GetRow(0, y)[(x * 4)..]);

    private static List<(string Type, byte[] Body)> Chunks(byte[] file)
    {
        var chunks = new List<(string, byte[])>();
        int pos = 8;
        while (pos + 12 <= file.Length)
        {
            int length = BinaryPrimitives.ReadInt32BigEndian(file.AsSpan(pos));
            chunks.Add((Encoding.ASCII.GetString(file, pos + 4, 4), file.AsSpan(pos + 8, length).ToArray()));
            pos += 12 + length;
        }
        return chunks;
    }

    private static (int Width, int Height, int X, int Y, int DelayNum, int DelayDen, int Dispose, int Blend) Fctl(byte[] body) =>
        (
            BinaryPrimitives.ReadInt32BigEndian(body.AsSpan(4)),
            BinaryPrimitives.ReadInt32BigEndian(body.AsSpan(8)),
            BinaryPrimitives.ReadInt32BigEndian(body.AsSpan(12)),
            BinaryPrimitives.ReadInt32BigEndian(body.AsSpan(16)),
            BinaryPrimitives.ReadUInt16BigEndian(body.AsSpan(20)),
            BinaryPrimitives.ReadUInt16BigEndian(body.AsSpan(22)),
            body[24],
            body[25]
        );

    private sealed class CollectingFrames : IFrameSink
    {
        private readonly List<BufferSink> _sinks = [];

        public List<TimeSpan> Delays { get; } = [];

        public IPixelSink BeginFrame(int index, TimeSpan delay)
        {
            Delays.Add(delay);
            var sink = new BufferSink();
            _sinks.Add(sink);
            return sink;
        }

        public List<PixelBuffer> Take()
        {
            var buffers = new List<PixelBuffer>();
            foreach (BufferSink sink in _sinks)
            {
                buffers.Add(sink.TakeBuffer());
                sink.Dispose();
            }
            return buffers;
        }
    }

    // Reports a count its enumeration does not keep to.
    private sealed class MisCounted(IReadOnlyList<EncodeFrame> frames, int count) : IReadOnlyCollection<EncodeFrame>
    {
        public int Count => count;

        public IEnumerator<EncodeFrame> GetEnumerator() => frames.GetEnumerator();

        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    }

    private sealed class CountingSequence(IReadOnlyList<EncodeFrame> frames) : IEnumerable<EncodeFrame>
    {
        public int Enumerations { get; private set; }
        public int Yielded { get; private set; }

        public IEnumerator<EncodeFrame> GetEnumerator()
        {
            Enumerations++;
            return Yield();
        }

        private IEnumerator<EncodeFrame> Yield()
        {
            foreach (EncodeFrame frame in frames)
            {
                Yielded++;
                yield return frame;
            }
        }

        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    }
}
