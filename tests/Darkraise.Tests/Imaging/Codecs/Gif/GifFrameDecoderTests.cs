using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Codecs.Gif;
using Darkraise.IO;
using Xunit;

namespace Darkraise.Imaging.Tests.Codecs.Gif;

public sealed class GifFrameDecoderTests
{
    private static readonly byte[] Gray4 = [0, 0, 0, 85, 85, 85, 170, 170, 170, 255, 255, 255];

    private const uint Transparent = 0;

    // Draws frames 0 to last, in order, onto one all-zero canvas.
    private static (uint[] Canvas, List<DecodeWarning> Warnings, GifFile File) Draw(
        byte[] bytes,
        int last = -1,
        CancellationToken cancellationToken = default
    )
    {
        using IByteSource source = ByteSource.FromMemory(bytes);
        GifFile file = GifBlockReader.Read(source, DecodeLimits.Default, CancellationToken.None);
        var canvas = new uint[file.CanvasWidth * file.CanvasHeight];
        var warnings = new List<DecodeWarning>();
        for (int i = 0; i <= (last < 0 ? file.Frames.Count - 1 : last); i++)
            GifFrameDecoder.Draw(source, file, i, AsBytes(canvas), warnings, cancellationToken);
        return (canvas, warnings, file);
    }

    private static Span<byte> AsBytes(uint[] canvas) => System.Runtime.InteropServices.MemoryMarshal.AsBytes(canvas.AsSpan());

    private static uint Rgba(int r, int g, int b, int a = 255) => (uint)(r | g << 8 | b << 16 | a << 24);

    private static uint Entry(byte[] table, int index) => Rgba(table[index * 3], table[index * 3 + 1], table[index * 3 + 2]);

    // A 256-entry table whose entries all differ.
    private static readonly byte[] Distinct =
    [
        .. Enumerable.Range(0, 256).SelectMany(i => new[] { (byte)i, (byte)(255 - i), (byte)(i * 7) }),
    ];

    // Packs codes LSB first, reading each at the width LzwDecoder reads it: min + 1 after a clear, one wider once the
    // entry added after a code reaches 2^width (no entry after a clear's first code).
    private static byte[] Pack(int minimumCodeSize, params int[] codes)
    {
        int clear = 1 << minimumCodeSize;
        int width = minimumCodeSize + 1;
        int next = clear + 2;
        bool first = true;
        var bytes = new List<byte>();
        ulong accumulator = 0;
        int bits = 0;
        foreach (int code in codes)
        {
            accumulator |= (ulong)code << bits;
            bits += width;
            while (bits >= 8)
            {
                bytes.Add((byte)accumulator);
                accumulator >>= 8;
                bits -= 8;
            }
            if (code == clear)
            {
                width = minimumCodeSize + 1;
                next = clear + 2;
                first = true;
            }
            else if (code != clear + 1)
            {
                if (!first && next < 4096)
                {
                    next++;
                    if (next >= 1 << width && width < 12)
                        width++;
                }
                first = false;
            }
        }
        if (bits > 0)
            bytes.Add((byte)accumulator);
        return [.. bytes];
    }

    public static TheoryData<int> Heights => [1, 2, 3, 4, 5, 6, 7, 8, 9, 33];

    [Theory]
    [MemberData(nameof(Heights))]
    public void Interlaced_equals_sequential(int height)
    {
        const int width = 5;
        byte[] indices = [.. Enumerable.Range(0, width * height).Select(i => (byte)((i % width + i / width * 3) % 4))];
        GifStreamBuilder Build(bool interlaced) =>
            new GifStreamBuilder()
                .Header()
                .Screen(width, height, Gray4)
                .Image(0, 0, width, height, indices, interlaced: interlaced)
                .Trailer();

        var (interlaced, interlacedWarnings, file) = Draw(Build(true).Build());
        var (sequential, _, _) = Draw(Build(false).Build());

        Assert.True(file.Frames[0].Interlaced);
        Assert.Empty(interlacedWarnings);
        Assert.Equal(sequential, interlaced);
        Assert.Equal(indices.Select(i => Entry(Gray4, i)), interlaced);
    }

