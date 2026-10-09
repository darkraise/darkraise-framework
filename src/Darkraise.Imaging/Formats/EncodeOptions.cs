namespace Darkraise.Imaging.Formats;

public enum ChromaSubsampling
{
    Y420,
    Y422,
    Y444,
}

public enum TiffCompression
{
    None,
    Lzw,
    Zip,
}

// PNG/TIFF bit depth follows the source TileFormat (Bgra8 -> 8bpc, Bgra16 -> 16bpc); this option mirrors the
// export FormatOptions surface (doc 10 §Public API) for callers that select depth independently.
public enum PixelDepthOption
{
    Bpc8,
    Bpc16,
}
