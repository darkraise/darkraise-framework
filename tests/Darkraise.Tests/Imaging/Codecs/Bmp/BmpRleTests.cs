using System.Buffers.Binary;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Codecs.Bmp;
using Darkraise.Imaging.Testing;
using Darkraise.IO;
using Xunit;

namespace Darkraise.Imaging.Tests.Codecs.Bmp;

// Run-length decoding (RLE8, RLE4, OS/2 RLE24) and the cancellation checkpoints. Expected bytes are worked out by
// hand, in Bgra8 order; the palette's entry 1 is blue 0x28, green 0x32, red 0x3C.
public sealed class BmpRleTests
{
    private const int BiRgb = 0;
    private const int BiRle8 = 1;
    private const int BiRle4 = 2;
    private const int Rle24 = 4;
    private const int Megabyte = 1_048_576;

    private static readonly byte[] TwoColours = [0x0A, 0x14, 0x1E, 0, 0x28, 0x32, 0x3C, 0];
    private static readonly byte[] Entry1 = [0x28, 0x32, 0x3C, 0xFF];

    private static readonly BmpCodec Codec = new();

    private static (ImageInfo Info, MemoryPixelSink Sink) Decode(byte[] file, CancellationToken ct = default)
    {
        var sink = new MemoryPixelSink();
        ImageInfo info = Codec.Decode(ByteSource.FromMemory(file), new DecodeRequest(), sink, ct);
        return (info, sink);
    }

    private static int PixelOffset(byte[] file) => BinaryPrimitives.ReadInt32LittleEndian(file.AsSpan(10));

    // The positions the hook receives for one checkpoint id. With cancelAtCall above 0 the token is cancelled inside
    // that call, and the decode must then end with OperationCanceledException.
    private static List<long> Positions(string id, byte[] file, int cancelAtCall = 0)
    {
        var seen = new List<long>();
        using var cts = new CancellationTokenSource();
        CodecCheckpoints.Hook = (checkpoint, position) =>
        {
            if (checkpoint != id)
                return;
            seen.Add(position);
            if (seen.Count == cancelAtCall)
                cts.Cancel();
        };
        try
        {
            if (cancelAtCall == 0)
                Decode(file, cts.Token);
            else
                Assert.Throws<OperationCanceledException>(() => Decode(file, cts.Token));
        }
        finally
        {
            CodecCheckpoints.Hook = null;
        }
        return seen;
    }

    // A 1x1 RLE8 file whose stream is 4 MiB of deltas that move nowhere, then the end of the bitmap.
    private static byte[] FourMebibytesOfDeltas()
    {
        var stream = new byte[(4 * Megabyte) + 2];
        for (int i = 1; i < 4 * Megabyte; i += 4)
            stream[i] = 2;
        stream[^1] = 1;
        return BmpFixture.Build(40, 1, 1, 8, BiRle8, stream, TwoColours);
    }

    // The decoder holds the whole run-length stream while it walks the bands, so a decode through the codec alone,
    // which never passes the registry's check of the source's length, charges the stream to MaxInputBytes itself.
    [Fact]
    public void A_stream_over_the_input_limit_is_refused_before_the_sink_begins()
    {
        byte[] file = FourMebibytesOfDeltas();
        int stream = file.Length - PixelOffset(file);
        var sink = new MemoryPixelSink();
        var request = new DecodeRequest { Limits = DecodeLimits.Default with { MaxInputBytes = stream - 1 } };

        var refused = Assert.Throws<ImageLimitExceededException>(() =>
            Codec.Decode(ByteSource.FromMemory(file), request, sink, default)
        );

        Assert.Equal($"The BMP run-length stream is {stream} bytes; the limit is {stream - 1}.", refused.Message);
        Assert.Null(sink.Header);
        request = new DecodeRequest { Limits = DecodeLimits.Default with { MaxInputBytes = stream } };
        Assert.Empty(Codec.Decode(ByteSource.FromMemory(file), request, new MemoryPixelSink(), default).Warnings);
    }

    [Fact]
    public void A_source_shorter_than_its_length_is_malformed()
    {
        byte[] file = BmpFixture.Build(40, 2, 1, 8, BiRle8, [2, 1, 0, 1], TwoColours);
        using var source = new ShortSource(file, file.Length - 2);

        var refused = Assert.Throws<MalformedFileException>(() =>
            Codec.Decode(source, new DecodeRequest(), new MemoryPixelSink(), default)
        );

        Assert.Equal("The source ended before the length it reports.", refused.Message);
    }

    // Reports the file's whole length and reads only its first bytes, as a source that shrank would.
    private sealed class ShortSource(byte[] file, int readable) : IByteSource
    {
        public long Length => file.Length;