    public static TheoryData<int> OutOfRangeCodeSizes => [0, 9, 10, 11, 12, 255];

    [Theory]
    [MemberData(nameof(OutOfRangeCodeSizes))]
    public void Code_size_out_of_range_is_corrupt_frame_data(int codeSize)
    {
        var gif = new GifStreamBuilder()
            .Header()
            .Screen(4, 4, Gray4)
            .Image(0, 0, 4, 4, [.. Enumerable.Repeat((byte)3, 16)])
            .ImageData(1, 1, 2, 2, codeSize, GifStreamBuilder.Lzw([0, 1, 2, 0], 2))
            .Trailer();
        byte[] bytes = gif.Build();
        var (frame0, _, _) = Draw(bytes, last: 0);
        int created = GifFrameDecoder.LzwDecodersCreated;

        var (canvas, warnings, file) = Draw(bytes, last: 1);

        Assert.Equal(2, file.Frames.Count);
        Assert.Equal(codeSize, file.Frames[1].MinimumCodeSize);
        Assert.Equal(gif.ImageOffsets[1], file.Frames[1].DescriptorOffset);
        Assert.Equal(frame0, canvas);
        DecodeWarning warning = Assert.Single(warnings);
        Assert.Equal("gif.corrupt-frame-data", warning.Code);
        Assert.StartsWith($"frame 1, image descriptor at byte {gif.ImageOffsets[1]}:", warning.Message);
        Assert.Equal(created + 1, GifFrameDecoder.LzwDecodersCreated);
    }

    public static TheoryData<int, int, int> ZeroSidedBadCodeSizes =>
        new()
        {
            { 0, 2, 0 },
            { 0, 2, 12 },
            { 2, 0, 0 },
            { 2, 0, 12 },
        };

    [Theory]
    [MemberData(nameof(ZeroSidedBadCodeSizes))]
    public void Zero_sided_frame_with_a_bad_code_size_warns(int width, int height, int codeSize)
    {
        var gif = new GifStreamBuilder()
            .Header()
            .Screen(4, 4, Gray4)
            .Image(0, 0, 4, 4, [.. Enumerable.Repeat((byte)3, 16)])
            .ImageData(1, 1, width, height, codeSize, [2, 0xFF, 0xFF])
            .Trailer();
        byte[] bytes = gif.Build();
        var (frame0, _, _) = Draw(bytes, last: 0);

        var (canvas, warnings, _) = Draw(bytes, last: 1);

        Assert.Equal(frame0, canvas);
        DecodeWarning warning = Assert.Single(warnings);
        Assert.Equal("gif.corrupt-frame-data", warning.Code);
        Assert.StartsWith($"frame 1, image descriptor at byte {gif.ImageOffsets[1]}:", warning.Message);
    }

    public static TheoryData<int> CodeSizes => [1, 2, 3, 4, 5, 6, 7, 8];

    [Theory]
    [MemberData(nameof(CodeSizes))]
    public void Every_valid_code_size_decodes(int codeSize)
    {
        if (codeSize == 1)
        {
            byte[] two = Distinct[..6];
            // Stream (1): a clear before every index, every code 2 bits wide.
            byte[] cleared = Pack(1, 2, 0, 2, 1, 2, 1, 2, 0, 3);
            // Stream (2): clear, 0 and 1 at 2 bits, then 4 and the end code at 3 bits.
            byte[] widened = Pack(1, 2, 0, 1, 4, 3);
            Assert.Equal(new byte[] { 0x12, 0x07 }, widened);
            foreach (
                (byte[] data, byte[] drawn) in new (byte[], byte[])[]
                {
                    (cleared, new byte[] { 0, 1, 1, 0 }),
                    (widened, [0, 1, 0, 1]),
                }
            )
            {
                byte[] file = new GifStreamBuilder()
                    .Header()
                    .Screen(4, 1, two)
                    .ImageData(0, 0, 4, 1, 1, GifStreamBuilder.SubBlocks(data))
                    .Trailer()
                    .Build();
                var (pixels, warnings, _) = Draw(file);
                Assert.Empty(warnings);
                Assert.Equal(drawn.Select(i => Entry(two, i)), pixels);
            }
            return;
        }

        int entries = 1 << codeSize;
        byte[] table = Distinct[..(entries * 3)];
        byte[] indices = [.. Enumerable.Range(0, 64).Select(i => (byte)(i * 37 % entries))];
        byte[] bytes = new GifStreamBuilder()
            .Header()
            .Screen(8, 8, table)
            .Image(0, 0, 8, 8, indices, minimumCodeSize: codeSize)
            .Trailer()
            .Build();

        var (canvas, found, _) = Draw(bytes);

        Assert.Empty(found);
        Assert.Equal(indices.Select(i => Entry(table, i)), canvas);
    }

