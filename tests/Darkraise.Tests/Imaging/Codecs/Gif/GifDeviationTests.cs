using System.Globalization;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Codecs.Gif;
using Darkraise.Imaging.Pixels;
using Darkraise.Imaging.Tests.Conformance;
using Darkraise.IO;
using Xunit;
using static Darkraise.Imaging.Tests.PngQa;

namespace Darkraise.Imaging.Tests.Codecs.Gif;

// The conformance/gif cases source.json excludes, where the decoder deliberately differs from libnsgif (spec Decision
// 7, register row 6). Each is rebuilt with the generator's structure (gif_generate.py), with fixed indices where the
// generator draws random ones, and decoded to pixels computed by hand. Grids hold one letter per pixel, rows separated by
// spaces: K black, R red, G green, B blue, '.' transparent (0, 0, 0, 0).
public sealed class GifDeviationTests
{
    // gif_generate.py's RGBG: black, red, green, blue.
    private static readonly byte[] Rgbg = [0, 0, 0, 255, 0, 0, 0, 255, 0, 0, 0, 255];

    private static readonly byte[] RedGreen = [255, 0, 0, 0, 255, 0];

    private static readonly IImageCodec Codec = new GifCodec();

    private static readonly string[] BackgroundIds = ["d7-a-notrans-global", "d7-a-notrans-noglobal"];

    private static readonly string[] DisposeIds =
    [
        .. Enumerable
            .Range(0, 64)
            .Select(n => (A: n / 8, B: n % 8))
            .Where(p => p.A == 2 || p.B == 2)
            .Select(p => $"dispose-{p.A}-{p.B}-t0"),
    ];

    private static readonly string[] CodeSizeIds =
    [
        "d7-g-code-size-0",
        "d7-g-code-size-9",
        "d7-g-code-size-10",
        "d7-g-code-size-11",
        "d7-g-code-size-12",
        "d7-g-code-size-255",
    ];

    private static readonly string[] CodeSizeOneIds = ["d7-g-code-size-1"];

    private static readonly string[] VersionIds = ["d7-i-version-90a"];

    public static TheoryData<string> BackgroundCases => [.. BackgroundIds];

    public static TheoryData<string> DisposeCases => [.. DisposeIds];

    public static TheoryData<string> CodeSizeCases => [.. CodeSizeIds];

    public static TheoryData<string> CodeSizeOneCases => [.. CodeSizeOneIds];

    public static TheoryData<string> VersionCases => [.. VersionIds];

    [Fact]
    public void Every_excluded_case_has_a_test()
    {
        string[] tested = [.. BackgroundIds, .. DisposeIds, .. CodeSizeIds, .. CodeSizeOneIds, .. VersionIds];

        Assert.Equal(tested.Order(StringComparer.Ordinal), GifCorpus.Excluded.Order(StringComparer.Ordinal));
    }

    // Row (a), A32: libnsgif fills a disposed frame without the transparency flag with the opaque background colour
    // (blue, index 3, in the global case); the decoder clears it to transparent, as browsers do.
    [Theory]
    [MemberData(nameof(BackgroundCases))]
    public void Background_disposal_without_transparency_clears_to_transparent(string id)
    {
        bool global = id == "d7-a-notrans-global";
        var builder = new GifStreamBuilder().Header();
        if (global)
        {
            builder
                .Screen(4, 4, Rgbg, background: 3)
                .GraphicControl(2, delayCs: 10)
                .Image(0, 0, 4, 4, Fill(16, 1))
                .GraphicControl(1, delayCs: 10)
                .Image(0, 0, 1, 1, [2]);
        }
        else
        {
            builder
                .Screen(4, 4)
                .GraphicControl(2, delayCs: 10)
                .Image(0, 0, 4, 4, Fill(16, 0), localTable: RedGreen)
                .GraphicControl(1, delayCs: 10)
                .Image(0, 0, 1, 1, [1], localTable: RedGreen);
        }

        (ImageInfo info, List<Cap> frames) = DecodeAll(Codec, builder.Trailer().Build());

        Assert.Empty(info.Warnings);
        Assert.Equal(["RRRR RRRR RRRR RRRR", "G... .... .... ...."], frames.Select(Grid));
    }

