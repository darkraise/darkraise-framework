using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Codecs.Gif;
using Darkraise.Imaging.Pixels;
using Darkraise.Imaging.Primitives;
using Darkraise.IO;
using Xunit;
using static Darkraise.Imaging.Tests.PngQa;

namespace Darkraise.Imaging.Tests.Codecs.Gif;

// Decodes through GifCodec and reads each delivered frame as a grid of one letter per pixel, rows separated by spaces:
// R red, B blue, G green, Y yellow, M magenta, '.' transparent (0, 0, 0, 0). Every expected grid is computed by hand.
public sealed class GifDecodeTests
{
    // Entries 0-4: red, blue, green, yellow, magenta; three unused entries pad the table to 8.
    private static readonly byte[] Table = [255, 0, 0, 0, 0, 255, 0, 255, 0, 255, 255, 0, 255, 0, 255, 0, 0, 0, 0, 0, 0, 0, 0, 0];

    private static readonly IImageCodec Codec = new GifCodec();

    private static string Grid(Cap cap)
    {
        Assert.Equal(PixelFormat.Rgba8, cap.Header!.Format);
        var rows = new List<string>();
        for (int y = 0; y < cap.Height; y++)
        {
            var row = new char[cap.Width];
            for (int x = 0; x < cap.Width; x++)
            {
                ReadOnlySpan<byte> p = cap.Pixels.AsSpan((y * cap.Stride) + (x * 4), 4);
                row[x] = (p[0], p[1], p[2], p[3]) switch
                {
                    (255, 0, 0, 255) => 'R',
                    (0, 0, 255, 255) => 'B',
                    (0, 255, 0, 255) => 'G',
                    (255, 255, 0, 255) => 'Y',
                    (255, 0, 255, 255) => 'M',
                    (0, 0, 0, 0) => '.',
                    _ => '?',
                };
            }
            rows.Add(new string(row));
        }
        return string.Join(' ', rows);
    }

    private static byte[] Fill(int width, int height, int index) => Enumerable.Repeat((byte)index, width * height).ToArray();

    // ---- disposal ---------------------------------------------------------------------------------------------------

    // 0: none (0, 1, 5-7); 1: background (2); 2: previous (3, and 4 read as 3).
    private static int Class(int disposal) =>
        disposal switch
        {
            2 => 1,
            3 or 4 => 2,
            _ => 0,
        };

    // Frame 2 by the disposal class of frame 1 and the transparency flag.
    private static readonly Dictionary<(int, bool), string> Frame2 = new()
    {
        [(0, false)] = "RRRR RBBR RBGG RRGG",
        [(0, true)] = "RRRR RRBR RBBG RRGG",
        [(1, false)] = "RRRR R..R R.GG RRGG",
        [(1, true)] = "RRRR R..R R..G RRGG",
        [(2, false)] = "RRRR RRRR RRGG RRGG",
        [(2, true)] = "RRRR RRRR RRRG RRGG",
    };

    // Frame 3 by the disposal classes of frames 1 and 2 and the transparency flag.
    private static readonly Dictionary<(int, int, bool), string> Frame3 = new()
    {
        [(0, 0, false)] = "YRRR RBBR RBGG RRGG",
        [(0, 0, true)] = "YRRR RRBR RBBG RRGG",
        [(1, 0, false)] = "YRRR R..R R.GG RRGG",
        [(1, 0, true)] = "YRRR R..R R..G RRGG",
        [(2, 0, false)] = "YRRR RRRR RRGG RRGG",
        [(2, 0, true)] = "YRRR RRRR RRRG RRGG",
        [(0, 1, false)] = "YRRR RBBR RB.. RR..",
        [(0, 1, true)] = "YRRR RRBR RB.. RR..",
        [(1, 1, false)] = "YRRR R..R R... RR..",
        [(1, 1, true)] = "YRRR R..R R... RR..",
        [(2, 1, false)] = "YRRR RRRR RR.. RR..",
        [(2, 1, true)] = "YRRR RRRR RR.. RR..",
        [(0, 2, false)] = "YRRR RBBR RBBR RRRR",
        [(0, 2, true)] = "YRRR RRBR RBBR RRRR",
        [(1, 2, false)] = "YRRR R..R R..R RRRR",
        [(1, 2, true)] = "YRRR R..R R..R RRRR",
        [(2, 2, false)] = "YRRR RRRR RRRR RRRR",
        [(2, 2, true)] = "YRRR RRRR RRRR RRRR",
    };

