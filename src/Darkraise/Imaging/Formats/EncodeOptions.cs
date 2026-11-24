namespace Darkraise.Imaging.Formats;

/// <summary>TIFF compression method.</summary>
public enum TiffCompression
{
    None,
    Lzw,
    Zip,
}

// PNG/TIFF bit depth follows the source TileFormat (Bgra8 -> 8bpc, Bgra16 -> 16bpc); this option mirrors the
// export FormatOptions surface (doc 10 §Public API) for callers that select depth independently.
/// <summary>Bits per channel of an exported PNG or TIFF.</summary>
public enum PixelDepthOption
{
    Bpc8,
    Bpc16,
}
