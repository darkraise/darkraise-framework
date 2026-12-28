namespace Darkraise.Imaging.Codecs.Tiff;

/// <summary>TIFF compression method.</summary>
public enum TiffCompression
{
    /// <summary>Uncompressed strips.</summary>
    None,

    /// <summary>LZW compression, with the horizontal predictor in <see cref="TiffCodec"/>'s files.</summary>
    Lzw,

    /// <summary>Deflate (ZIP) compression, with the horizontal predictor in <see cref="TiffCodec"/>'s files.</summary>
    Zip,

    /// <summary>PackBits run-length compression; the Windows Imaging Component's encoder refuses it.</summary>
    PackBits,
}
