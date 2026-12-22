using Darkraise.Imaging;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Metadata;
using Darkraise.IO;

namespace Darkraise.Win32UI.Imaging.Codecs;

/// <summary>
/// Writes EXIF, XMP and IPTC into a TIFF that WIC has just encoded. The file's image directory is also EXIF's IFD0, so a
/// source block cannot replace it: the entries go in one by one, and of IFD0 only those that describe the photograph.
/// </summary>
internal static class TiffMetadataEmbedder
{
    private const ushort Byte = 1;
    private const ushort Long = 4;
    private const ushort Undefined = 7;

    // Room for the directories the rewrite appends, so its buffer is allocated once.
    private const int DirectorySlack = 4096;

    // The IFD0 tags that are true of the photograph whatever file holds it. Everything else in a source's IFD0 may say
    // how that file stores its pixels (FillOrder, DNGVersion, ImageSourceData), which is wrong of this one, or is an
    // offset into the source.
    internal static readonly HashSet<ushort> CarriedIfd0Tags =
    [
        ExifTags.DocumentName,
        ExifTags.ImageDescription,
        ExifTags.Make,
        ExifTags.Model,
        ExifTags.XResolution,
        ExifTags.YResolution,
        ExifTags.PageName,
        ExifTags.ResolutionUnit,
        ExifTags.Software,
        ExifTags.DateTime,
        ExifTags.Artist,
        ExifTags.HostComputer,
        ExifTags.WhitePoint,
        ExifTags.PrimaryChromaticities,
        ExifTags.YCbCrCoefficients,
        ExifTags.YCbCrPositioning,
        ExifTags.ReferenceBlackWhite,
        18246, // Rating
        18249, // RatingPercent
        ExifTags.Copyright,
        40091, // XPTitle
        40092, // XPComment
        40093, // XPAuthor
        40094, // XPKeywords
        40095, // XPSubject
    ];

    /// <summary>
    /// Returns the file with the blocks written into it, or the file as it is when there is nothing to write or the
    /// rewrite fails: metadata never fails an export.
    /// </summary>
    public static byte[] Embed(byte[] tiff, ImageMetadata blocks)
    {
        bool little = tiff is [(byte)'I', ..];
        var edit = new MetadataEdit();
        bool any = blocks.Exif is { } exif && AddExif(edit, exif, little);
        if (blocks.Xmp is { Length: > 0 } xmp)
        {
            edit.SetExifEntry(ExifIfdKind.Ifd0, ExifTags.Xmp, Byte, (uint)xmp.Length, xmp);
            any = true;
        }
        if (blocks.Iptc is { Length: > 0 } iptc)
        {
            // Typed LONG but not made of numbers: swapped here so that the writer's own swap stores the bytes as given.
            var longs = new byte[(iptc.Length + 3) / 4 * 4];
            iptc.CopyTo(longs, 0);
            if (little)
                Swap(longs, 4);
            edit.SetExifEntry(ExifIfdKind.Ifd0, ExifTags.Iptc, Long, (uint)(longs.Length / 4), longs);
            any = true;
        }

        long capacity =
            (long)tiff.Length
            + (blocks.Exif?.Length ?? 0)
            + (blocks.Xmp?.Length ?? 0)
            + (blocks.Iptc?.Length ?? 0)
            + DirectorySlack;
        if (!any || capacity > Array.MaxLength)
            return tiff;
        try
        {
            using IByteSource source = ByteSource.FromMemory(tiff);
            using var output = new MemoryStream((int)capacity);
            MetadataWriter.Rewrite(source, output, edit, cancellationToken: CancellationToken.None);
            return output.ToArray();
        }
        catch (Exception e)
            when (e
                    is MalformedFileException
                        or ImageLimitExceededException
                        or UnsupportedFormatException
                        or NotSupportedException
            )
        {
            return tiff;
        }
    }

    // IFD1 is left out because a TIFF's next directory is its second page.
    private static bool AddExif(MetadataEdit edit, byte[] block, bool little)
    {
        ExifData? exif;
        try
        {
            exif = MetadataReader.Parse(new ImageMetadata(Exif: block)).Exif;
        }
        catch (Exception e) when (e is MalformedFileException or ImageLimitExceededException)
        {
            return false;
        }
        if (exif is null)
            return false;
        bool sameOrder = little == (exif.ByteOrder == ExifByteOrder.LittleEndian);
        bool any = false;
        AddDirectory(ExifIfdKind.Ifd0, exif.Ifd0);
        AddDirectory(ExifIfdKind.Exif, exif.ExifIfd);
        AddDirectory(ExifIfdKind.Gps, exif.Gps);
        AddDirectory(ExifIfdKind.Interop, exif.Interop);
        return any;

        void AddDirectory(ExifIfdKind kind, ExifDirectory? directory)
        {
            foreach (ExifEntry entry in directory?.Entries ?? [])
            {
                bool carried = kind == ExifIfdKind.Ifd0 ? CarriedIfd0Tags.Contains(entry.Tag) : !NamesAnOffset(entry.Tag);
                int unit = SwapUnit(entry.Type);
                if (!carried || unit == 0 || entry.IsDeferred || (!sameOrder && FollowsBlockOrder(entry)))
                    continue;
                byte[] value = entry.Value.ToArray();
                if (exif.ByteOrder == ExifByteOrder.LittleEndian)
                    Swap(value, unit);
                edit.SetExifEntry(kind, entry.Tag, entry.Type, (uint)entry.Count, value);
                any = true;
            }
        }
    }

    // The pointers, which the writer makes anew, and the maker note, which often holds offsets from the source's TIFF
    // header that would name the wrong bytes in another file.
    private static bool NamesAnOffset(ushort tag) =>
        tag is ExifTags.SubIfds or ExifTags.ExifIfd or ExifTags.GpsIfd or ExifTags.InteropIfd or ExifTags.MakerNote;

    // UNDEFINED values that hold numbers or UTF-16 text in the byte order of their block. The type hides them from any
    // swap, so in a file of the other order they would read as different values.
    private static bool FollowsBlockOrder(ExifEntry entry) =>
        entry.Type == Undefined
        && (
            entry.Tag
                is ExifTags.Oecf
                    or ExifTags.SpatialFrequencyResponse
                    or ExifTags.CfaPattern
                    or ExifTags.DeviceSettingDescription
                    or ExifTags.SourceExposureTimesOfCompositeImage
            || entry.Value.Span.StartsWith("UNICODE\0"u8)
        );

    // The bytes that swap together in a value of the type; 0 for an offset (IFD, IFD8) and for a type of no known size,
    // whose value field may be one.
    private static int SwapUnit(ushort type) =>
        type switch
        {
            1 or 2 or 6 or 7 => 1,
            3 or 8 => 2,
            4 or 5 or 9 or 10 or 11 => 4,
            12 or 16 or 17 => 8,
            _ => 0,
        };

    private static void Swap(byte[] bytes, int unit)
    {
        for (int i = 0; unit > 1 && i + unit <= bytes.Length; i += unit)
            bytes.AsSpan(i, unit).Reverse();
    }
}
