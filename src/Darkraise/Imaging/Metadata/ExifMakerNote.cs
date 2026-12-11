namespace Darkraise.Imaging.Metadata;

/// <summary>The maker note of an EXIF block (tag 0x927C of the Exif directory), kept as its stored bytes.</summary>
public sealed class ExifMakerNote
{
    internal ExifMakerNote(ReadOnlyMemory<byte> bytes, MakerNoteVendor vendor, MakerNoteOffsetBase offsetBase, long offset)
    {
        Bytes = bytes;
        Vendor = vendor;
        OffsetBase = offsetBase;
        Offset = offset;
    }

    /// <summary>The note's bytes as stored.</summary>
    public ReadOnlyMemory<byte> Bytes { get; }

    /// <summary>The camera maker whose layout the note follows.</summary>
    public MakerNoteVendor Vendor { get; }

    /// <summary>What the offsets inside the note are counted from.</summary>
    public MakerNoteOffsetBase OffsetBase { get; }

    /// <summary>The note's offset from the start of the block's TIFF header.</summary>
    public long Offset { get; }
}
