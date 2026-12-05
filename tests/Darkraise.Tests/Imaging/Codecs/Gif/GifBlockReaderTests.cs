using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Codecs.Gif;
using Darkraise.Imaging.Pixels;
using Darkraise.IO;
using Xunit;

namespace Darkraise.Imaging.Tests.Codecs.Gif;

public sealed class GifBlockReaderTests
{
    private static readonly GifCodec Codec = new();

    private static readonly byte[] Gray4 = [0, 0, 0, 85, 85, 85, 170, 170, 170, 255, 255, 255];

    private static GifFile Walk(byte[] file, DecodeLimits? limits = null) =>
        GifBlockReader.Read(ByteSource.FromMemory(file), limits ?? DecodeLimits.Default, CancellationToken.None);

    private static ImageInfo Identify(byte[] file, DecodeLimits? limits = null) =>
        Codec.Identify(ByteSource.FromMemory(file), limits ?? DecodeLimits.Default, CancellationToken.None);

    private static GifStreamBuilder Start(int width = 8, int height = 8, string version = "89a") =>
        new GifStreamBuilder().Header(version).Screen(width, height, Gray4);

    // A 2x2 frame at (x, y) of indices 0-3.
    private static GifStreamBuilder Frame(GifStreamBuilder gif, int x = 0, int y = 0) => gif.Image(x, y, 2, 2, [0, 1, 2, 3]);

    // A 16x16 frame whose data spans several bytes of one sub-block.
    private static GifStreamBuilder BigFrame(GifStreamBuilder gif) =>
        gif.Image(0, 0, 16, 16, [.. Enumerable.Range(0, 256).Select(i => (byte)((i * 7 + i / 16) % 4))]);

    [Fact]
    public void Walk_records_every_frame()
    {
        byte[] local = [10, 20, 30, 40, 50, 60, 70, 80, 90, 100, 110, 120];
        var gif = Start(16, 16)
            .GraphicControl(disposal: 1, delayCs: 0)
            .Image(0, 0, 2, 2, [0, 1, 2, 3])
            .GraphicControl(disposal: 2, transparentIndex: 5, delayCs: 1)
            .Image(1, 1, 2, 2, [3, 2, 1, 0], localTable: local)
            .GraphicControl(disposal: 3, delayCs: 65_535)
            .Image(2, 3, 4, 5, [.. Enumerable.Range(0, 20).Select(i => (byte)(i % 4))], interlaced: true)
            .Trailer();

        GifFile file = Walk(gif.Build());

        Assert.Equal(3, file.Frames.Count);
        (int X, int Y, int W, int H, bool Interlaced, int Disposal, int Transparent, int Delay)[] expected =
        [
            (0, 0, 2, 2, false, 1, -1, 0),
            (1, 1, 2, 2, false, 2, 5, 1),
            (2, 3, 4, 5, true, 3, -1, 65_535),
        ];
        for (int i = 0; i < 3; i++)
        {
            GifFrameRecord frame = file.Frames[i];
            var e = expected[i];
            Assert.Equal(gif.ImageOffsets[i], frame.DescriptorOffset);
            Assert.Equal((e.X, e.Y, e.W, e.H), (frame.X, frame.Y, frame.Width, frame.Height));
            Assert.Equal(e.Interlaced, frame.Interlaced);
            Assert.Equal(e.Disposal, frame.Disposal);
            Assert.Equal(e.Transparent, frame.TransparentIndex);
            Assert.Equal(e.Delay, frame.DelayCs);
            Assert.Equal(2, frame.MinimumCodeSize);
            Assert.Equal(gif.DataOffsets[i], frame.FirstSubBlockOffset);
            Assert.False(frame.CutOff);
        }
        Assert.Null(file.Frames[0].LocalTable);
        Assert.Equal(local, file.Frames[1].LocalTable);
        Assert.Null(file.Frames[2].LocalTable);
        Assert.Equal(Gray4, file.GlobalTable);
        Assert.Equal((16, 16), (file.CanvasWidth, file.CanvasHeight));
        Assert.Empty(file.Warnings);
    }

    public static TheoryData<string, int, int> LoopRows =>
        new()
        {
            { "none", 0, 1 },
            { "NETSCAPE2.0", 0, 0 },
            { "NETSCAPE2.0", 1, 2 },
            { "NETSCAPE2.0", 3, 4 },
            { "ANIMEXTS1.0", 3, 4 },
        };

