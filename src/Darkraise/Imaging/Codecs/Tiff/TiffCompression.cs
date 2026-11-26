namespace Darkraise.Imaging.Codecs.Tiff;

/// <summary>TIFF compression method.</summary>
public enum TiffCompression
{
    /// <summary>Uncompressed strips.</summary>
    None,

    /// <summary>LZW compression.</summary>
    Lzw,

    /// <summary>Deflate (ZIP) compression.</summary>
    Zip,
}
