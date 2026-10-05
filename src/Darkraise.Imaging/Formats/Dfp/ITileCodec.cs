using Darkraise.Imaging.Primitives;

namespace Darkraise.Imaging.Formats.Dfp;

public enum TileEncoding : byte
{
    Raw = 0,
    Deflate = 1,
}

internal interface ITileCodec
{
    int MaxEncodedLength(in TileFormat format);
    TileEncoding Encode(ReadOnlySpan<byte> tile, Span<byte> destination, out int written);
    void Decode(
        ReadOnlySpan<byte> source,
        TileEncoding encoding,
        in TileFormat format,
        Span<byte> tile
    );
}
