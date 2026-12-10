namespace Darkraise.Imaging.Metadata;

/// <summary>
/// An EXIF block: its byte order and directories, every entry kept, unknown tags and types included. The model is
/// immutable.
/// </summary>
public sealed class ExifData
{
    internal ExifData(
        ExifByteOrder byteOrder,
        ExifDirectory ifd0,
        ExifDirectory? ifd1 = null,
        ExifDirectory? exifIfd = null,
        ExifDirectory? gps = null,
        ExifDirectory? interop = null,
        IReadOnlyList<ExifDirectory>? subIfds = null,
        ExifMakerNote? makerNote = null,
        bool isIncomplete = false
    )
    {
        ByteOrder = byteOrder;
        Ifd0 = ifd0;
        Ifd1 = ifd1;
        ExifIfd = exifIfd;
        Gps = gps;
        Interop = interop;
        SubIfds = subIfds ?? [];
        MakerNote = makerNote;
        IsIncomplete = isIncomplete;
    }

    private ExifData(ExifData other)
        : this(
            other.ByteOrder,
            other.Ifd0,
            other.Ifd1,
            other.ExifIfd,
            other.Gps,
            other.Interop,
            other.SubIfds,
            other.MakerNote,
            other.IsIncomplete
        ) { }

    /// <summary>The block's byte order.</summary>
    public ExifByteOrder ByteOrder { get; }

    /// <summary>IFD0, the primary image's directory.</summary>
    public ExifDirectory Ifd0 { get; private init; }

    /// <summary>IFD1, the thumbnail's directory, or <see langword="null"/>.</summary>
    public ExifDirectory? Ifd1 { get; private init; }

    /// <summary>The Exif directory (tag 0x8769), or <see langword="null"/>.</summary>
    public ExifDirectory? ExifIfd { get; private init; }

    /// <summary>The GPS directory (tag 0x8825), or <see langword="null"/>.</summary>
    public ExifDirectory? Gps { get; private init; }

    /// <summary>The Interoperability directory (tag 0xA005 of the Exif directory), or <see langword="null"/>.</summary>
    public ExifDirectory? Interop { get; private init; }

    /// <summary>The TIFF SubIFDs of IFD0 (tag 0x014A), in stored order.</summary>
    public IReadOnlyList<ExifDirectory> SubIfds { get; private init; }

    /// <summary>The maker note of the Exif directory, or <see langword="null"/>.</summary>
    public ExifMakerNote? MakerNote { get; private init; }

    /// <summary>
    /// <see langword="true"/> when a pointer of the block was dropped while reading (a loop or a pointer outside the
    /// block), so the model lacks a directory the block names.
    /// </summary>
    public bool IsIncomplete { get; }

    // A new block with the entry added to or replacing the one with its tag in the named directory, the directory and
    // the pointers that lead to it created when absent. The entry's value is converted to the block's byte order.
    internal ExifData With(ExifIfdKind kind, ExifEntry entry)
    {
        ArgumentNullException.ThrowIfNull(entry);
        entry = entry.InByteOrder(ByteOrder == ExifByteOrder.LittleEndian);
        var makerNote = kind == ExifIfdKind.Exif && entry.Tag == ExifTags.MakerNote ? null : MakerNote;
        return kind switch
        {
            ExifIfdKind.Ifd0 => new ExifData(this) { Ifd0 = Ifd0.With(entry) },
            ExifIfdKind.Ifd1 => new ExifData(this) { Ifd1 = (Ifd1 ?? ExifDirectory.Empty).With(entry) },
            ExifIfdKind.Exif => new ExifData(this)
            {
                Ifd0 = WithPointer(Ifd0, ExifTags.ExifIfd),
                ExifIfd = (ExifIfd ?? ExifDirectory.Empty).With(entry),
                MakerNote = makerNote,
            },
            ExifIfdKind.Gps => new ExifData(this)
            {
                Ifd0 = WithPointer(Ifd0, ExifTags.GpsIfd),
                Gps = (Gps ?? ExifDirectory.Empty).With(entry),
            },
            ExifIfdKind.Interop => new ExifData(this)
            {
                Ifd0 = WithPointer(Ifd0, ExifTags.ExifIfd),
                ExifIfd = WithPointer(ExifIfd ?? ExifDirectory.Empty, ExifTags.InteropIfd),
                Interop = (Interop ?? ExifDirectory.Empty).With(entry),
            },
            _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, "Unknown EXIF directory."),
        };
    }

    // A new block without the tag in the named directory. Removing a pointer tag removes the directory it names, and
    // the directories below it; removing the maker note's entry removes MakerNote.
    internal ExifData Without(ExifIfdKind kind, ushort tag)
    {
        switch (kind)
        {
            case ExifIfdKind.Ifd0:
                return new ExifData(this)
                {
                    Ifd0 = Ifd0.Without(tag),
                    ExifIfd = tag == ExifTags.ExifIfd ? null : ExifIfd,
                    Interop = tag == ExifTags.ExifIfd ? null : Interop,
                    MakerNote = tag == ExifTags.ExifIfd ? null : MakerNote,
                    Gps = tag == ExifTags.GpsIfd ? null : Gps,
                    SubIfds = tag == ExifTags.SubIfds ? [] : SubIfds,
                };
            case ExifIfdKind.Ifd1:
                return Ifd1 is null ? this : new ExifData(this) { Ifd1 = Ifd1.Without(tag) };
            case ExifIfdKind.Exif:
                return ExifIfd is null
                    ? this
                    : new ExifData(this)
                    {
                        ExifIfd = ExifIfd.Without(tag),
                        Interop = tag == ExifTags.InteropIfd ? null : Interop,
                        MakerNote = tag == ExifTags.MakerNote ? null : MakerNote,
                    };
            case ExifIfdKind.Gps:
                return Gps is null ? this : new ExifData(this) { Gps = Gps.Without(tag) };
            case ExifIfdKind.Interop:
                return Interop is null ? this : new ExifData(this) { Interop = Interop.Without(tag) };
            default:
                throw new ArgumentOutOfRangeException(nameof(kind), kind, "Unknown EXIF directory.");
        }
    }

    // The pointer's value is a placeholder: the layout writes the directory's real offset.
    private static ExifDirectory WithPointer(ExifDirectory directory, ushort pointerTag) =>
        directory.Find(pointerTag) is null ? directory.With(ExifEntry.Create(pointerTag, 4, 1, new byte[4])) : directory;
}