        public int ReadAt(long offset, Span<byte> destination)
        {
            int count = (int)Math.Clamp(readable - offset, 0, destination.Length);
            file.AsSpan((int)offset, count).CopyTo(destination);
            return count;
        }

        public void Dispose() { }
    }

    [Fact]
    public void Rle24_decodes_runs_and_absolute_runs()
    {
        // Three of (0A, 14, 1E) on the bottom row; end of line; three literal pixels and a padding byte; end of bitmap.
        byte[] stream = [0x03, 0x0A, 0x14, 0x1E, 0x00, 0x00, 0x00, 0x03, 1, 2, 3, 4, 5, 6, 7, 8, 9, 0x00, 0x00, 0x01];

        var (info, sink) = Decode(BmpFixture.Build(64, 3, 2, 24, Rle24, stream));

        byte[] expected =
        [
            .. (byte[])[1, 2, 3, 0xFF, 4, 5, 6, 0xFF, 7, 8, 9, 0xFF],
            .. (byte[])[0x0A, 0x14, 0x1E, 0xFF, 0x0A, 0x14, 0x1E, 0xFF, 0x0A, 0x14, 0x1E, 0xFF],
        ];
        Assert.Equal(expected, sink.Pixels);
        Assert.Empty(info.Warnings);
        Assert.Equal(8, info.BitsPerSample);
    }

    [Fact]
    public void Rle24_in_a_top_down_file_is_malformed()
    {
        byte[] file = BmpFixture.Build(64, 3, -2, 24, Rle24, [0x03, 0x0A, 0x14, 0x1E, 0x00, 0x01]);

        Assert.Throws<MalformedFileException>(() => Decode(file));
        Assert.Throws<MalformedFileException>(() => Codec.Identify(ByteSource.FromMemory(file), DecodeLimits.Default, default));
    }

    [Fact]
    public void Unpainted_pixels_are_transparent()
    {
        // One of colour 1 at the left of the bottom row; end of bitmap.
        var (info, sink) = Decode(BmpFixture.Build(40, 2, 2, 8, BiRle8, [0x01, 0x01, 0x00, 0x01], TwoColours));

        Assert.Equal((byte[])[0, 0, 0, 0, 0, 0, 0, 0, .. Entry1, 0, 0, 0, 0], sink.Pixels);
        Assert.Empty(info.Warnings);
    }

    [Fact]
    public void A_run_above_the_top_row_is_corrupt()
    {
        // Two of colour 1; end of line, which leaves the one row; two more of colour 1; end of bitmap.
        byte[] file = BmpFixture.Build(40, 2, 1, 8, BiRle8, [0x02, 0x01, 0x00, 0x00, 0x02, 0x01, 0x00, 0x01], TwoColours);

        var (info, sink) = Decode(file);

        Assert.Equal((byte[])[.. Entry1, .. Entry1], sink.Pixels);
        DecodeWarning warning = Assert.Single(info.Warnings);
        Assert.Equal("bmp.corrupt-rle", warning.Code);
        Assert.EndsWith($"at byte {PixelOffset(file) + 4}", warning.Message);
        Assert.Empty(Codec.Identify(ByteSource.FromMemory(file), DecodeLimits.Default, default).Warnings);
    }

    // Each stream paints its one pixel and leaves the one row with an end of line. An end of line or the end of the
    // bitmap above the top row is what an encoder writes; a run, an absolute run or a delta there is damage.
    [Theory]
    [InlineData(new byte[] { 1, 1, 0, 0, 0, 0, 0, 1 }, -1)]
    [InlineData(new byte[] { 1, 1, 0, 0, 0, 0 }, -1)]
    [InlineData(new byte[] { 1, 1, 0, 0, 0, 2, 0, 0, 0, 1 }, 4)]
    [InlineData(new byte[] { 1, 1, 0, 0, 0, 0, 0, 3, 1, 1, 1, 0, 0, 1 }, 6)]
    [InlineData(new byte[] { 1, 1, 0, 2, 0, 9, 1, 1, 0, 1 }, 6)]
    public void Only_a_run_or_a_delta_above_the_top_row_is_corrupt(byte[] stream, int corruptAt)
    {
        byte[] file = BmpFixture.Build(40, 1, 1, 8, BiRle8, stream, TwoColours);

        var (info, sink) = Decode(file);

        Assert.Equal(Entry1, sink.Pixels);
        if (corruptAt < 0)
        {
            Assert.Empty(info.Warnings);
            return;
        }
        DecodeWarning warning = Assert.Single(info.Warnings);
        Assert.Equal("bmp.corrupt-rle", warning.Code);
        Assert.EndsWith($"at byte {PixelOffset(file) + corruptAt}", warning.Message);
    }

