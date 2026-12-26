using Darkraise.Imaging;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Formats.Raw;
using Darkraise.Imaging.Formats.Raw.Dng;
using Darkraise.Imaging.Pixels;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Tests.Codecs.Tiff;
using Darkraise.IO;
using Darkraise.Tests.Imaging.Codecs.Raw.Compression;
using Darkraise.Tests.Imaging.Codecs.Raw.Dng;
using Darkraise.Tests.Imaging.Formats.Raw.Cameras;

namespace Darkraise.Tests.Imaging.Codecs.Raw;

// What a hostile file costs through the public decoder. AllocationHook sees the calling thread, which rents for every worker.
public class RawLimitsTests
{
    [Fact]
    public void A_picture_of_60000_by_60000_is_refused_before_it_is_rented()
    {
        byte[] file = File.ReadAllBytes(RawCorpusCase.Get("refuse-huge").FilePath);

        Assert.InRange(Refused(file, DecodeLimits.Default), 0, 4096);
    }

    [Theory]
    [InlineData(-1944, -40)]
    [InlineData(0, 4)]
    public void A_frame_without_a_side_is_refused(int width, int height) =>
        Assert.Throws<MalformedFileException>(() => CameraStream.Frame(width, height));

    // 100 strips of a million samples each, all the same two million bytes.
    [Fact]
    public void Strips_that_share_their_bytes_count_every_time_they_are_read()
    {
        byte[] file = DngTestFile.Build(raw =>
        {
            raw.Set(256, 4, 1000).Set(257, 4, 100_000).Set(278, 4, 1000).Bytes(65000, 7, new byte[2_000_000]);
            ulong offset = 8;
            raw.Set(273, 4, [.. Enumerable.Repeat(offset, 100)]).Set(279, 4, [.. Enumerable.Repeat(2_000_000UL, 100)]);
        });

        Assert.InRange(Refused(file, DecodeLimits.Default with { MaxHeight = 100_000, MaxInputBytes = 199_999_999 }), 0, 4096);
    }

    [Theory]
    [InlineData(51008)]
    [InlineData(51009)]
    [InlineData(51022)]
    public void A_million_opcodes_are_refused(ushort list)
    {
        // The first of them is no opcode: the count alone is enough. The list takes 16 MB in the file when it is all there.
        byte[] entries = new byte[4 + 16 * 1_000_000];
        new byte[] { 0, 0x0F, 0x42, 0x40 }.CopyTo(entries, 0);
        byte[] whole = DngTestFile.Build(raw => raw.Bytes(list, 7, entries));
        byte[] cut = DngTestFile.Build(raw => raw.Bytes(list, 7, entries[..64]));

        Assert.InRange(Refused(cut, DecodeLimits.Default), 0, 8192);
        Assert.InRange(Refused(whole, DecodeLimits.Default), 0, entries.Length + 8192);
    }

    // Two directories, each with 40 offsets that name the other one and itself.
    [Fact]
    public void Directories_that_name_each_other_are_read_once()
    {
        var tiff = new TiffTestFile();
        TiffTestDirectory raw = tiff.Add(DngTestFile.RawDirectory(tiff)).Bytes(50706, 1, [1, 4, 0, 0]);
        TiffTestDirectory other = tiff.Add(tiff.Page(4, 3, 8, 3, 2)).Long(254, 1);
        // The first build says where they lie; the offsets take the same room whatever they are.
        raw.Set(330, 4, new ulong[40]);
        other.Set(330, 4, new ulong[40]);
        tiff.Build();
        ulong[] both = [.. Enumerable.Range(0, 40).Select(i => (ulong)(i % 2 == 0 ? other : raw).Offset)];
        raw.Set(330, 4, both);
        other.Set(330, 4, both);
        byte[] file = tiff.Build();

        Assert.Equal(2, DngFile.Open(ByteSource.FromMemory(file), RawCorpusCase.Context()).Directories.Count);
        Assert.Equal(new(DngTestFile.Width, DngTestFile.Height), Decode(file, DecodeLimits.Default));
    }