    [Theory]
    [MemberData(nameof(LoopRows))]
    public void Identify_reports_animation_and_loop(string block, int count, int loopCount)
    {
        var gif = Start();
        if (block == "NETSCAPE2.0")
            gif.Netscape(count);
        else if (block == "ANIMEXTS1.0")
            gif.AnimExts(count);
        foreach (int delay in (int[])[0, 1, 65_535])
            Frame(gif.GraphicControl(delayCs: delay));

        ImageInfo info = Identify(gif.Trailer().Build());

        Assert.Equal(3, info.FrameCount);
        Assert.NotNull(info.Animation);
        Assert.Equal(loopCount, info.Animation.LoopCount);
        Assert.Equal(
            [TimeSpan.Zero, TimeSpan.FromMilliseconds(10), TimeSpan.FromMilliseconds(655_350)],
            info.Animation.FrameDelays
        );
        Assert.Equal(PixelFormat.Rgba8, info.PixelFormat);
        Assert.Equal(8, info.BitsPerSample);
        Assert.Equal("gif", info.FormatId);
        Assert.Empty(info.Warnings);

        var still = Start();
        if (block == "NETSCAPE2.0")
            still.Netscape(count);
        ImageInfo one = Identify(Frame(still.GraphicControl(delayCs: 7)).Trailer().Build());
        Assert.Equal(1, one.FrameCount);
        Assert.Null(one.Animation);
    }

    [Theory]
    [InlineData("unknown-block")]
    [InlineData("cut-in-frame-3")]
    [InlineData("no-trailer")]
    public void Structural_warnings(string kind)
    {
        var gif = Start();
        Frame(Frame(gif));
        byte[] file;
        int frames;
        DecodeWarning? warning;
        switch (kind)
        {
            case "unknown-block":
                gif.Raw(0x2A, 1, 2, 3);
                Frame(gif).Trailer();
                file = gif.Build();
                frames = 2;
                warning = new DecodeWarning("gif.unknown-block", $"unknown block introducer 0x2a at byte {gif.BlockOffsets[2]}");
                break;
            case "cut-in-frame-3":
                BigFrame(Frame(gif)).Trailer();
                long cut = gif.DataOffsets[3] + 4;
                file = gif.Cut(cut);
                frames = 4;
                warning = new DecodeWarning("gif.truncated", $"the input ends at byte {cut} inside the image data of frame 3");
                break;
            default:
                file = gif.Build();
                frames = 2;
                warning = null;
                break;
        }

        ImageInfo info = Identify(file);

        Assert.Equal(frames, info.FrameCount);
        if (warning is null)
            Assert.Empty(info.Warnings);
        else
            Assert.Equal(warning, Assert.Single(info.Warnings));
        Assert.Equal(info.Warnings, Walk(file).Warnings);
    }

    [Theory]
    [InlineData("graphic-control", 2, 1)]
    [InlineData("application", 2, 1)]
    [InlineData("xmp", 2, 1)]
    [InlineData("comment", 2, 1)]
    [InlineData("loop-block-inside-17-bytes", 2, 1)]
    [InlineData("loop-block-after-17-bytes", 2, 4)]
    [InlineData("local-table", 2, 1)]
    [InlineData("two-bytes-after-table", 2, 1)]
    [InlineData("three-bytes-after-table", 3, 1)]
    [InlineData("data", 3, 1)]
    public void Truncation_points_give_the_closed_list(string point, int frameCount, int loopCount)
    {
        var gif = Start();
        Frame(gif.GraphicControl(delayCs: 5));
        Frame(gif.GraphicControl(delayCs: 6));
        long cut;
        switch (point)
        {
            case "graphic-control":
                gif.GraphicControl(delayCs: 9);
                cut = gif.BlockOffsets[^1] + 5;
                break;
            case "application":
                gif.Application("ABCDEFGH1.0", GifStreamBuilder.SubBlocks(new byte[40]));
                cut = gif.BlockOffsets[^1] + 30;
                break;
            case "xmp":
                gif.Xmp("<x:xmpmeta/>"u8);
                cut = gif.BlockOffsets[^1] + 100;
                break;
            case "comment":
                gif.Comment("a comment the input cuts");
                cut = gif.BlockOffsets[^1] + 10;
                break;
            case "loop-block-inside-17-bytes":
                gif.Netscape(3);
                cut = gif.BlockOffsets[^1] + 17;
                break;
            case "loop-block-after-17-bytes":
                gif.Netscape(3);
                cut = gif.BlockOffsets[^1] + 18;
                break;
            case "local-table":
                gif.Image(0, 0, 2, 2, [0, 1, 2, 3], localTable: Gray4);
                cut = gif.ImageOffsets[2] + 10 + 6;
                break;
            case "two-bytes-after-table":
                gif.GraphicControl(delayCs: 9).Image(0, 0, 2, 2, [0, 1, 2, 3], localTable: Gray4);
                cut = gif.DataOffsets[2] + 1;
                break;
            case "three-bytes-after-table":
                gif.Image(0, 0, 2, 2, [0, 1, 2, 3], localTable: Gray4);
                cut = gif.DataOffsets[2] + 2;
                break;
            default:
                BigFrame(gif);
                cut = gif.DataOffsets[2] + 6;
                break;
        }
        byte[] file = gif.Cut(cut);

        GifFile walk = Walk(file);
        ImageInfo info = Identify(file);

        Assert.Equal(frameCount, walk.Frames.Count);
        Assert.Equal(frameCount, info.FrameCount);
        Assert.Equal(loopCount, walk.LoopCount);
        Assert.Equal(loopCount, info.Animation!.LoopCount);
        Assert.Equal([5, 6], walk.Frames.Take(2).Select(f => f.DelayCs));
        Assert.Null(walk.Xmp);
        DecodeWarning warning = Assert.Single(info.Warnings);
        Assert.Equal("gif.truncated", warning.Code);
        Assert.StartsWith($"the input ends at byte {cut} inside ", warning.Message, StringComparison.Ordinal);
        Assert.Equal(frameCount == 3, walk.Frames[^1].CutOff);
        Assert.All(walk.Frames.Take(2), f => Assert.False(f.CutOff));
    }

