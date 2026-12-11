namespace Darkraise.Imaging.Codecs.Avif;

/// <summary>The matrix that turns RGB into Y'CbCr in an AVIF encode, written as the CICP matrix coefficients.</summary>
public enum AvifMatrix
{
    /// <summary>BT.601 (CICP matrix 6), as JPEG and libavif use by default.</summary>
    Bt601,

    /// <summary>BT.709 (CICP matrix 1).</summary>
    Bt709,

    /// <summary>BT.2020 non-constant luminance (CICP matrix 9).</summary>
    Bt2020Ncl,

    /// <summary>The identity matrix (CICP matrix 0): the planes hold G, B and R unconverted, chroma at full resolution.</summary>
    Identity,
}