    public static TheoryData<int, int, bool> DisposalPairs()
    {
        var data = new TheoryData<int, int, bool>();
        for (int a = 0; a < 8; a++)
        for (int b = 0; b < 8; b++)
        {
            data.Add(a, b, false);
            data.Add(a, b, true);
        }
        return data;
    }

    // Frame 0 fills the 4x4 canvas red; frame 1 (disposal a) is blue at (1, 1), frame 2 (disposal b) green at (2, 2),
    // each 2x2 with its top-left pixel transparent (index 4) when the flag is on; frame 3 is one yellow pixel at (0, 0).
    [Theory]
    [MemberData(nameof(DisposalPairs))]
    public void Disposal_pairs_hand_computed(int a, int b, bool transparent)
    {
        int key = transparent ? 4 : -1;
        byte[] file = new GifStreamBuilder()
            .Header()
            .Screen(4, 4, Table)
            .GraphicControl(0)
            .Image(0, 0, 4, 4, Fill(4, 4, 0), minimumCodeSize: 3)
            .GraphicControl(a, key)
            .Image(1, 1, 2, 2, [(byte)(transparent ? 4 : 1), 1, 1, 1], minimumCodeSize: 3)
            .GraphicControl(b, key)
            .Image(2, 2, 2, 2, [(byte)(transparent ? 4 : 2), 2, 2, 2], minimumCodeSize: 3)
            .GraphicControl(0)
            .Image(0, 0, 1, 1, [3], minimumCodeSize: 3)
            .Trailer()
            .Build();

        (ImageInfo info, List<Cap> frames) = DecodeAll(Codec, file);

        Assert.Equal(4, info.FrameCount);
        Assert.Empty(info.Warnings);
        Assert.Equal("RRRR RRRR RRRR RRRR", Grid(frames[0]));
        Assert.Equal(Frame2[(Class(a), transparent)], Grid(frames[2]));
        Assert.Equal(Frame3[(Class(a), Class(b), transparent)], Grid(frames[3]));
    }

    [Fact]
    public void Restore_previous_over_a_cleared_region()
    {
        byte[] file = new GifStreamBuilder()
            .Header()
            .Screen(4, 4, Table)
            .Image(0, 0, 4, 4, Fill(4, 4, 0), minimumCodeSize: 3)
            .GraphicControl(2)
            .Image(1, 1, 2, 2, Fill(2, 2, 1), minimumCodeSize: 3)
            .GraphicControl(3)
            .Image(1, 1, 2, 2, Fill(2, 2, 2), minimumCodeSize: 3)
            .Image(0, 0, 1, 1, [3], minimumCodeSize: 3)
            .Trailer()
            .Build();

        (_, List<Cap> frames) = DecodeAll(Codec, file);

        Assert.Equal("RRRR RGGR RGGR RRRR", Grid(frames[2]));
        Assert.Equal("YRRR R..R R..R RRRR", Grid(frames[3]));
    }