    // 256x256 samples of 16 bits take 131,072 bytes and the 64 rows that are handed over together 131,072 more. Three channels
    // take 393,216; a third list needs them beside the mosaic. What the interpolation then lacks is its working memory.
    [Theory]
    [InlineData("grey", 262_144, null)]
    [InlineData("colour", 524_288, null)]
    [InlineData("mosaic", 262_144, "beside the 262144 the decode holds")]
    [InlineData("mosaic with a third list", 524_288, "beside the 524288 the decode holds")]
    public void Everything_held_at_a_time_counts_against_the_memory_limit(string kind, long held, string? lacking)
    {
        const int Side = 256;
        int channels = kind == "colour" ? 3 : 1;
        byte[] file = DngTestFile.Build(raw =>
        {
            raw.Set(256, 4, Side).Set(257, 4, Side).Set(278, 4, Side).Strip(new byte[Side * Side * 2 * channels]);
            if (kind is "grey" or "colour")
                raw.Set(262, 3, 34892).Remove(33421).Remove(33422);
            if (channels == 3)
                raw.Set(277, 3, 3).Set(258, 3, 16, 16, 16);
            // MapPolynomial of degree 1: 0 and 1.
            if (kind == "mosaic with a third list")
                raw.Opcodes(51022, (8, [0, 0, Side, Side, 0, 3, 1, 1, 1, 0, 0, 0x3FF00000, 0]));
        });
        DecodeLimits Limit(long bytes) => DecodeLimits.Default with { MaxDecompressedBytes = bytes };

        var refusal = Assert.Throws<ImageLimitExceededException>(() => Decode(file, Limit(held - 1)));

        Assert.Contains($"holds {held} bytes", refusal.Message, StringComparison.Ordinal);
        if (lacking is null)
        {
            Assert.Equal(new(Side, Side), Decode(file, Limit(held)));
            return;
        }

        refusal = Assert.Throws<ImageLimitExceededException>(() => Decode(file, Limit(held)));
        Assert.Contains(lacking, refusal.Message, StringComparison.Ordinal);
        Assert.Equal(new(Side, Side), Decode(file, Limit(held + 4_000_000)));
    }

    // A linear picture of 400 rows, given 64 at a time, and a preview of as many, given 109 at a time.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_token_cancelled_by_the_sink_ends_the_rows(bool preview)
    {
        byte[] file = DngTestFile.BuildWithPreview(
            (_, first) => first.Set(256, 4, 200).Set(257, 4, 400).Set(278, 4, 400).Strip(new byte[200 * 400 * 3]),
            raw =>
                raw.Set(256, 4, 200)
                    .Set(257, 4, 400)
                    .Set(278, 4, 400)
                    .Set(262, 3, 34892)
                    .Remove(33421)
                    .Remove(33422)
                    .Strip(new byte[200 * 400 * 2])
        );
        using IByteSource source = ByteSource.FromMemory(file);
        using var cancellation = new CancellationTokenSource();
        var sink = new CancellingSink(cancellation);
        var decoder = new RawDecoder();

        Assert.ThrowsAny<OperationCanceledException>(() =>
        {
            if (preview)
                decoder.DecodePreview(source, DecodeLimits.Default, new(1, 1), sink, cancellation.Token);
            else
                decoder.DecodeCameraSpace(source, DecodeLimits.Default, sink, cancellation.Token);
        });

        Assert.Equal(1, sink.Calls);
        Assert.InRange(sink.Rows, 1, 399);
    }

    // The token is cancelled while the strip of the whole picture is read.
    [Theory]
    [InlineData(1)]
    [InlineData(7)]
    [InlineData(8)]
    public void A_decode_stops_within_one_tile(int compression)
    {
        const int Side = 2000;
        byte[] strip = compression switch
        {
            1 => new byte[Side * Side * 2],
            7 => Flat(Side, Side),
            _ => Deflated(new byte[Side * Side * 2]),
        };
        byte[] file = DngTestFile.Build(raw =>
            raw.Set(256, 4, Side).Set(257, 4, Side).Set(278, 4, Side).Set(259, 3, (ulong)compression).Strip(strip)
        );
        using var cancellation = new CancellationTokenSource();
        var source = new CancellingSource(file, strip.Length / 2, cancellation);
        using var sink = new BufferSink();

        Assert.ThrowsAny<OperationCanceledException>(() =>
            new RawDecoder().DecodeCameraSpace(source, DecodeLimits.Default, sink, cancellation.Token)
        );

        Assert.True(cancellation.IsCancellationRequested);
        Assert.InRange(source.BytesAfter, 0, 256 * 1024);
        Assert.Throws<InvalidOperationException>(sink.TakeBuffer);
    }

