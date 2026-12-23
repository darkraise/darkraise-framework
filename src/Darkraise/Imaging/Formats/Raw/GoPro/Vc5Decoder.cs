using Darkraise.IO;

namespace Darkraise.Imaging.Formats.Raw.GoPro;

/// <summary>Decodes the VC-5 image of a GPR, the DNG of GoPro's cameras with compression 9.</summary>
internal static class Vc5Decoder
{
    /// <summary>Decodes one strip or tile that holds the whole picture; its four planes run on the context's workers.</summary>
    /// <param name="source">The file.</param>
    /// <param name="offset">The stream's first byte.</param>
    /// <param name="length">The stream's bytes, inside the file.</param>
    /// <param name="mosaic">
    /// The 2x2 pattern: with red first the samples are of 14 bits, with green and then blue first of 12. Another is refused.
    /// </param>
    /// <param name="frame">
    /// An integer frame of one channel in the picture's size, both sides even; the stream must state the same. Every row is
    /// written, by several workers at once.
    /// </param>
    /// <param name="context">The decode.</param>
    /// <exception cref="MalformedFileException">The stream is damaged or of another size.</exception>
    /// <exception cref="UnsupportedFormatException">The stream has a form GoPro's cameras do not write.</exception>
    public static void Decode(
        IByteSource source,
        long offset,
        long length,
        RawMosaic mosaic,
        RawFrame frame,
        RawDecodeContext context
    ) => throw new NotImplementedException();
}