    public static TheoryData<string, byte[], Type?> RefusalRows()
    {
        byte[] good = Frame(Start()).Trailer().Build();
        byte[] notGif = [.. good];
        notGif[3] = (byte)'7';
        var localTable = Start().Image(0, 0, 2, 2, [0, 1, 2, 3], localTable: Gray4);
        var twoBytes = Start().Image(0, 0, 2, 2, [0, 1, 2, 3], localTable: Gray4);
        return new TheoryData<string, byte[], Type?>
        {
            { "not-gif8", notGif, typeof(MalformedFileException) },
            { "header-cut", good[..5], typeof(MalformedFileException) },
            { "screen-cut", good[..10], typeof(MalformedFileException) },
            { "trailer-no-frame", Start().Trailer().Build(), typeof(MalformedFileException) },
            { "end-no-frame", Start().Comment("only a comment").Build(), typeof(MalformedFileException) },
            { "unknown-block-no-frame", Start().Raw(0x2A, 0, 0).Build(), typeof(MalformedFileException) },
            { "first-image-local-table-cut", localTable.Cut(localTable.ImageOffsets[0] + 12), typeof(MalformedFileException) },
            { "first-image-two-bytes-after-table", twoBytes.Cut(twoBytes.DataOffsets[0] + 1), typeof(MalformedFileException) },
            { "version-88a", Frame(Start(version: "88a")).Trailer().Build(), null },
            { "version-90a", Frame(Start(version: "90a")).Trailer().Build(), typeof(MalformedFileException) },
            { "version-8zz", Frame(Start(version: "8zz")).Trailer().Build(), null },
        };
    }

    [Theory]
    [MemberData(nameof(RefusalRows))]
    public void Refusals(string name, byte[] file, Type? exception)
    {
        if (exception is null)
        {
            ImageInfo info = Identify(file);
            Assert.Equal(1, info.FrameCount);
            Assert.Empty(info.Warnings);
            return;
        }
        Exception thrown = Assert.ThrowsAny<Exception>(() => Identify(file));
        Assert.True(thrown.GetType() == exception, $"{name}: {thrown.GetType().Name}: {thrown.Message}");
    }

