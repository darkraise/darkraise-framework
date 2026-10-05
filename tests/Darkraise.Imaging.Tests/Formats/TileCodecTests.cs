using System.IO.Compression;
using Darkraise.Imaging.Formats;
using Darkraise.Imaging.Formats.Dfp;
using Darkraise.Imaging;
using Darkraise.Imaging.Primitives;
using Xunit;

namespace Darkraise.Imaging.Tests.Formats;

public sealed class TileCodecTests
{
    [Fact]
    public void Deflate_RoundTripsCompressibleTile()
    {
        var fmt = TileFormat.Bgra8;
        var tile = new byte[fmt.BytesPerTile]; // all zero — highly compressible
        var codec = new DeflateTileCodec();
        var dst = new byte[codec.MaxEncodedLength(fmt)];
        var enc = codec.Encode(tile, dst, out int written);
        Assert.Equal(TileEncoding.Deflate, enc);
        Assert.True(written < fmt.BytesPerTile); // actually smaller
        var back = new byte[fmt.BytesPerTile];
        codec.Decode(dst.AsSpan(0, written), enc, fmt, back);
        Assert.Equal(tile, back);
    }

    [Fact]
    public void Encode_FallsBackToRaw_WhenIncompressible()
    {
        var fmt = TileFormat.Alpha8;
        var tile = new byte[fmt.BytesPerTile];
        new Random(12345).NextBytes(tile); // fixed seed: deterministic, still incompressible at tile size
        var codec = new DeflateTileCodec();
        var dst = new byte[codec.MaxEncodedLength(fmt)];
        var enc = codec.Encode(tile, dst, out int written);
        Assert.Equal(TileEncoding.Raw, enc);
        Assert.Equal(fmt.BytesPerTile, written);
        var back = new byte[fmt.BytesPerTile];
        codec.Decode(dst.AsSpan(0, written), enc, fmt, back);
        Assert.Equal(tile, back);
    }

    [Fact]
    public void Decode_RejectsBombExceedingBytesPerTile()
    {
        var fmt = TileFormat.Alpha8;
        var codec = new DeflateTileCodec();
        // Deflate a payload larger than one tile, then try to inflate into a one-tile buffer.
        var oversized = new byte[fmt.BytesPerTile * 4];
        var dst = new byte[codec.MaxEncodedLength(TileFormat.Bgra16)];
        var enc = codec.Encode(oversized, dst, out int written); // encoded against a bigger format's buffer
        var tile = new byte[fmt.BytesPerTile];
        Assert.Throws<MalformedFileException>(() =>
            codec.Decode(dst.AsSpan(0, written), enc, fmt, tile)
        );
    }

    [Fact]
    public void Decode_RejectsUnderrunShortOfBytesPerTile()
    {
        var fmt = TileFormat.Alpha8;
        var codec = new DeflateTileCodec();
        // A deflate stream that inflates to fewer bytes than one tile must fail closed too,
        // not just the over-run (bomb) direction.
        var shortPayload = new byte[fmt.BytesPerTile / 2];
        var source = DeflateRaw(shortPayload);
        var tile = new byte[fmt.BytesPerTile];
        Assert.Throws<MalformedFileException>(() =>
            codec.Decode(source, TileEncoding.Deflate, fmt, tile)
        );
    }

    [Fact]
    public void Decode_Raw_WrongLength_Throws()
    {
        var fmt = TileFormat.Alpha8;
        var codec = new DeflateTileCodec();
        var wrongLength = new byte[fmt.BytesPerTile - 1];
        var tile = new byte[fmt.BytesPerTile];
        Assert.Throws<MalformedFileException>(() =>
            codec.Decode(wrongLength, TileEncoding.Raw, fmt, tile)
        );
    }

    [Fact]
    public void Decode_UnknownEncoding_ThrowsMalformedFileException()
    {
        var fmt = TileFormat.Alpha8;
        var codec = new DeflateTileCodec();
        var source = new byte[fmt.BytesPerTile];
        var tile = new byte[fmt.BytesPerTile];
        // TileEncoding is extensible at the container/doc-10 level (future values may be added),
        // but this codec only understands Raw/Deflate — any other byte must hard-fail closed.
        Assert.Throws<MalformedFileException>(() =>
            codec.Decode(source, (TileEncoding)2, fmt, tile)
        );
    }

    [Fact]
    public void Deflate_RoundTrips_Bgra16_LargeTileFormat()
    {
        var fmt = TileFormat.Bgra16;
        var tile = new byte[fmt.BytesPerTile]; // zero-filled — compressible, exercises the largest format
        var codec = new DeflateTileCodec();
        var dst = new byte[codec.MaxEncodedLength(fmt)];
        var enc = codec.Encode(tile, dst, out int written);
        Assert.Equal(TileEncoding.Deflate, enc);
        var back = new byte[fmt.BytesPerTile];
        codec.Decode(dst.AsSpan(0, written), enc, fmt, back);
        Assert.Equal(tile, back);
    }

    [Fact]
    public void Deflate_RoundTrips_GradientPixelPayload()
    {
        var fmt = TileFormat.Bgra8;
        var tile = new byte[fmt.BytesPerTile];
        for (int i = 0; i < tile.Length; i++)
            tile[i] = (byte)(i % 256); // gradient bytes: non-zero, still compressible (repeating run)
        var codec = new DeflateTileCodec();
        var dst = new byte[codec.MaxEncodedLength(fmt)];
        var enc = codec.Encode(tile, dst, out int written);
        Assert.Equal(TileEncoding.Deflate, enc);
        Assert.True(written < fmt.BytesPerTile);
        var back = new byte[fmt.BytesPerTile];
        codec.Decode(dst.AsSpan(0, written), enc, fmt, back);
        Assert.Equal(tile, back);
    }

    [Fact]
    public void Encode_IncompressibleTile_NeverOverflowsDestination_AndWithinMaxEncodedLength()
    {
        var fmt = TileFormat.Bgra8;
        var tile = new byte[fmt.BytesPerTile];
        new Random(12345).NextBytes(tile);
        var codec = new DeflateTileCodec();
        int max = codec.MaxEncodedLength(fmt);
        var dst = new byte[max];
        // The deflate attempt must never throw or write past `dst`, even when it overshoots and
        // the codec has to fall back to Raw — this pins that the fallback path is exception-free.
        var enc = codec.Encode(tile, dst, out int written);
        Assert.Equal(TileEncoding.Raw, enc);
        Assert.True(written <= max);
    }

    [Fact]
    public void Decode_CorruptDeflateData_ThrowsMalformedFileException()
    {
        var fmt = TileFormat.Alpha8;
        var codec = new DeflateTileCodec();
        // Garbage bytes that are not valid deflate data.
        var corruptData = new byte[64];
        new Random(42).NextBytes(corruptData); // Seeded random: deterministic garbage
        var tile = new byte[fmt.BytesPerTile];
        // Should throw MalformedFileException, not InvalidDataException.
        Assert.Throws<MalformedFileException>(() =>
            codec.Decode(corruptData, TileEncoding.Deflate, fmt, tile)
        );
    }

    private static byte[] DeflateRaw(ReadOnlySpan<byte> payload)
    {
        using var ms = new MemoryStream();
        using (var deflate = new DeflateStream(ms, CompressionLevel.Optimal, leaveOpen: true))
            deflate.Write(payload);
        return ms.ToArray();
    }
}