    [Fact]
    public void A_cancelled_token_reads_nothing()
    {
        using IByteSource source = ByteSource.FromMemory(File.ReadAllBytes(RawCorpusCase.Get("none-16-le").FilePath));
        using var sink = new BufferSink();
        var cancelled = new CancellationToken(canceled: true);
        var decoder = new RawDecoder();

        Assert.ThrowsAny<OperationCanceledException>(() => decoder.ReadCameraColor(source, DecodeLimits.Default, cancelled));
        Assert.ThrowsAny<OperationCanceledException>(() =>
            decoder.DecodeCameraSpace(source, DecodeLimits.Default, sink, cancelled)
        );
        Assert.ThrowsAny<OperationCanceledException>(() =>
            decoder.DecodePreview(source, DecodeLimits.Default, new(1, 1), sink, cancelled)
        );
    }

    // A lossless JPEG stream of one component whose differences are all 0: five zero bits each.
    internal static byte[] Flat(int width, int height)
    {
        var stream = new LosslessJpegStream
        {
            Width = width,
            Height = height,
            Precision = 14,
        };
        for (long i = (long)width * height; i > 0; i--)
            stream.Difference(0, 0);
        return stream.ToArray();
    }

    internal static byte[] DeflatedZeros(long bytes)
    {
        using var stream = new MemoryStream();
        byte[] zeros = new byte[1 << 16];
        using (
            var deflate = new System.IO.Compression.ZLibStream(
                stream,
                System.IO.Compression.CompressionLevel.Fastest,
                leaveOpen: true
            )
        )
        {
            for (; bytes > 0; bytes -= zeros.Length)
                deflate.Write(zeros.AsSpan(0, (int)Math.Min(bytes, zeros.Length)));
        }

        return stream.ToArray();
    }

    private static byte[] Deflated(byte[] data)
    {
        using var stream = new MemoryStream();
        // Stored blocks: the bytes are then read all along the strip.
        using (
            var deflate = new System.IO.Compression.ZLibStream(
                stream,
                System.IO.Compression.CompressionLevel.NoCompression,
                leaveOpen: true
            )
        )
            deflate.Write(data);
        return stream.ToArray();
    }

    private static long Refused(byte[] file, DecodeLimits limits) =>
        DngTestFile.Requested(() => Assert.Throws<ImageLimitExceededException>(() => Decode(file, limits)));

    private static SizeI Decode(byte[] file, DecodeLimits limits)
    {
        using IByteSource source = ByteSource.FromMemory(file);
        using var sink = new BufferSink();
        new RawDecoder().DecodeCameraSpace(source, limits, sink);
        using PixelBuffer picture = sink.TakeBuffer();
        return new SizeI(picture.Width, picture.Height);
    }

    private sealed class CancellingSink(CancellationTokenSource cancellation) : IPixelSink
    {
        public int Calls { get; private set; }

        public int Rows { get; private set; }

        public void Begin(ImageHeader header) { }

        public void WriteRows(int plane, int y, int rowCount, ReadOnlySpan<byte> rows, int stride)
        {
            Calls++;
            Rows += rowCount;
            cancellation.Cancel();
        }
    }

    private sealed class CancellingSource(byte[] file, long after, CancellationTokenSource cancellation) : IByteSource
    {
        private long _read;

        public long BytesAfter { get; private set; }

        public long Length => file.Length;

        public int ReadAt(long offset, Span<byte> destination)
        {
            int there = (int)Math.Min(destination.Length, file.Length - offset);
            file.AsSpan((int)offset, there).CopyTo(destination);
            _read += there;
            if (cancellation.IsCancellationRequested)
                BytesAfter += there;
            else if (_read > after)
                cancellation.Cancel();
            return there;
        }

        public void Dispose() { }
    }
}