    // Row (b): restore-to-previous on frame 0 restores the starting all-transparent canvas.
    [Theory]
    [InlineData(3)]
    [InlineData(4)]
    public void Restore_previous_on_frame_0_restores_transparent(int disposal)
    {
        byte[] file = new GifStreamBuilder()
            .Header()
            .Screen(4, 4, Table)
            .GraphicControl(disposal)
            .Image(0, 0, 4, 4, Fill(4, 4, 0), minimumCodeSize: 3)
            .Image(0, 0, 1, 1, [3], minimumCodeSize: 3)
            .Trailer()
            .Build();

        (_, List<Cap> frames) = DecodeAll(Codec, file);

        Assert.Equal("RRRR RRRR RRRR RRRR", Grid(frames[0]));
        Assert.Equal("Y... .... .... ....", Grid(frames[1]));
    }

    // ---- damage -----------------------------------------------------------------------------------------------------

    // At minimum code size 3 codes are 4 bits wide, packed LSB first, so a byte (clear 8 in its low nibble, a code in
    // its high nibble) draws one pixel and the table never grows. Each 4x4 row is one 5-byte sub-block: four pixels,
    // then two clear codes, so no pixel code ends on a sub-block's last bit (see Code_ending_the_last_readable_bit).
    private static byte Pixel(int code) => (byte)(8 | code << 4);

    private static byte[] Row(int first, int index, bool trailingClears = true) =>
        [
            (byte)(trailingClears ? 5 : 4),
            Pixel(first),
            Pixel(index),
            Pixel(index),
            Pixel(index),
            .. trailingClears ? new byte[] { 0x88 } : [],
        ];

    // A 4x4 frame of one index, row by row, ending with the end code (9) in a sub-block of its own; badRow starts with
    // code 15, past the table.
    private static byte[] Rows(int index, int badRow = -1) =>
        [.. Enumerable.Range(0, 4).SelectMany(r => Row(r == badRow ? 15 : index, index)), 1, Pixel(9)];

    private static GifStreamBuilder Frames(int count, int badFrame = -1)
    {
        GifStreamBuilder builder = new GifStreamBuilder().Header().Screen(4, 4, Table);
        for (int i = 0; i < count; i++)
            builder.ImageData(0, 0, 4, 4, 3, Rows(i, i == badFrame ? 1 : -1));
        return builder;
    }

    private const string R4 = "RRRR RRRR RRRR RRRR";
    private const string B4 = "BBBB BBBB BBBB BBBB";
    private const string G4 = "GGGG GGGG GGGG GGGG";
    private const string Y4 = "YYYY YYYY YYYY YYYY";

    public static TheoryData<string> DamageCases() =>
        ["cut-in-frame-3", "invalid-code-frame-2", "unknown-block-after-1", "no-trailer", "only-frame-cut"];

    [Theory]
    [MemberData(nameof(DamageCases))]
    public void Damage_recovers(string name)
    {
        GifStreamBuilder builder;
        byte[] file;
        string[] grids;
        string[] warnings;
        switch (name)
        {
            case "cut-in-frame-3":
                // Two complete row sub-blocks of frame 3, then the next one's length byte and one of its bytes.
                builder = Frames(4).Trailer();
                file = builder.Cut(builder.DataOffsets[3] + (2 * 6) + 2);
                grids = [R4, B4, G4, "YYYY YYYY GGGG GGGG"];
                warnings = ["gif.truncated"];
                break;
            case "invalid-code-frame-2":
                builder = Frames(4, badFrame: 2).Trailer();
                file = builder.Build();
                grids = [R4, B4, "GGGG BBBB BBBB BBBB", Y4];
                warnings = ["gif.corrupt-frame-data"];
                break;
            case "unknown-block-after-1":
                builder = Frames(2).Raw(0x99).ImageData(0, 0, 4, 4, 3, Rows(2)).Trailer();
                file = builder.Build();
                grids = [R4, B4];
                warnings = ["gif.unknown-block"];
                break;
            case "no-trailer":
                builder = Frames(4);
                file = builder.Build();
                grids = [R4, B4, G4, Y4];
                warnings = [];
                break;
            default:
                builder = Frames(1).Trailer();
                file = builder.Cut(builder.DataOffsets[0] + (2 * 6) + 2);
                grids = ["RRRR RRRR .... ...."];
                warnings = ["gif.truncated"];
                break;
        }

        (ImageInfo info, List<Cap> frames) = DecodeAll(Codec, file);

        Assert.Equal(grids, frames.Select(Grid));
        Assert.Equal(grids.Length, info.FrameCount);
        Assert.Equal(warnings, info.Warnings.Select(w => w.Code));
        if (name == "invalid-code-frame-2")
            Assert.StartsWith($"frame 2, image descriptor at byte {builder.ImageOffsets[2]}:", info.Warnings[0].Message);
        (ImageInfo last, Cap one) = DecodeOne(Codec, file, grids.Length - 1);
        Assert.Equal(grids[^1], Grid(one));
        Assert.Equal(warnings, last.Warnings.Select(w => w.Code));
    }