    [Theory]
    [InlineData("frames")]
    [InlineData("screen-width")]
    [InlineData("screen-height")]
    [InlineData("descriptor-pixels")]
    public void Limits_before_allocation(string limit)
    {
        byte[] wideTable = new byte[768];
        (byte[] file, DecodeLimits limits) = limit switch
        {
            "frames" => (Frame(Frame(Frame(Frame(Start())))).Trailer().Build(), DecodeLimits.Default with { MaxFrames = 3 }),
            "screen-width" => (
                Frame(new GifStreamBuilder().Header().Screen(101, 4, wideTable)).Trailer().Build(),
                DecodeLimits.Default with
                {
                    MaxWidth = 100,
                }
            ),
            "screen-height" => (
                Frame(new GifStreamBuilder().Header().Screen(4, 101, wideTable)).Trailer().Build(),
                DecodeLimits.Default with
                {
                    MaxHeight = 100,
                }
            ),
            _ => (
                Start(10, 10)
                    .ImageData(0, 0, 20, 20, 2, GifStreamBuilder.SubBlocks(new byte[200]), localTable: wideTable)
                    .Trailer()
                    .Build(),
                DecodeLimits.Default with
                {
                    MaxPixels = 100,
                }
            ),
        };
        long largest = 0;
        AllocationHook.Requested = bytes => largest = Math.Max(largest, bytes);
        try
        {
            Assert.Throws<ImageLimitExceededException>(() => Walk(file, limits));
        }
        finally
        {
            AllocationHook.Requested = null;
        }
        Assert.True(largest <= 1024, $"largest allocation {largest}");
        Assert.Equal(limit == "frames" ? 4 : 1, Walk(file).Frames.Count);
    }

    [Fact]
    public void Walk_checks_cancellation()
    {
        var comments = Start();
        for (int i = 0; i < 5_000; i++)
            comments.Comment("c");
        byte[] manyBlocks = Frame(comments).Trailer().Build();
        List<long> checks = Record(manyBlocks);
        Assert.Contains(comments.BlockOffsets[4_095], checks);

        var large = Start().Extension(0xFE, new byte[3 * 1024 * 1024]);
        byte[] largeBlocks = Frame(large).Trailer().Build();
        checks = Record(largeBlocks);
        Assert.True(checks.Count >= 3, $"{checks.Count} checks");
        long previous = 0;
        foreach (long offset in checks.Append(largeBlocks.Length))
        {
            Assert.True(offset - previous <= 1024 * 1024 + 256, $"a gap of {offset - previous} bytes before {offset}");
            previous = offset;
        }

        using var cts = new CancellationTokenSource();
        int calls = 0;
        GifCheckpoints.Hook = (point, _) =>
        {
            if (point != GifCheckpoint.Walk)
                return;
            calls++;
            cts.Cancel();
        };
        try
        {
            Assert.Throws<OperationCanceledException>(() =>
                GifBlockReader.Read(ByteSource.FromMemory(manyBlocks), DecodeLimits.Default, cts.Token)
            );
        }
        finally
        {
            GifCheckpoints.Hook = null;
        }
        Assert.Equal(1, calls);
    }

    private static List<long> Record(byte[] file)
    {
        var checks = new List<long>();
        GifCheckpoints.Hook = (point, value) =>
        {
            if (point == GifCheckpoint.Walk)
                checks.Add(value);
        };
        try
        {
            Walk(file);
        }
        finally
        {
            GifCheckpoints.Hook = null;
        }
        return checks;
    }

    [Theory]
    [InlineData("zero-width", 0, 4, 1, 1, 3, 2, 4, 3)]
    [InlineData("zero-height", 4, 0, 1, 1, 3, 2, 4, 3)]
    [InlineData("first-frame-outside", 4, 4, 2, 2, 3, 3, 5, 5)]
    [InlineData("87a-first-frame-not-the-screen", 6, 6, 1, 1, 2, 2, 6, 6)]
    [InlineData("monitor-size-640x480", 640, 480, 0, 0, 3, 2, 3, 2)]
    [InlineData("side-over-2048", 3000, 10, 0, 0, 2, 2, 2, 2)]
    public void Canvas_follows_the_record(
        string row,
        int screenWidth,
        int screenHeight,
        int x,
        int y,
        int width,
        int height,
        int canvasWidth,
        int canvasHeight
    )
    {
        var gif = new GifStreamBuilder()
            .Header(row.StartsWith("87a", StringComparison.Ordinal) ? "87a" : "89a")
            .Screen(screenWidth, screenHeight, Gray4)
            .Image(x, y, width, height, new byte[width * height]);
        // A later frame outside the canvas does not grow it (row (d2)).
        byte[] file = gif.Image(canvasWidth, canvasHeight, 2, 2, [0, 1, 2, 3]).Trailer().Build();

        GifFile walk = Walk(file);
        ImageInfo info = Identify(file);

        Assert.Equal((screenWidth, screenHeight), (walk.ScreenWidth, walk.ScreenHeight));
        Assert.Equal((canvasWidth, canvasHeight), (walk.CanvasWidth, walk.CanvasHeight));
        Assert.Equal((canvasWidth, canvasHeight), (info.Width, info.Height));
    }
}
