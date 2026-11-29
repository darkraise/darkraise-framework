using System.Buffers.Binary;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Codecs.WebP;
using Darkraise.Imaging.Formats.WebP;
using Darkraise.Imaging.Pixels;
using Darkraise.Imaging.Primitives;
using Darkraise.IO;
using Xunit;
using static Darkraise.Imaging.Tests.Formats.WebP.RiffKit;

namespace Darkraise.Imaging.Tests.Formats.WebP;

public sealed class WebPAnimationWriterTests
{
    private static readonly SizeI Canvas = new(4, 3);

    private static byte[] Frame(int seed) =>
        Enumerable.Range(0, Canvas.Width * Canvas.Height * 4).Select(i => (byte)((i * 31) + (seed * 17))).ToArray();

    private static WebPEncoderOptions Options(bool lossless, int quality) => new() { Lossless = lossless, Quality = quality };

    private static byte[] WriteAll(IImageCodec codec, bool lossless, int quality, bool loopForever, int[] durations)
    {
        using var ms = new MemoryStream();
        using (var writer = new WebPAnimationWriter(ms, Canvas, codec, Options(lossless, quality), loopForever))
        {
            for (int i = 0; i < durations.Length; i++)
                writer.AddFrame(Frame(i + 1), durations[i]);
            writer.Finish();
        }
        return ms.ToArray();
    }

    [Fact]
    public void TheFile_HasVp8xThenAnimThenOneAnmfPerFrame_WithTheRightFlagsAndPayloads()
    {
        var codec = new StillCodec();

        byte[] file = WriteAll(codec, lossless: true, quality: 90, loopForever: true, durations: [33, 34, 33]);

        Assert.Equal((uint)(file.Length - 8), BinaryPrimitives.ReadUInt32LittleEndian(file.AsSpan(4)));
        Assert.Equal(0, file.Length % 2);
        var chunks = Walk(file);
        Assert.Equal(new[] { "VP8X", "ANIM", "ANMF", "ANMF", "ANMF" }, chunks.Select(c => c.Id).ToArray());
        Assert.Equal(Concat(new byte[] { 0x12, 0, 0, 0 }, U24(Canvas.Width - 1), U24(Canvas.Height - 1)), chunks[0].Payload);
        Assert.Equal(new byte[] { 0, 0, 0, 0, 0, 0 }, chunks[1].Payload); // transparent background, loop count 0
        int[] durations = [33, 34, 33];
        for (int i = 0; i < 3; i++)
        {
            byte[] still = Vp8lStill(Frame(i + 1), Canvas);
            Assert.Equal(AnmfPayload(0, 0, Canvas.Width, Canvas.Height, durations[i], 0x02, still[12..]), chunks[2 + i].Payload);
        }
        Assert.Equal(Enumerable.Repeat((Canvas, true, 90), 3).ToArray(), codec.Calls.ToArray());
    }

    [Theory]
    [InlineData(true, 0)]
    [InlineData(false, 1)]
    public void TheLoopCount_IsZeroForeverOrOne(bool loopForever, int expected)
    {
        byte[] file = WriteAll(new StillCodec(), false, 75, loopForever, [40]);

        Assert.Equal(expected, WebPContainer.Read(file).LoopCount);
    }

    [Fact]
    public void TheContainerReadsTheFramesBack_WithTheirPixelsAndDurations()
    {
        byte[] file = WriteAll(new StillCodec(), true, 90, true, [33, 34, 33]);

        var info = WebPContainer.Read(file);

        Assert.True(info.Animated);
        Assert.Equal(Canvas, info.Canvas);
        Assert.Equal(new[] { 33, 34, 33 }, info.Frames.Select(f => f.DurationMs).ToArray());
        for (int i = 0; i < 3; i++)
        {
            Assert.Equal((0, 0, Canvas), (info.Frames[i].X, info.Frames[i].Y, info.Frames[i].Size));
            Assert.Equal(Frame(i + 1), Vp8lPixels(info.Frames[i].StillFile));
        }
    }

    [Fact]
    public void AnAlphAndVp8Frame_IsLiftedWithoutItsVp8x()
    {
        byte[] alph = Chunk("ALPH", new byte[] { 1, 2, 3 });
        byte[] vp8 = Chunk("VP8 ", Vp8Payload(Canvas.Width, Canvas.Height));
        var codec = new StillCodec((_, _) => Riff(Vp8x(0x10, Canvas.Width, Canvas.Height), alph, vp8));

        byte[] file = WriteAll(codec, false, 80, false, [50]);

        var chunks = Walk(file);
        Assert.Equal(new[] { "VP8X", "ANIM", "ANMF" }, chunks.Select(c => c.Id).ToArray());
        Assert.Equal(AnmfPayload(0, 0, Canvas.Width, Canvas.Height, 50, 0x02, alph, vp8), chunks[2].Payload);
        Assert.Equal(
            Riff(Vp8x(0x10, Canvas.Width, Canvas.Height), alph, vp8),
            Assert.Single(WebPContainer.Read(file).Frames).StillFile
        );
    }