    // Row (m), libnsgif's lzw__read_code: a code ending on the last bit of a sub-block is read only when a complete,
    // non-empty sub-block follows, so a cut or the terminator there drops row 1's last pixel.
    [Theory]
    [InlineData("cut", "gif.truncated")]
    [InlineData("terminator", "gif.corrupt-frame-data")]
    public void Code_ending_the_last_readable_bit_is_dropped(string end, string warning)
    {
        GifStreamBuilder builder = Frames(1)
            .ImageData(
                0,
                0,
                4,
                4,
                3,
                [
                    .. Row(3, 3, trailingClears: false),
                    .. Row(3, 3, trailingClears: false),
                    .. end == "cut" ? new byte[] { 4, Pixel(3) } : [],
                ]
            );
        byte[] file = end == "cut" ? builder.Cut(builder.Length - 1) : builder.Trailer().Build();

        (ImageInfo info, List<Cap> frames) = DecodeAll(Codec, file);

        Assert.Equal("YYYY YYYR RRRR RRRR", Grid(frames[1]));
        Assert.Equal([warning], info.Warnings.Select(w => w.Code));
    }

    public static TheoryData<string, int> EndPoints() =>
        new()
        {
            { "graphic-control", 1 },
            { "application", 1 },
            { "metadata", 1 },
            { "local-table", 1 },
            { "after-local-table", 1 },
            { "data", 2 },
        };

    // Spec §3 Errors: each point where the input can end after frame 0 gives one gif.truncated and the same frame count
    // from Identify, Decode and DecodeFrames.
    [Theory]
    [MemberData(nameof(EndPoints))]
    public void End_points_agree(string point, int frameCount)
    {
        GifStreamBuilder builder = Frames(1);
        long start = builder.Length;
        long cut = point switch
        {
            "graphic-control" => builder.GraphicControl(0, -1, 5).Length - 3,
            "application" => builder.Netscape(3).Length - 3,
            "metadata" => builder.Xmp(Enumerable.Repeat((byte)'x', 300).ToArray()).Length - 20,
            // Inside the 12-byte local table after the 10-byte descriptor.
            "local-table" => builder.ImageData(0, 0, 4, 4, 3, Rows(1), Table[..12]).ImageOffsets[1] + 10 + 5,
            // The code size byte and the first length byte: fewer than three bytes after the table.
            "after-local-table" => builder.ImageData(0, 0, 4, 4, 3, Rows(1), Table[..12]).ImageOffsets[1] + 10 + 12 + 2,
            // One complete row sub-block, then a length byte and one byte of the next.
            _ => builder.ImageData(0, 0, 4, 4, 3, Rows(1)).DataOffsets[1] + 6 + 2,
        };
        Assert.True(cut > start);
        byte[] file = builder.Cut(cut);

        using IByteSource source = ByteSource.FromMemory(file);
        ImageInfo identified = Codec.Identify(source, DecodeLimits.Default, CancellationToken.None);
        (ImageInfo decoded, List<Cap> frames) = DecodeAll(Codec, file);
        (ImageInfo one, _) = DecodeOne(Codec, file, frameCount - 1);

        Assert.Equal(frameCount, identified.FrameCount);
        Assert.Equal(frameCount, decoded.FrameCount);
        Assert.Equal(frameCount, frames.Count);
        Assert.Equal(frameCount, one.FrameCount);
        Assert.Equal(["gif.truncated"], identified.Warnings.Select(w => w.Code));
        Assert.Equal(["gif.truncated"], decoded.Warnings.Select(w => w.Code));
        Assert.Equal(["gif.truncated"], one.Warnings.Select(w => w.Code));
    }

