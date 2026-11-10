using System.Buffers.Binary;
using Darkraise.Imaging.Formats.WebP;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Testing;
using Xunit;
using static Darkraise.Imaging.Tests.Formats.WebP.RiffKit;

namespace Darkraise.Imaging.Tests.Formats.WebP;

public sealed class WebPAnimationWriterTests
{
    private static readonly SizeI Canvas = new(4, 3);

    private static byte[] Frame(int seed) =>
        Enumerable.Range(0, Canvas.Width * Canvas.Height * 4).Select(i => (byte)((i * 31) + (seed * 17))).ToArray();

    private static byte[] WriteAll(IWebPEncoder encoder, bool lossless, int quality, bool loopForever, int[] durations)
    {
        using var ms = new MemoryStream();
        using (var writer = new WebPAnimationWriter(ms, Canvas, encoder, lossless, quality, loopForever))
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
        var encoder = new FixtureWebPEncoder();

        byte[] file = WriteAll(encoder, lossless: true, quality: 90, loopForever: true, durations: [33, 34, 33]);

        Assert.Equal((uint)(file.Length - 8), BinaryPrimitives.ReadUInt32LittleEndian(file.AsSpan(4)));
        Assert.Equal(0, file.Length % 2);
        var chunks = Walk(file);
        Assert.Equal(new[] { "VP8X", "ANIM", "ANMF", "ANMF", "ANMF" }, chunks.Select(c => c.Id).ToArray());
        Assert.Equal(Concat(new byte[] { 0x12, 0, 0, 0 }, U24(Canvas.Width - 1), U24(Canvas.Height - 1)), chunks[0].Payload);
        Assert.Equal(new byte[] { 0, 0, 0, 0, 0, 0 }, chunks[1].Payload); // transparent background, loop count 0
        int[] durations = [33, 34, 33];
        for (int i = 0; i < 3; i++)
        {
            byte[] still = FixtureWebPEncoder.StillFile(Frame(i + 1), Canvas);
            Assert.Equal(AnmfPayload(0, 0, Canvas.Width, Canvas.Height, durations[i], 0x02, still[12..]), chunks[2 + i].Payload);
        }
        Assert.Equal(Enumerable.Repeat((Canvas, true, 90), 3).ToArray(), encoder.Calls.ToArray());
    }

    [Theory]
    [InlineData(true, 0)]
    [InlineData(false, 1)]
    public void TheLoopCount_IsZeroForeverOrOne(bool loopForever, int expected)
    {
        byte[] file = WriteAll(new FixtureWebPEncoder(), false, 75, loopForever, [40]);

        Assert.Equal(expected, WebPContainer.Read(file).LoopCount);
    }

    [Fact]
    public void TheContainerReadsTheFramesBack_WithTheirPixelsAndDurations()
    {
        byte[] file = WriteAll(new FixtureWebPEncoder(), true, 90, true, [33, 34, 33]);

        var info = WebPContainer.Read(file);

        Assert.True(info.Animated);
        Assert.Equal(Canvas, info.Canvas);
        Assert.Equal(new[] { 33, 34, 33 }, info.Frames.Select(f => f.DurationMs).ToArray());
        for (int i = 0; i < 3; i++)
        {
            Assert.Equal((0, 0, Canvas), (info.Frames[i].X, info.Frames[i].Y, info.Frames[i].Size));
            Assert.Equal(Frame(i + 1), FixtureWebPEncoder.PixelsOf(info.Frames[i].StillFile));
        }
    }

    [Fact]
    public void AnAlphAndVp8Frame_IsLiftedWithoutItsVp8x()
    {
        byte[] alph = Chunk("ALPH", new byte[] { 1, 2, 3 });
        byte[] vp8 = Chunk("VP8 ", Vp8Payload(Canvas.Width, Canvas.Height));
        var encoder = new DelegateEncoder((_, _) => Riff(Vp8x(0x10, Canvas.Width, Canvas.Height), alph, vp8));

        byte[] file = WriteAll(encoder, false, 80, false, [50]);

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
        var encoder = new DelegateEncoder((pixels, _) => FixtureWebPEncoder.StillFile(pixels, new SizeI(5, 3)));
        using var ms = new MemoryStream();
        using var writer = new WebPAnimationWriter(ms, Canvas, encoder, true, 90, true);

        Assert.Throws<InvalidOperationException>(() => writer.AddFrame(Frame(1), 40));
    }

    [Fact]
    public void TheRiffSize_IsPatchedRelativeToTheWritersStartPosition()
    {
        using var ms = new MemoryStream();
        ms.Write([9, 9, 9]);
        using (var writer = new WebPAnimationWriter(ms, Canvas, new FixtureWebPEncoder(), true, 90, true))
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
        using var writer = new WebPAnimationWriter(ms, Canvas, new FixtureWebPEncoder(), true, 90, true);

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
            new WebPAnimationWriter(new WriteOnlyStream(inner), Canvas, new FixtureWebPEncoder(), true, 90, true)
        );
    }

    private sealed class DelegateEncoder(Func<byte[], SizeI, byte[]> encode) : IWebPEncoder
    {
        public byte[] Encode(ReadOnlySpan<byte> bgraStraight, SizeI size, bool lossless, int quality) =>
            encode(bgraStraight.ToArray(), size);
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
