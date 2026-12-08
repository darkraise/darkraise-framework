using Darkraise.Imaging.Pixels;

namespace Darkraise.Imaging.Codecs.Tga;

/// <summary>How <see cref="TgaCodec"/> stores an encoded image.</summary>
public enum TgaKind
{
    /// <summary>
    /// Chosen from the frame: <see cref="TrueColor24"/> for a colour frame whose pixels are all opaque,
    /// <see cref="TrueColor32"/> for a colour frame with alpha, <see cref="Gray8"/> for a
    /// <see cref="PixelFormat.Gray8"/> frame and <see cref="GrayAlpha16"/> for a <see cref="PixelFormat.GrayAlpha8"/>
    /// frame.
    /// </summary>
    Auto = 0,

    /// <summary>16 bits a pixel: the top five bits of red, green and blue. Alpha is dropped. Takes a colour frame.</summary>
    TrueColor16,

    /// <summary>24 bits a pixel. Alpha is dropped. Takes a colour frame.</summary>
    TrueColor24,

    /// <summary>32 bits a pixel, with straight alpha. Takes a colour frame.</summary>
    TrueColor32,

    /// <summary>8-bit gray. Takes a <see cref="PixelFormat.Gray8"/> frame only.</summary>
    Gray8,

    /// <summary>
    /// 16 bits a pixel: 8-bit gray and 8-bit straight alpha. Takes a <see cref="PixelFormat.GrayAlpha8"/> frame only.
    /// </summary>
    GrayAlpha16,

    /// <summary>
    /// 8-bit indices into a colour map. Takes a colour frame. An image of at most 256 colours, alpha counted, keeps
    /// every one of them: the map's entries are 32 bits when a pixel has alpha below 255, and 24 bits otherwise. An
    /// image of more than 256 colours is reduced on red, green and blue alone, with
    /// <see cref="TgaEncoderOptions.Quantizer"/> and <see cref="TgaEncoderOptions.Dither"/>, and written with 24-bit
    /// entries, dropping alpha.
    /// </summary>
    ColorMapped8,
}