    // ---- limits -----------------------------------------------------------------------------------------------------

    // Frames of 16x16 tiling a 64x64 screen, each with the given disposal.
    private static byte[] Tiles(int frames, int disposal, int screen = 64)
    {
        GifStreamBuilder builder = new GifStreamBuilder().Header().Screen(screen, screen, Table[..12]);
        byte[] indices = Fill(16, 16, 1);
        int across = screen / 16;
        for (int i = 0; i < frames; i++)
        {
            builder.GraphicControl(disposal);
            builder.Image(i % across * 16, i / across % across * 16, 16, 16, indices);
        }
        return builder.Trailer().Build();
    }

    private static List<long> Requests(Action decode)
    {
        var requests = new List<long>();
        AllocationHook.Requested = requests.Add;
        try
        {
            decode();
        }
        finally
        {
            AllocationHook.Requested = null;
        }
        return requests;
    }

    private static ImageInfo DecodeFramesWith(byte[] file, DecodeLimits limits)
    {
        using IByteSource source = ByteSource.FromMemory(file);
        return Codec.DecodeFrames(source, new DecodeRequest { Limits = limits }, new NullFrames(), CancellationToken.None);
    }

    [Fact]
    public void Limits_charge_one_copy()
    {
        const long canvas = 64 * 64 * 4;
        const long copy = 16 * 16 * 4;
        byte[] file = Tiles(200, 3);
        long exact = canvas + copy + (200 * 16 * 16);

        List<long> requests = Requests(() => DecodeFramesWith(file, DecodeLimits.Default with { MaxDecompressedBytes = exact }));
        Assert.Equal(1, requests.Count(r => r == canvas));
        Assert.Equal(1, requests.Count(r => r == copy));

        Assert.Throws<ImageLimitExceededException>(() =>
            DecodeFramesWith(file, DecodeLimits.Default with { MaxDecompressedBytes = exact - 1 })
        );
    }

    [Fact]
    public void Limits_refuse_before_the_canvas_is_allocated()
    {
        byte[] file = Tiles(4, 3);
        const long canvasAndCopy = (64 * 64 * 4) + (16 * 16 * 4);
        List<long> requests = Requests(() =>
            Assert.Throws<ImageLimitExceededException>(() =>
                DecodeFramesWith(file, DecodeLimits.Default with { MaxDecompressedBytes = canvasAndCopy - 1 })
            )
        );
        Assert.DoesNotContain(requests, r => r >= 16 * 16 * 4);
    }

    [Fact]
    public void Limits_refuse_a_canvas_past_one_buffer()
    {
        byte[] file = new GifStreamBuilder()
            .Header()
            .Screen(65_535, 65_535, Table[..12])
            // Decision 7 (c), (d1): a screen over 2048 becomes 1x1, which the first frame grows to 65,535 x 65,535.
            .Image(65_534, 65_534, 1, 1, [1])
            .Trailer()
            .Build();
        var raised = new DecodeLimits { MaxPixels = long.MaxValue, MaxDecompressedBytes = long.MaxValue };
        using (IByteSource source = ByteSource.FromMemory(file))
            Assert.Equal(65_535, Codec.Identify(source, raised, CancellationToken.None).Width);

        List<long> requests = Requests(() => Assert.Throws<ImageLimitExceededException>(() => DecodeFramesWith(file, raised)));
        Assert.DoesNotContain(requests, r => r >= 65_536);
    }

