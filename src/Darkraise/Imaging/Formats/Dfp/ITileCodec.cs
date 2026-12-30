using Darkraise.Imaging.Primitives;

namespace Darkraise.Imaging.Formats.Dfp;

/// <summary>How the pixels of a tile are stored.</summary>
public enum TileEncoding : byte
{
    /// <summary>As they are.</summary>
    Raw = 0,

    /// <summary>Compressed with Deflate.</summary>
    Deflate = 1,
}

internal interface ITileCodec
{
    int MaxEncodedLength(in TileFormat format);
    TileEncoding Encode(ReadOnlySpan<byte> tile, Span<byte> destination, out int written);
    void Decode(ReadOnlySpan<byte> source, TileEncoding encoding, in TileFormat format, Span<byte> tile);
}