    public static TheoryData<string, byte[], int, int> DamageRows
    {
        get
        {
            // At code size 2: clear 4, end 5; seven literals add entries 6 to 11. Eight literals fill 32 bits, so the
            // terminator row has no padding bits to read as one more code, and its eighth literal ends on the
            // sub-block's last bit: libnsgif drops it before the terminator (row (m), lzw__read_code), drawing 7.
            int[] seven = [4, 0, 1, 2, 0, 1, 2, 0];
            int[] sixteen = [4, .. Enumerable.Range(0, 16).Select(i => i % 3)];
            return new()
            {
                { "invalid-code", Pack(2, [.. seven, 15]), 7, 1 },
                { "early-end", Pack(2, [.. seven, 5]), 7, 1 },
                { "past-end", [.. Pack(2, [.. sixteen, 5]), 0xFF, 0xFF, 0xFF], 16, 0 },
                { "past-region", Pack(2, [.. sixteen, 0, 1, 2, 15, 5]), 16, 0 },
                { "terminator", Pack(2, [.. seven, 1]), 7, 1 },
            };
        }
    }

    [Theory]
    [MemberData(nameof(DamageRows))]
    public void Invalid_code_and_early_end_leave_the_rest(string row, byte[] data, int drawn, int warningCount)
    {
        _ = row;
        var gif = new GifStreamBuilder()
            .Header()
            .Screen(4, 4, Gray4)
            .Image(0, 0, 4, 4, [.. Enumerable.Repeat((byte)3, 16)])
            .ImageData(0, 0, 4, 4, 2, GifStreamBuilder.SubBlocks(data))
            .Trailer();

        var (canvas, warnings, _) = Draw(gif.Build());

        for (int i = 0; i < 16; i++)
            Assert.Equal(i < drawn ? Entry(Gray4, i % 3) : Entry(Gray4, 3), canvas[i]);
        Assert.Equal(warningCount, warnings.Count);
        Assert.All(warnings, w => Assert.Equal("gif.corrupt-frame-data", w.Code));
        Assert.All(warnings, w => Assert.StartsWith($"frame 1, image descriptor at byte {gif.ImageOffsets[1]}:", w.Message));
    }

    public static TheoryData<string> RecordRows =>
        [
            "transparent",
            "partly-outside",
            "origin-outside",
            "zero-side",
            "no-table",
            "index-past-global",
            "index-past-local",
            "transparent-past",
        ];

