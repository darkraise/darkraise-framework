using Darkraise.Imaging.Formats.WebP;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Testing;
using Xunit;
using static Darkraise.Imaging.Tests.Formats.WebP.RiffKit;

namespace Darkraise.Imaging.Tests.Formats.WebP;

public sealed class WebPContainerTests
{
    private static byte[] Vp8lChunk(int w, int h) => FixtureWebPEncoder.StillFile(new byte[w * h * 4], new SizeI(w, h))[12..];

    [Fact]
    public void AStillLosslessFile_IsOneFrameAndItsOwnStillFile()
    {
        byte[] file = FixtureWebPEncoder.StillFile(new byte[6 * 5 * 4], new SizeI(6, 5));

        var info = WebPContainer.Read(file);

        Assert.False(info.Animated);
        Assert.Equal(new SizeI(6, 5), info.Canvas);
        var frame = Assert.Single(info.Frames);
        Assert.Equal((0, 0, new SizeI(6, 5)), (frame.X, frame.Y, frame.Size));
        Assert.Equal(file, frame.StillFile);
    }

    [Fact]
    public void AStillLossyFile_ReadsItsSizeFromTheKeyFrameHeader()
    {
        byte[] file = Riff(Chunk("VP8 ", Vp8Payload(40, 24)));

        var info = WebPContainer.Read(file);

        Assert.Equal(new SizeI(40, 24), info.Canvas);
        Assert.Equal(file, Assert.Single(info.Frames).StillFile);
    }

    [Fact]
    public void AStillWithVp8x_TakesItsCanvasFromThatChunk()
    {
        byte[] file = Riff(Vp8x(0x10, 33, 17), Chunk("ALPH", new byte[] { 0, 1, 2, 3, 4 }), Chunk("VP8 ", Vp8Payload(33, 17)));

        var info = WebPContainer.Read(file);

        Assert.False(info.Animated);
        Assert.Equal(new SizeI(33, 17), info.Canvas);
        Assert.Equal(file, Assert.Single(info.Frames).StillFile);
    }

    // The shape a third-party tool writes: an unknown chunk before the frames, an offset frame, a lossy frame
    // with alpha, and trailing metadata.
    [Fact]
    public void AnAnimatedFile_YieldsEachFrameWithItsOffsetDurationAndAStandaloneStill()
    {
        byte[] alph = Chunk("ALPH", new byte[] { 0, 1, 2, 3, 4 });
        byte[] vp8 = Chunk("VP8 ", Vp8Payload(16, 8));
        byte[] file = Riff(
            Vp8x(0x12, 64, 48),
            Chunk("ANIM", new byte[] { 1, 2, 3, 4 }, U16(3)),
            Chunk("XYZW", new byte[] { 9, 9, 9 }),
            Chunk("ANMF", AnmfPayload(5, 2, 20, 10, 120, 0x01, Vp8lChunk(20, 10))),
            Chunk("ANMF", AnmfPayload(0, 0, 16, 8, 40, 0x02, alph, vp8)),
            Chunk("EXIF", new byte[] { 1, 2 })
        );

        var info = WebPContainer.Read(file);

        Assert.True(info.Animated);
        Assert.Equal(new SizeI(64, 48), info.Canvas);
        Assert.Equal(3, info.LoopCount);
        Assert.Equal(2, info.Frames.Count);
        var first = info.Frames[0];
        Assert.Equal((10, 4, new SizeI(20, 10), 120), (first.X, first.Y, first.Size, first.DurationMs));
        Assert.Equal(Riff(Vp8lChunk(20, 10)), first.StillFile);
        var second = info.Frames[1];
        Assert.Equal((0, 0, new SizeI(16, 8), 40), (second.X, second.Y, second.Size, second.DurationMs));
        Assert.Equal(Riff(Vp8x(0x10, 16, 8), alph, vp8), second.StillFile);
    }

    [Fact]
    public void AnAnimatedFileWithNoAnimChunk_LoopsForever()
    {
        byte[] file = Riff(Vp8x(0x12, 8, 8), Chunk("ANMF", AnmfPayload(0, 0, 8, 8, 10, 0x02, Vp8lChunk(8, 8))));

        Assert.Equal(0, WebPContainer.Read(file).LoopCount);
    }

    public static TheoryData<string, byte[]> Malformed() =>
        new()
        {
            { "empty", [] },
            { "shorter than a RIFF header", Riff(Chunk("VP8L", new byte[8]))[..11] },
            { "wrong form type", [.. "RIFF"u8, 4, 0, 0, 0, .. "WAVE"u8] },
            { "riff size beyond the file", FixtureWebPEncoder.StillFile(new byte[16], new SizeI(2, 2))[..^3] },
            {
                "chunk overruns the file",
                Concat("RIFF"u8.ToArray(), U32(16), "WEBPVP8L"u8.ToArray(), U32(1000), new byte[] { 1, 2, 3, 4 })
            },
            { "animated, no frames", Riff(Vp8x(0x12, 8, 8), Chunk("ANIM", new byte[6])) },
            { "anmf too short", Riff(Vp8x(0x12, 8, 8), Chunk("ANMF", new byte[10])) },
            { "anmf with no image data", Riff(Vp8x(0x12, 8, 8), Chunk("ANMF", AnmfPayload(0, 0, 8, 8, 10, 0x02))) },
            { "no image chunk at all", Riff(Chunk("EXIF", new byte[4])) },
        };

    [Theory]
    [MemberData(nameof(Malformed))]
    public void AMalformedFile_ThrowsMalformedFileException(string label, byte[] file)
    {
        Assert.NotNull(label);
        Assert.Throws<MalformedFileException>(() => WebPContainer.Read(file));
    }
}