    [Fact]
    public void An_Rle24_run_above_the_top_row_is_corrupt()
    {
        byte[] file = BmpFixture.Build(64, 1, 1, 24, Rle24, [0x01, 1, 2, 3, 0x00, 0x00, 0x01, 4, 5, 6, 0x00, 0x01]);

        var (info, sink) = Decode(file);

        Assert.Equal((byte[])[1, 2, 3, 0xFF], sink.Pixels);
        DecodeWarning warning = Assert.Single(info.Warnings);
        Assert.Equal("bmp.corrupt-rle", warning.Code);
        Assert.EndsWith($"at byte {PixelOffset(file) + 6}", warning.Message);
    }

    // Each stream writes five pixels into a row of two, then one pixel on the row above: the three that do not fit
    // are dropped, and the next row starts at its left edge.
    [Theory]
    [InlineData(Rle24, 24, new byte[] { 5, 1, 2, 3, 0, 0, 1, 4, 5, 6, 0, 1 })]
    [InlineData(Rle24, 24, new byte[] { 0, 5, 1, 2, 3, 1, 2, 3, 9, 9, 9, 9, 9, 9, 9, 9, 9, 0, 0, 0, 1, 4, 5, 6, 0, 1 })]
    [InlineData(BiRle4, 4, new byte[] { 0, 5, 0x11, 0x00, 0x00, 0, 0, 0, 1, 0x00, 0, 1 })]
    [InlineData(BiRle4, 4, new byte[] { 5, 0x11, 0, 0, 1, 0x00, 0, 1 })]
    public void A_run_past_the_right_edge_is_clipped_without_a_warning(int compression, int bitCount, byte[] stream)
    {
        // The 4-bit palette: entry 0 is (4, 5, 6) and entry 1 is (1, 2, 3), the two colours the RLE24 streams hold.
        byte[]? palette = bitCount == 4 ? [4, 5, 6, 0, 1, 2, 3, 0] : null;

        var (info, sink) = Decode(BmpFixture.Build(64, 2, 2, bitCount, compression, stream, palette));

        Assert.Equal((byte[])[4, 5, 6, 0xFF, 0, 0, 0, 0, 1, 2, 3, 0xFF, 1, 2, 3, 0xFF], sink.Pixels);
        Assert.Empty(info.Warnings);
    }

    [Fact]
    public void Cancelling_the_first_pass_stops_within_a_megabyte()
    {
        byte[] file = FourMebibytesOfDeltas();

        Assert.Equal([Megabyte, 2 * Megabyte, 3 * Megabyte, 4 * Megabyte], Positions("bmp.rle-scan", file));
        Assert.Equal([Megabyte, 2 * Megabyte], Positions("bmp.rle-scan", file, cancelAtCall: 2));
    }

    [Fact]
    public void Cancelling_the_band_walk_stops_within_a_megabyte()
    {
        byte[] file = FourMebibytesOfDeltas();

        Assert.Equal([Megabyte, 2 * Megabyte, 3 * Megabyte, 4 * Megabyte], Positions("bmp.rle-band", file));
        Assert.Equal([Megabyte, 2 * Megabyte], Positions("bmp.rle-band", file, cancelAtCall: 2));
    }

    // The walk of a band counts from where that band's commands start, not from the start of the stream: the top
    // band of this 1x257 file starts after the megabyte of deltas the bottom band holds.
    [Fact]
    public void A_band_walk_counts_from_its_own_start()
    {
        // A megabyte of deltas on the bottom row, which is the bottom band; an end of line, into the top band; a
        // megabyte of deltas there; the end of the bitmap.
        var stream = new byte[(2 * Megabyte) + 4];
        for (int i = 1; i < Megabyte; i += 4)
            stream[i] = 2;
        for (int i = Megabyte + 3; i < (2 * Megabyte) + 2; i += 4)
            stream[i] = 2;
        stream[^1] = 1;
        byte[] file = BmpFixture.Build(40, 1, 257, 8, BiRle8, stream, TwoColours);

        Assert.Equal([Megabyte, (2 * Megabyte) + 2], Positions("bmp.rle-scan", file));
        Assert.Equal([Megabyte, Megabyte], Positions("bmp.rle-band", file));
        Assert.Equal([0, 256], Positions("bmp.band", file));
    }

    [Fact]
    public void Bands_report_one_checkpoint_each()
    {
        byte[] file = BmpFixture.Build(40, 1, 600, 24, BiRgb, BmpFixture.Rows(1, 600, 24, (_, y) => (uint)y));

        Assert.Equal([0, 256, 512], Positions("bmp.band", file));
    }
}