    [Fact]
    public void Limits_charge_only_the_frames_a_decode_reaches()
    {
        byte[] file = Tiles(500, 0, screen: 16);
        var limits = DecodeLimits.Default with { MaxDecompressedBytes = (16 * 16 * 4) + (2 * 16 * 16) };

        (ImageInfo info, Cap frame) = DecodeOne(Codec, file, 0, limits);

        Assert.Equal(500, info.FrameCount);
        Assert.Equal(16, frame.Height);
        Assert.Throws<ImageLimitExceededException>(() => DecodeFramesWith(file, limits));
    }

    // ---- cancellation -----------------------------------------------------------------------------------------------

    private static byte[] TallDisposal() =>
        new GifStreamBuilder()
            .Header()
            .Screen(1, 600, Table[..12])
            .GraphicControl(2)
            .Image(0, 0, 1, 600, Fill(1, 600, 1))
            .Image(0, 0, 1, 1, [2])
            .Trailer()
            .Build();

    [Fact]
    public void Disposal_checks_cancellation()
    {
        byte[] file = TallDisposal();
        var checks = new List<(GifCheckpoint Point, long Value)>();
        GifCheckpoints.Hook = (point, value) => checks.Add((point, value));
        try
        {
            DecodeFramesWith(file, DecodeLimits.Default);
        }
        finally
        {
            GifCheckpoints.Hook = null;
        }
        Assert.Equal([0L, 256L, 512L], checks.Where(c => c.Point == GifCheckpoint.Disposal).Select(c => c.Value));
        Assert.Equal([0L, 1L], checks.Where(c => c.Point == GifCheckpoint.Frame).Select(c => c.Value));

        using var cts = new CancellationTokenSource();
        var seen = new List<long>();
        GifCheckpoints.Hook = (point, value) =>
        {
            if (point != GifCheckpoint.Disposal)
                return;
            seen.Add(value);
            cts.Cancel();
        };
        try
        {
            using IByteSource source = ByteSource.FromMemory(file);
            Assert.ThrowsAny<OperationCanceledException>(() =>
                Codec.DecodeFrames(source, new DecodeRequest(), new NullFrames(), cts.Token)
            );
        }
        finally
        {
            GifCheckpoints.Hook = null;
        }
        Assert.Equal([0L], seen);
    }

    // ---- delivery ---------------------------------------------------------------------------------------------------

    // Five full-canvas frames: red, blue, green, yellow, red, with delays 0, 1, 7, 2 and 3 centiseconds.
    private static byte[] Five()
    {
        GifStreamBuilder builder = new GifStreamBuilder().Header().Screen(4, 4, Table);
        int[] delays = [0, 1, 7, 2, 3];
        for (int i = 0; i < 5; i++)
        {
            builder.GraphicControl(0, -1, delays[i]);
            builder.Image(0, 0, 4, 4, [.. Fill(4, 4, i % 4)[..15], 4], minimumCodeSize: 3);
        }
        return builder.Trailer().Build();
    }