    [Fact]
    public void AnEncoderThatReturnsTheWrongSize_IsRefused()
    {
        var codec = new StillCodec((pixels, _) => Vp8lStill(pixels, new SizeI(5, 3)));
        using var ms = new MemoryStream();
        using var writer = new WebPAnimationWriter(ms, Canvas, codec, Options(true, 90), true);

        Assert.Throws<InvalidOperationException>(() => writer.AddFrame(Frame(1), 40));
    }

    [Fact]
    public void TheRiffSize_IsPatchedRelativeToTheWritersStartPosition()
    {
        using var ms = new MemoryStream();
        ms.Write([9, 9, 9]);
        using (var writer = new WebPAnimationWriter(ms, Canvas, new StillCodec(), Options(true, 90), true))
        {
            writer.AddFrame(Frame(1), 40);
            writer.Finish();
        }

        byte[] file = ms.ToArray()[3..];

        Assert.Equal((uint)(file.Length - 8), BinaryPrimitives.ReadUInt32LittleEndian(file.AsSpan(4)));
        Assert.True(WebPContainer.Read(file).Animated);
    }

    [Fact]
    public void ArgumentsAndStateAreChecked()
    {
        using var ms = new MemoryStream();
        using var writer = new WebPAnimationWriter(ms, Canvas, new StillCodec(), Options(true, 90), true);

        Assert.Throws<InvalidOperationException>(() => writer.Finish()); // no frame yet
        Assert.Throws<ArgumentException>(() => writer.AddFrame(new byte[7], 40));
        Assert.Throws<ArgumentOutOfRangeException>(() => writer.AddFrame(Frame(1), -1));
        Assert.Throws<ArgumentOutOfRangeException>(() => writer.AddFrame(Frame(1), 16_777_216));
        writer.AddFrame(Frame(1), 40);
        writer.Finish();
        Assert.Throws<InvalidOperationException>(() => writer.AddFrame(Frame(2), 40));
    }

    [Fact]
    public void AStreamThatCannotSeek_IsRefused()
    {
        using var inner = new MemoryStream();

        Assert.Throws<ArgumentException>(() =>
            new WebPAnimationWriter(new WriteOnlyStream(inner), Canvas, new StillCodec(), Options(true, 90), true)
        );
    }

    // A WebP codec that encodes each Bgra8 frame through encode (a VP8L still of its pixels by default) and
    // records the size and options of every call.
    private sealed class StillCodec(Func<byte[], SizeI, byte[]>? encode = null) : IImageCodec
    {
        public List<(SizeI Size, bool Lossless, int Quality)> Calls { get; } = [];

        public ImageFormatInfo Format { get; } = new("webp", "WebP", ["image/webp"], [".webp"]);

        public CodecCapabilities Capabilities => CodecCapabilities.Encode;

        public IReadOnlyList<PixelFormat> EncodeFormats => [PixelFormat.Bgra8];

        public MetadataSupport MetadataSupport => MetadataSupport.None;

        public int SniffLength => 0;

        public bool Sniff(ReadOnlySpan<byte> header) => false;

        public ImageInfo Identify(IByteSource source, DecodeLimits limits, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public ImageInfo Decode(
            IByteSource source,
            DecodeRequest request,
            IPixelSink sink,
            CancellationToken cancellationToken
        ) => throw new NotSupportedException();

        public void Encode(
            IEnumerable<EncodeFrame> frames,
            Stream output,
            EncoderOptions options,
            CancellationToken cancellationToken
        )
        {
            var buffer = Assert.Single(frames).Buffer;
            var size = new SizeI(buffer.Width, buffer.Height);
            var webp = Assert.IsType<WebPEncoderOptions>(options);
            Calls.Add((size, webp.Lossless, webp.Quality));
            byte[] pixels = buffer.GetPlane(0)[..(size.Width * size.Height * 4)].ToArray();
            output.Write(encode is null ? Vp8lStill(pixels, size) : encode(pixels, size));
        }
    }

    private sealed class WriteOnlyStream(Stream inner) : Stream
    {
        public override bool CanRead => false;
        public override bool CanSeek => false;
        public override bool CanWrite => true;
        public override long Length => throw new NotSupportedException();
        public override long Position
        {
            get => throw new NotSupportedException();
            set => throw new NotSupportedException();
        }

        public override void Flush() => inner.Flush();

        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) => inner.Write(buffer, offset, count);
    }
}
