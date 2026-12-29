namespace Darkraise.Imaging.Formats;

// PNG/TIFF bit depth follows the source TileFormat (Bgra8 -> 8bpc, Bgra16 -> 16bpc); this option mirrors the
// export FormatOptions surface (doc 10 §Public API) for callers that select depth independently.
/// <summary>Bits per channel of an exported PNG or TIFF.</summary>
public enum PixelDepthOption
{
    /// <summary>8 bits.</summary>
    Bpc8,

    /// <summary>16 bits.</summary>
    Bpc16,
}
