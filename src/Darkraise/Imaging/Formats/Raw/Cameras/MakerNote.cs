using Darkraise.IO;

namespace Darkraise.Imaging.Formats.Raw.Cameras;

/// <summary>
/// One directory of a maker note. Unlike a TIFF's it may have its own byte order and count its offsets from the note, and
/// damage in it is common: an entry that cannot be read is as good as absent.
/// </summary>
internal sealed class MakerNote
{
    private MakerNote() { }

    /// <summary>
    /// Finds the directory behind a maker's signature, with its byte order and the place its offsets count from: Nikon type 3,
    /// OLYMPUS and OM SYSTEM, OLYMP, PENTAX, AOC, SONY, Panasonic, LEICA, FUJIFILM, Ricoh, EPSON, Samsung and notes
    /// without a signature.
    /// </summary>
    /// <param name="source">The file.</param>
    /// <param name="offset">The note's first byte.</param>
    /// <param name="length">The note's bytes.</param>
    /// <param name="tiffOffset">Where the file's TIFF structure starts.</param>
    /// <param name="littleEndian">The file's byte order, for a note that states none.</param>
    /// <param name="make">The maker as <see cref="VendorTiff.Make"/> gives it.</param>
    /// <param name="context">The decode.</param>
    /// <returns>Null when the note has no directory, or one of more than 1,000 entries.</returns>
    public static MakerNote? Open(
        IByteSource source,
        long offset,
        long length,
        long tiffOffset,
        bool littleEndian,
        string make,
        RawDecodeContext context
    ) => throw new NotImplementedException();

    public bool LittleEndian => throw new NotImplementedException();

    /// <summary>The offset in the file that the note's offsets count from.</summary>
    public long Base => throw new NotImplementedException();

    /// <summary>Whether the directory has the tag, readable or not.</summary>
    public bool Has(ushort tag) => throw new NotImplementedException();

    /// <summary>
    /// The entry's values of any integer type, a signed one's sign kept; empty when it is absent, of another type, outside
    /// the file or of more than 65,536 values.
    /// </summary>
    public long[] Integers(ushort tag) => throw new NotImplementedException();

    /// <summary>The entry's bytes, whatever its type; empty as in <see cref="Integers"/>, at most 16 MiB.</summary>
    public byte[] Bytes(ushort tag) => throw new NotImplementedException();

    /// <summary>The offset in the file of the entry's bytes and their count; (0, 0) when it is absent.</summary>
    public (long Offset, long Length) Locate(ushort tag) => throw new NotImplementedException();

    /// <summary>The directory an entry points to or holds, in this one's byte order and base; null when there is none.</summary>
    public MakerNote? Directory(ushort tag) => throw new NotImplementedException();
}
