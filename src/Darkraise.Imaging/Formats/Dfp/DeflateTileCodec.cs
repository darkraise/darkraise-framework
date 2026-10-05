using System.IO.Compression;
using Darkraise.Imaging;
using Darkraise.Imaging.Primitives;

namespace Darkraise.Imaging.Formats.Dfp;

internal sealed class DeflateTileCodec : ITileCodec
{
    public int MaxEncodedLength(in TileFormat format) =>
        format.BytesPerTile + (format.BytesPerTile / 1000) + 64;

    // Per-call MemoryStream/DeflateStream allocation is the accepted v1 shape (doc-11 open
    // issue 2 resolution); pooling these for the recovery/save hot path is a later concern.
    public TileEncoding Encode(ReadOnlySpan<byte> tile, Span<byte> destination, out int written)
    {
        using var ms = new MemoryStream(destination.Length); // GetBuffer-visible ctor
        using (var deflate = new DeflateStream(ms, CompressionLevel.Optimal, leaveOpen: true))
            deflate.Write(tile);
        if (ms.Length < tile.Length && ms.Length <= destination.Length)
        {
            ms.GetBuffer().AsSpan(0, (int)ms.Length).CopyTo(destination);
            written = (int)ms.Length;
            return TileEncoding.Deflate;
        }
        tile.CopyTo(destination); // incompressible or over-budget ⇒ Raw fallback (doc 10)
        written = tile.Length;
        return TileEncoding.Raw;
    }

    public void Decode(
        ReadOnlySpan<byte> source,
        TileEncoding encoding,
        in TileFormat format,
        Span<byte> tile
    )
    {
        if (tile.Length != format.BytesPerTile)
            throw new ArgumentException("Decode target must be exactly BytesPerTile.");

        switch (encoding)
        {
            case TileEncoding.Raw:
                if (source.Length != tile.Length)
                    throw new MalformedFileException("Raw tile length mismatch.");
                source.CopyTo(tile);
                return;
            case TileEncoding.Deflate:
                DecodeDeflate(source, tile);
                return;
            default:
                // doc-10 TileEncoding is extensible at the container level, but this reader
                // only understands Raw/Deflate — any other byte is a future-encoding hard fail.
                throw new MalformedFileException($"Unknown tile encoding {(byte)encoding}.");
        }
    }

    private static void DecodeDeflate(ReadOnlySpan<byte> source, Span<byte> tile)
    {
        using var ms = new MemoryStream(source.ToArray(), writable: false);
        using var inflate = new DeflateStream(ms, CompressionMode.Decompress);
        int total = 0;
        try
        {
            while (total < tile.Length)
            {
                int n = inflate.Read(tile.Slice(total));
                if (n == 0)
                    break;
                total += n;
            }
        }
        catch (InvalidDataException ex)
        {
            throw new MalformedFileException("Corrupt Deflate tile data.", ex);
        }
        // Decode target is always the fixed BytesPerTile buffer, so both an under-run (fewer
        // bytes than one tile) and an over-run (bomb: more bytes remain after filling the
        // buffer) must fail closed instead of silently truncating or over-allocating.
        if (total != tile.Length || inflate.ReadByte() != -1)
            throw new MalformedFileException(
                "Deflate tile did not inflate to exactly one tile (bomb guard)."
            );
    }
}
