using Darkraise.IO;
using Darkraise.IO.Containers;

namespace Darkraise.Imaging.Formats.Raw.Cameras;

/// <summary>The stored form of a stream: its range in the file and the bits of a sample.</summary>
/// <param name="Offset">The first byte.</param>
/// <param name="Length">The bytes, inside the file.</param>
/// <param name="Bits">The bits of a sample, 8-16.</param>
internal readonly record struct RawStream(long Offset, long Length, int Bits);

/// <summary>
/// The compressions whose only source is LibRaw. Their decoders are the files of Formats/Raw/LibRaw, each the body of one of
/// the partial methods here; without its file a compression is refused by name and everything else works.
/// </summary>
/// <remarks>
/// Every method fills every row of a frame the caller made in the stored size, and throws
/// <see cref="MalformedFileException"/> for a damaged stream. A method splits its work over the context's workers.
/// </remarks>
internal static partial class LaterDecoders
{
    /// <summary>
    /// Checks the header of a CRX image and the table of its tiles and bands against the file, before a frame of the size the
    /// header states is rented.
    /// </summary>
    /// <param name="source">The file.</param>
    /// <param name="stream">The track's sample.</param>
    /// <param name="header">The payload of the track's CMP1 box.</param>
    /// <param name="context">The decode.</param>
    public static void CheckCrx(IByteSource source, RawStream stream, ReadOnlySpan<byte> header, RawDecodeContext context)
    {
        bool done = false;
        CheckCrxCore(source, stream, header, context, ref done);
        Require(done, "Canon CR3 (CRX)");
    }

    /// <summary>Canon CR3: one track's CRX image.</summary>
    /// <param name="source">The file.</param>
    /// <param name="stream">The track's sample.</param>
    /// <param name="header">The payload of the track's CMP1 box.</param>
    /// <param name="frame">A frame of one channel, as wide and high as the header states.</param>
    /// <param name="context">The decode.</param>
    public static void Crx(
        IByteSource source,
        RawStream stream,
        ReadOnlySpan<byte> header,
        RawFrame frame,
        RawDecodeContext context
    )
    {
        bool done = false;
        CrxCore(source, stream, header, frame, context, ref done);
        Require(done, "Canon CR3 (CRX)");
    }

    /// <summary>Fujifilm's compressed RAF, lossless and lossy, of X-Trans and Bayer sensors.</summary>
    /// <param name="source">The file.</param>
    /// <param name="stream">The stream, from its 16-byte header on.</param>
    /// <param name="mosaic">The pattern from the frame's corner, 6x6 or 2x2.</param>
    /// <param name="frame">A frame of one channel.</param>
    /// <param name="context">The decode.</param>
    public static void Fujifilm(IByteSource source, RawStream stream, RawMosaic mosaic, RawFrame frame, RawDecodeContext context)
    {
        bool done = false;
        FujifilmCore(source, stream, mosaic, frame, context, ref done);
        Require(done, "compressed Fujifilm RAF");
    }

    /// <summary>Panasonic RW2 of raw formats 5 to 8.</summary>
    /// <param name="source">The file.</param>
    /// <param name="stream">The stream; format 8 takes its strips from the directory instead.</param>
    /// <param name="format">The value of tag 0x2D: 5, 6, 7 or 8.</param>
    /// <param name="reader">Reads the directory's values.</param>
    /// <param name="directory">The RW2's first directory, which holds format 8's tables.</param>
    /// <param name="frame">A frame of one channel.</param>
    /// <param name="context">The decode.</param>
    public static void Panasonic(
        IByteSource source,
        RawStream stream,
        int format,
        TiffReader reader,
        TiffIfd directory,
        RawFrame frame,
        RawDecodeContext context
    )
    {
        bool done = false;
        PanasonicCore(source, stream, format, reader, directory, frame, context, ref done);
        Require(done, $"Panasonic raw format {format}");
    }

    /// <summary>
    /// Nikon's small raw of YCbCr samples, given as red, green and blue up to 16383. The camera has balanced and developed the
    /// colours: they need no gains and are those of sRGB, on a curve the decoder takes back.
    /// </summary>
    /// <param name="source">The file.</param>
    /// <param name="stream">The packed stream: 12 bits a sample, two luma and two chroma samples for two pixels.</param>
    /// <param name="frame">A frame of three channels.</param>
    /// <param name="context">The decode.</param>
    public static void NikonSmall(IByteSource source, RawStream stream, RawFrame frame, RawDecodeContext context)
    {
        bool done = false;
        NikonSmallCore(source, stream, frame, context, ref done);
        Require(done, "Nikon small raw");
    }

    /// <summary>Olympus and OM System raws of 14 bits.</summary>
    /// <param name="source">The file.</param>
    /// <param name="stream">The stream.</param>
    /// <param name="imageProcessing">Directory 0x2040 of the maker note, whose tags 0x640-0x653 steer the coder.</param>
    /// <param name="frame">A frame of one channel.</param>
    /// <param name="context">The decode.</param>
    public static void Olympus14(
        IByteSource source,
        RawStream stream,
        MakerNote imageProcessing,
        RawFrame frame,
        RawDecodeContext context
    )
    {
        bool done = false;
        Olympus14Core(source, stream, imageProcessing, frame, context, ref done);
        Require(done, "14-bit Olympus ORF");
    }

    /// <summary>Phase One IIQ of format 6 (Sv2).</summary>
    /// <param name="source">The file.</param>
    /// <param name="stream">The data.</param>
    /// <param name="rowOffsets">The offset in the file of the table of row starts, 32-bit, counted from the data.</param>
    /// <param name="frame">A frame of one channel.</param>
    /// <param name="context">The decode.</param>
    public static void PhaseOneSv2(
        IByteSource source,
        RawStream stream,
        long rowOffsets,
        RawFrame frame,
        RawDecodeContext context
    )
    {
        bool done = false;
        PhaseOneSv2Core(source, stream, rowOffsets, frame, context, ref done);
        Require(done, "Phase One IIQ Sv2");
    }

    static partial void CheckCrxCore(
        IByteSource source,
        RawStream stream,
        ReadOnlySpan<byte> header,
        RawDecodeContext context,
        ref bool done
    );

    static partial void CrxCore(
        IByteSource source,
        RawStream stream,
        ReadOnlySpan<byte> header,
        RawFrame frame,
        RawDecodeContext context,
        ref bool done
    );

    static partial void FujifilmCore(
        IByteSource source,
        RawStream stream,
        RawMosaic mosaic,
        RawFrame frame,
        RawDecodeContext context,
        ref bool done
    );

    static partial void PanasonicCore(
        IByteSource source,
        RawStream stream,
        int format,
        TiffReader reader,
        TiffIfd directory,
        RawFrame frame,
        RawDecodeContext context,
        ref bool done
    );

    static partial void NikonSmallCore(
        IByteSource source,
        RawStream stream,
        RawFrame frame,
        RawDecodeContext context,
        ref bool done
    );

    static partial void Olympus14Core(
        IByteSource source,
        RawStream stream,
        MakerNote imageProcessing,
        RawFrame frame,
        RawDecodeContext context,
        ref bool done
    );

    static partial void PhaseOneSv2Core(
        IByteSource source,
        RawStream stream,
        long rowOffsets,
        RawFrame frame,
        RawDecodeContext context,
        ref bool done
    );

    private static void Require(bool done, string what)
    {
        if (!done)
            throw new UnsupportedFormatException($"{what} is not supported.");
    }
}