    [Theory]
    [MemberData(nameof(RecordRows))]
    public void Transparency_tables_and_clipping_follow_the_record(string row)
    {
        byte[] white = [.. Enumerable.Repeat((byte)3, 16)];
        byte[] local4 = [10, 20, 30, 40, 50, 60, 70, 80, 90, 100, 110, 120];
        byte[] local2 = [1, 2, 3, 4, 5, 6];
        uint w = Entry(Gray4, 3);
        GifStreamBuilder gif = new GifStreamBuilder().Header();
        uint[] expected;
        switch (row)
        {
            case "transparent":
                gif.Screen(2, 2, Gray4)
                    .Image(0, 0, 2, 2, white[..4])
                    .GraphicControl(transparentIndex: 1)
                    .Image(0, 0, 2, 2, [0, 1, 2, 1]);
                expected = [Entry(Gray4, 0), w, Entry(Gray4, 2), w];
                break;
            case "partly-outside":
                gif.Screen(4, 4, Gray4).Image(0, 0, 4, 4, white).Image(3, 3, 2, 2, [0, 1, 2, 2]);
                expected = [.. Enumerable.Repeat(w, 15), Entry(Gray4, 0)];
                break;
            case "origin-outside":
                gif.Screen(4, 4, Gray4).Image(0, 0, 4, 4, white).Image(4, 1, 2, 2, [0, 1, 2, 2]);
                expected = [.. Enumerable.Repeat(w, 16)];
                break;
            case "zero-side":
                gif.Screen(4, 4, Gray4).Image(0, 0, 4, 4, white).ImageData(0, 0, 0, 2, 2, [2, 0xFF, 0xFF]);
                expected = [.. Enumerable.Repeat(w, 16)];
                break;
            case "no-table":
                gif.Screen(2, 2).Image(0, 0, 2, 2, [0, 0, 0, 0], localTable: local2).Image(0, 0, 2, 2, [0, 1, 2, 3]);
                expected = [Rgba(0, 0, 0), Rgba(255, 255, 255), Transparent, Transparent];
                break;
            case "index-past-global":
                gif.Screen(2, 2, Gray4[..6]).Image(0, 0, 2, 2, [1, 1, 1, 1]).Image(0, 0, 2, 2, [0, 1, 2, 3]);
                expected = [Entry(Gray4, 0), Entry(Gray4, 1), Transparent, Transparent];
                break;
            case "index-past-local":
                gif.Screen(2, 2)
                    .Image(0, 0, 2, 2, [0, 0, 0, 0], localTable: local4)
                    .Image(0, 0, 2, 2, [0, 1, 2, 3], localTable: local2);
                expected = [Entry(local2, 0), Entry(local2, 1), Entry(local4, 2), Entry(local4, 3)];
                break;
            case "transparent-past":
                gif.Screen(2, 2, Gray4[..6])
                    .Image(0, 0, 2, 2, [1, 1, 1, 1])
                    .GraphicControl(transparentIndex: 3)
                    .Image(0, 0, 2, 2, [0, 3, 1, 3]);
                expected = [Entry(Gray4, 0), Entry(Gray4, 1), Entry(Gray4, 1), Entry(Gray4, 1)];
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(row));
        }
        int created = GifFrameDecoder.LzwDecodersCreated;

        var (canvas, warnings, file) = Draw(gif.Trailer().Build());