    [Fact]
    public void Frames_deliver_by_the_contract()
    {
        byte[] file = Five();

        (_, List<Cap> from2) = DecodeAll(Codec, file, new DecodeRequest { Frame = 2 });
        Assert.Equal([2, 3, 4], from2.Select(f => f.Index));
        Assert.Equal(["GGGG GGGG GGGG GGGM", "YYYY YYYY YYYY YYYM", "RRRR RRRR RRRR RRRM"], from2.Select(Grid));

        using (IByteSource source = ByteSource.FromMemory(file))
        {
            var collector = new FrameCollector { StopAt = 3 };
            Codec.DecodeFrames(source, new DecodeRequest { Frame = 2 }, collector, CancellationToken.None);
            Assert.Equal("begin 2", collector.Log[0]);
            Assert.Equal("begin 3", collector.Log[^1]);
            Cap only = Assert.Single(collector.Frames);
            Assert.Equal(2, only.Index);
            Assert.Equal(only.Height, only.Rows);
        }

        var region = new RectI(2, 2, 2, 2);
        (_, List<Cap> cropped) = DecodeAll(Codec, file, new DecodeRequest { Region = region });
        Assert.All(cropped, f => Assert.Equal(region, f.Header!.Extent));
        Assert.Equal(["RR RM", "BB BM", "GG GM", "YY YM", "RR RM"], cropped.Select(Grid));

        byte[] still = new GifStreamBuilder()
            .Header()
            .Screen(4, 4, Table)
            .GraphicControl(0, -1, 50)
            .Image(0, 0, 4, 4, Fill(4, 4, 1), minimumCodeSize: 3)
            .Trailer()
            .Build();
        (ImageInfo stillInfo, List<Cap> stillFrames) = DecodeAll(Codec, still);
        Assert.Equal(1, stillInfo.FrameCount);
        Assert.Null(stillInfo.Animation);
        Assert.Equal(TimeSpan.Zero, Assert.Single(stillFrames).Delay);
    }

    [Fact]
    public void Delays_read_back_as_stored()
    {
        (ImageInfo info, List<Cap> frames) = DecodeAll(Codec, Five());

        TimeSpan[] expected = [.. new[] { 0, 10, 70, 20, 30 }.Select(ms => TimeSpan.FromMilliseconds(ms))];
        Assert.Equal(expected, frames.Select(f => f.Delay));
        Assert.Equal(expected, info.Animation!.FrameDelays);
    }

    [Fact]
    public void Frame_out_of_range_throws()
    {
        byte[] file = Five();
        Assert.Throws<ArgumentOutOfRangeException>(() => DecodeOne(Codec, file, 5));
        using IByteSource source = ByteSource.FromMemory(file);
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            Codec.DecodeFrames(source, new DecodeRequest { Frame = 5 }, new NullFrames(), CancellationToken.None)
        );
    }

    private sealed class BgraSink : IFormatChoosingSink
    {
        public ImageHeader? Header { get; private set; }
        public byte[] Pixels { get; private set; } = [];

        public PixelFormat ChooseFormat(PixelFormat native, IReadOnlyList<PixelFormat> available)
        {
            Assert.Equal(PixelFormat.Rgba8, native);
            Assert.Equal([PixelFormat.Rgba8, PixelFormat.Bgra8], available);
            return PixelFormat.Bgra8;
        }

        public void Begin(ImageHeader header)
        {
            Header = header;
            Pixels = new byte[header.Extent.Width * header.Extent.Height * 4];
        }

        public void WriteRows(int plane, int y, int rowCount, ReadOnlySpan<byte> rows, int stride)
        {
            int rowBytes = Header!.Extent.Width * 4;
            for (int r = 0; r < rowCount; r++)
                rows.Slice(r * stride, rowBytes).CopyTo(Pixels.AsSpan((y + r) * rowBytes));
        }
    }

    [Fact]
    public void Bgra8_choice_swaps_channels()
    {
        byte[] file = Five();
        var request = new DecodeRequest { Frame = 4, Region = new RectI(1, 1, 3, 3) };
        Cap rgba = DecodeAll(Codec, file, request).Frames[0];

        var bgra = new BgraSink();
        using IByteSource source = ByteSource.FromMemory(file);
        Codec.Decode(source, request, bgra, CancellationToken.None);

        Assert.Equal(PixelFormat.Bgra8, bgra.Header!.Format);
        byte[] swapped = (byte[])rgba.Pixels.Clone();
        for (int i = 0; i < swapped.Length; i += 4)
            (swapped[i], swapped[i + 2]) = (swapped[i + 2], swapped[i]);
        Assert.Equal(swapped, bgra.Pixels);
    }
}