    // 0: none (0, 1, 5-7); 1: background (2); 2: previous (3, and 4 read as 3).
    private static int Class(int disposal) =>
        disposal switch
        {
            2 => 1,
            3 or 4 => 2,
            _ => 0,
        };

    // The 8x8 canvas after frame 2 (blue at (3, 2), 4x5) by the class of frame 1's disposal (green at (1, 1), 5x4).
    private static readonly Dictionary<int, string> DisposeFrame2 = new()
    {
        [0] = "RRRRRRRR RGGGGGRR RGGBBBBR RGGBBBBR RGGBBBBR RRRBBBBR RRRBBBBR RRRRRRRR",
        [1] = "RRRRRRRR R.....RR R..BBBBR R..BBBBR R..BBBBR RRRBBBBR RRRBBBBR RRRRRRRR",
        [2] = "RRRRRRRR RRRRRRRR RRRBBBBR RRRBBBBR RRRBBBBR RRRBBBBR RRRBBBBR RRRRRRRR",
    };

    // Frame 3 (one red pixel at (0, 0), over red) by the classes of frames 1 and 2, for the pairs holding a disposal 2.
    private static readonly Dictionary<(int, int), string> DisposeFrame3 = new()
    {
        [(1, 0)] = "RRRRRRRR R.....RR R..BBBBR R..BBBBR R..BBBBR RRRBBBBR RRRBBBBR RRRRRRRR",
        [(1, 1)] = "RRRRRRRR R.....RR R......R R......R R......R RRR....R RRR....R RRRRRRRR",
        [(1, 2)] = "RRRRRRRR R.....RR R.....RR R.....RR R.....RR RRRRRRRR RRRRRRRR RRRRRRRR",
        [(0, 1)] = "RRRRRRRR RGGGGGRR RGG....R RGG....R RGG....R RRR....R RRR....R RRRRRRRR",
        [(2, 1)] = "RRRRRRRR RRRRRRRR RRR....R RRR....R RRR....R RRR....R RRR....R RRRRRRRR",
    };

    // Row (a), A32, on the disposal matrix: frame 0 fills the canvas red, frames 1 and 2 are solid green and blue (the
    // generator draws random indices there), none with the transparency flag.
    [Theory]
    [MemberData(nameof(DisposeCases))]
    public void Disposal_pair_without_transparency(string id)
    {
        string[] parts = id.Split('-');
        int a = int.Parse(parts[1], CultureInfo.InvariantCulture);
        int b = int.Parse(parts[2], CultureInfo.InvariantCulture);
        byte[] file = new GifStreamBuilder()
            .Header()
            .Screen(8, 8, Rgbg)
            .GraphicControl(0, delayCs: 5)
            .Image(0, 0, 8, 8, Fill(64, 1))
            .GraphicControl(a, delayCs: 5)
            .Image(1, 1, 5, 4, Fill(20, 2))
            .GraphicControl(b, delayCs: 5)
            .Image(3, 2, 4, 5, Fill(20, 3))
            .GraphicControl(0, delayCs: 5)
            .Image(0, 0, 1, 1, [1])
            .Trailer()
            .Build();

        (ImageInfo info, List<Cap> frames) = DecodeAll(Codec, file);

        Assert.Equal(4, info.FrameCount);
        Assert.Empty(info.Warnings);
        Assert.Equal("RRRRRRRR RRRRRRRR RRRRRRRR RRRRRRRR RRRRRRRR RRRRRRRR RRRRRRRR RRRRRRRR", Grid(frames[0]));
        Assert.Equal("RRRRRRRR RGGGGGRR RGGGGGRR RGGGGGRR RGGGGGRR RRRRRRRR RRRRRRRR RRRRRRRR", Grid(frames[1]));
        Assert.Equal(DisposeFrame2[Class(a)], Grid(frames[2]));
        Assert.Equal(DisposeFrame3[(Class(a), Class(b))], Grid(frames[3]));
    }

