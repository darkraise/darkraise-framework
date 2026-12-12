using Darkraise.Imaging.Pixels;

namespace Darkraise.Imaging.Codecs.Pnm;

/// <summary>The Netpbm format <see cref="PnmCodec"/> writes.</summary>
public enum PnmFormat
{
    /// <summary>
    /// Chosen from the frame's format: <see cref="Pgm"/> for gray and <see cref="Ppm"/> for RGB, <see cref="Pam"/>
    /// for a format with an alpha channel, whatever its pixels hold, and <see cref="Pfm"/> for 32-bit floats.
    /// </summary>
    Auto = 0,

    /// <summary>
    /// A bitmap, <c>P4</c> or plain <c>P1</c>: one bit a pixel. Takes a <see cref="PixelFormat.Gray8"/> frame whose
    /// samples are all 0, stored as black, or 255, stored as white; any other sample is refused, not rounded.
    /// </summary>
    Pbm,

    /// <summary>
    /// A graymap, <c>P5</c> or plain <c>P2</c>, of maxval 255 or 65,535. Takes a <see cref="PixelFormat.Gray8"/> or
    /// <see cref="PixelFormat.Gray16"/> frame only.
    /// </summary>
    Pgm,

    /// <summary>
    /// A pixmap, <c>P6</c> or plain <c>P3</c>, of maxval 255 or 65,535. Takes a <see cref="PixelFormat.Rgb8"/> or
    /// <see cref="PixelFormat.Rgb16"/> frame only.
    /// </summary>
    Ppm,

    /// <summary>
    /// A PAM, <c>P7</c>, of depth 1 to 4 and maxval 255 or 65,535, with the tuple type <c>GRAYSCALE</c>,
    /// <c>GRAYSCALE_ALPHA</c>, <c>RGB</c> or <c>RGB_ALPHA</c>. Takes any 8 or 16-bit frame the codec encodes; a
    /// <see cref="PixelFormat.Bgra8"/> frame is stored red first. It has no plain form.
    /// </summary>
    Pam,

    /// <summary>
    /// A PFM, <c>PF</c> for RGB and <c>Pf</c> for gray: 32-bit floats stored least significant byte first, with the
    /// scale <c>-1.0</c>, the bottom row first. Takes a 32-bit float gray or RGB frame only. It has no plain form.
    /// </summary>
    Pfm,
}