        Assert.Equal(2, file.Frames.Count);
        Assert.Empty(warnings);
        Assert.Equal(expected, canvas);
        // Row (d3): a zero-sided frame's data is never decoded.
        if (row == "zero-side")
            Assert.Equal(created + 1, GifFrameDecoder.LzwDecodersCreated);
    }

    [Fact]
    public void Cut_off_data_stops_silently()
    {
        var gif = new GifStreamBuilder()
            .Header()
            .Screen(4, 4, Gray4)
            .Image(0, 0, 4, 4, [.. Enumerable.Repeat((byte)3, 16)])
            .ImageData(0, 0, 4, 4, 2, GifStreamBuilder.SubBlocks(Pack(2, [4, .. Enumerable.Range(0, 16).Select(i => i % 3), 5])));
        // The length byte and two data bytes (clear and four literals) of a sub-block the input cuts short: row (m)
        // decodes none of its bytes, so the region stays as frame 0 left it.
        byte[] bytes = gif.Cut(gif.DataOffsets[1] + 3);

        var (canvas, warnings, file) = Draw(bytes);

        Assert.True(file.Frames[1].CutOff);
        Assert.Contains(file.Warnings, w => w.Code == "gif.truncated");
        Assert.Empty(warnings);
        for (int i = 0; i < 16; i++)
            Assert.Equal(Entry(Gray4, 3), canvas[i]);
    }

    [Fact]
    public void Rows_check_cancellation()
    {
        byte[] bytes = new GifStreamBuilder()
            .Header()
            .Screen(1, 1000, Gray4)
            .Image(0, 0, 1, 1000, [.. Enumerable.Repeat((byte)2, 1000)])
            .Trailer()
            .Build();
        var checks = new List<long>();
        using var cts = new CancellationTokenSource();
        uint[] canvas;
        try
        {
            GifCheckpoints.Hook = (point, value) =>
            {
                if (point == GifCheckpoint.FrameRows)
                    checks.Add(value);
            };
            var (drawn, _, _) = Draw(bytes);
            Assert.Equal(new long[] { 0, 256, 512, 768 }, checks);
            Assert.All(drawn, p => Assert.Equal(Entry(Gray4, 2), p));

            GifCheckpoints.Hook = (point, value) =>
            {
                if (point == GifCheckpoint.FrameRows && value == 256)
                    cts.Cancel();
            };
            using IByteSource source = ByteSource.FromMemory(bytes);
            GifFile file = GifBlockReader.Read(source, DecodeLimits.Default, CancellationToken.None);
            canvas = new uint[1000];
            uint[] target = canvas;
            Assert.Throws<OperationCanceledException>(() =>
                GifFrameDecoder.Draw(source, file, 0, AsBytes(target), [], cts.Token)
            );
        }
        finally
        {
            GifCheckpoints.Hook = null;
        }
        Assert.All(canvas[..512], p => Assert.Equal(Entry(Gray4, 2), p));
        Assert.All(canvas[512..], p => Assert.Equal(0u, p));
    }

    // Clear codes draw no row, so only the per-MiB data check can see the token: once before the decoder is built, once
    // in the feed past the first MiB and once in the tail replay past it (the data has no end code).
    [Fact]
    public void Clear_codes_alone_check_cancellation_per_MiB()
    {
        byte[] data = Pack(2, [.. Enumerable.Repeat(4, 3_400_000)]);
        Assert.InRange(data.Length, (1 << 20) + 1, 2 << 20);
        byte[] bytes = new GifStreamBuilder()
            .Header()
            .Screen(1, 1, Gray4)
            .ImageData(0, 0, 1, 1, 2, GifStreamBuilder.SubBlocks(data))
            .Trailer()
            .Build();
        var checks = new List<long>();
        int seen = 0;
        using var cts = new CancellationTokenSource();
        try
        {
            GifCheckpoints.Hook = (point, value) =>
            {
                if (point == GifCheckpoint.FrameRows)
                    checks.Add(value);
            };
            var (_, warnings, _) = Draw(bytes);
            Assert.Equal(new long[] { 0, 0, 0 }, checks);
            Assert.Equal(GifFrameDecoder.CorruptFrameDataCode, Assert.Single(warnings).Code);

            GifCheckpoints.Hook = (point, _) =>
            {
                if (point == GifCheckpoint.FrameRows && ++seen == 2)
                    cts.Cancel();
            };
            Assert.Throws<OperationCanceledException>(() => Draw(bytes, cancellationToken: cts.Token));
        }
        finally
        {
            GifCheckpoints.Hook = null;
        }
        Assert.Equal(2, seen);
    }

    [Fact]
    public void One_decoder_per_frame()
    {
        byte[] bytes = new GifStreamBuilder()
            .Header()
            .Screen(2, 2, Gray4)
            .Image(0, 0, 2, 2, [0, 1, 2, 3])
            .Image(0, 0, 2, 1, [3, 2])
            .Image(1, 0, 1, 2, [1, 1])
            .Trailer()
            .Build();
        int before = GifFrameDecoder.LzwDecodersCreated;

        var (canvas, warnings, _) = Draw(bytes);

        Assert.Equal(before + 3, GifFrameDecoder.LzwDecodersCreated);
        Assert.Empty(warnings);
        Assert.Equal(new[] { Entry(Gray4, 3), Entry(Gray4, 1), Entry(Gray4, 2), Entry(Gray4, 1) }, canvas);
    }
}