    // Row (g): libnsgif decodes code sizes 0 and 9-11 and ends its walk at 12 or more; the decoder keeps the middle
    // frame's region unchanged with one gif.corrupt-frame-data and decodes the frame after it. The decoder reads no
    // code after an out-of-range code size, so every size past 8 carries the generator's three bytes for 12 and more;
    // size 0 carries the generator's 1-bit literal stream.
    [Theory]
    [MemberData(nameof(CodeSizeCases))]
    public void Code_size_outside_1_to_8_keeps_the_region(string id)
    {
        int size = int.Parse(id["d7-g-code-size-".Length..], CultureInfo.InvariantCulture);
        byte[] data = size == 0 ? [2, 0x55, 0x00] : [3, 0x55, 0xAA, 0x55];
        GifStreamBuilder builder = new GifStreamBuilder()
            .Header()
            .Screen(4, 4, Rgbg)
            .GraphicControl(1, delayCs: 10)
            .Image(0, 0, 4, 4, Fill(16, 2))
            .GraphicControl(1, delayCs: 10)
            .ImageData(1, 1, 2, 2, size, data)
            .GraphicControl(1, delayCs: 10)
            .Image(0, 0, 1, 1, [1])
            .Trailer();
        byte[] file = builder.Build();

        (ImageInfo info, List<Cap> frames) = DecodeAll(Codec, file);

        Assert.Equal(["GGGG GGGG GGGG GGGG", "GGGG GGGG GGGG GGGG", "RGGG GGGG GGGG GGGG"], frames.Select(Grid));
        DecodeWarning warning = Assert.Single(info.Warnings);
        Assert.Equal("gif.corrupt-frame-data", warning.Code);
        Assert.StartsWith($"frame 1, image descriptor at byte {builder.ImageOffsets[1]}:", warning.Message);
        using IByteSource source = ByteSource.FromMemory(file);
        ImageInfo identified = Codec.Identify(source, DecodeLimits.Default, Ct);
        Assert.Equal(3, identified.FrameCount);
        Assert.Empty(identified.Warnings);
    }

    // Row (g), code size 1: libnsgif never widens its 2-bit codes and giflib widens after the first code following a
    // clear; LzwDecoder widens after the second. Stream (1) sends a clear before every index (codes 2 0 2 1 2 0 2 1 3,
    // all 2 bits: 62 62 03); stream (2) sends clear, 0, 1 at 2 bits, then 4 (the string 0 1) and the end code at 3
    // bits (12 07), which libnsgif would stop reading after 0 1 0.
    [Theory]
    [MemberData(nameof(CodeSizeOneCases))]
    public void Code_size_1_reads_as_LzwDecoder(string id)
    {
        Assert.Equal("d7-g-code-size-1", id);
        foreach (byte[] data in new[] { new byte[] { 3, 0x62, 0x62, 0x03 }, [2, 0x12, 0x07] })
        {
            byte[] file = new GifStreamBuilder().Header().Screen(4, 1, RedGreen).ImageData(0, 0, 4, 1, 1, data).Trailer().Build();

            (ImageInfo info, List<Cap> frames) = DecodeAll(Codec, file);

            Assert.Empty(info.Warnings);
            Assert.Equal("RGRG", Grid(Assert.Single(frames)));
        }
    }

    // Row (i), A16: libnsgif and giflib accept GIF and any three bytes; the decoder requires GIF8.
    [Theory]
    [MemberData(nameof(VersionCases))]
    public void Version_not_starting_GIF8_is_refused(string id)
    {
        byte[] file = new GifStreamBuilder()
            .Header(id["d7-i-version-".Length..])
            .Screen(4, 4, Rgbg)
            .GraphicControl(1, delayCs: 10)
            .Image(0, 0, 4, 4, Fill(16, 2))
            .Trailer()
            .Build();
        Assert.StartsWith("GIF90a", System.Text.Encoding.ASCII.GetString(file, 0, 6));
        using IByteSource source = ByteSource.FromMemory(file);

        Assert.Throws<MalformedFileException>(() => Codec.Identify(source, DecodeLimits.Default, Ct));
        Assert.Throws<MalformedFileException>(() => Codec.DecodeFrames(source, new DecodeRequest(), new NullFrames(), Ct));
    }

    private static byte[] Fill(int count, int index) => Enumerable.Repeat((byte)index, count).ToArray();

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
                    (0, 0, 0, 255) => 'K',
                    (255, 0, 0, 255) => 'R',
                    (0, 255, 0, 255) => 'G',
                    (0, 0, 255, 255) => 'B',
                    (0, 0, 0, 0) => '.',
                    _ => '?',
                };
            }
            rows.Add(new string(row));
        }
        return string.Join(' ', rows);
    }
}
