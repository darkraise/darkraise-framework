using Darkraise.IO;
using Darkraise.IO.Containers;

namespace Darkraise.Imaging.Codecs.Tiff;

// D13: an encode's blocks as entries of the page's directory, which is also EXIF's IFD0. The ICC profile (34675), XMP
// (700) and IPTC (33723, its LONG array padded with zeros) are stored as given. Of the EXIF block, IFD0 gives only the
// entries that are true of the photograph whatever file holds it, and the Exif, GPS and Interop directories all but their
// pointers and the maker note, whose offsets would name the wrong bytes here. These are TiffMetadataEmbedder's rules in
// Darkraise.Win32UI, which completes WicTiffCodec's files; the codec module cannot reference it, so they exist twice.
// Values are brought to the file's little-endian order, and an UNDEFINED value that holds numbers or UTF-16 text in its
// block's order is left out of a big-endian block. A block, directory or entry that cannot be read is left out, so
// metadata never fails an encode. The values carried total at most the block's length: a sound block's values are
// distinct bytes of it, so only entries that share their bytes are left out, and a small block cannot make a large file.
internal static class TiffMetadataWriter
{
    private const ushort Byte = 1;
    private const ushort Long = 4;
    private const ushort Undefined = 7;

    // The metadata module's MetadataLimits.MaxLoadedValueBytes: it defers a larger value, which the embedder leaves out.
    private const int MaxValueBytes = 1_048_576;

    private static readonly TiffHeaderRules ExifHeader = new(true, true, true, false, []);

    private static readonly ContainerLimits ExifLimits = new(
        MaxNestingDepth: 4,
        MaxChainLength: 1,
        MaxValueBytes: long.MaxValue,
        MaxTotalBytes: long.MaxValue
    );

    // The IFD0 tags that are true of the photograph whatever file holds it. Everything else in a source's IFD0 may say how
    // that file stores its pixels (FillOrder, DNGVersion, ImageSourceData), which is wrong of this one, or is an offset
    // into the source.
    internal static readonly HashSet<ushort> CarriedIfd0Tags =
    [
        TiffTags.DocumentName,
        TiffTags.ImageDescription,
        TiffTags.Make,
        TiffTags.Model,
        TiffTags.XResolution,
        TiffTags.YResolution,
        TiffTags.PageName,
        TiffTags.ResolutionUnit,
        TiffTags.Software,
        TiffTags.DateTime,
        TiffTags.Artist,
        TiffTags.HostComputer,
        TiffTags.WhitePoint,
        TiffTags.PrimaryChromaticities,
        TiffTags.YCbCrCoefficients,
        TiffTags.YCbCrPositioning,
        TiffTags.ReferenceBlackWhite,
        TiffTags.Rating,
        TiffTags.RatingPercent,
        TiffTags.Copyright,
        TiffTags.XpTitle,
        TiffTags.XpComment,
        TiffTags.XpAuthor,
        TiffTags.XpKeywords,
        TiffTags.XpSubject,
    ];

    public static void Add(TiffIfdBuilder ifd0, ImageMetadata? metadata)
    {
        ArgumentNullException.ThrowIfNull(ifd0);
        if (metadata is null)
        {
            return;
        }

        if (metadata.Exif is { Length: > 0 } exif)
        {
            AddExif(ifd0, exif);
        }

        if (metadata.IccProfile is { Length: > 0 } icc)
        {
            ifd0.AddBytes(TiffTags.IccProfile, Undefined, icc);
        }

        if (metadata.Xmp is { Length: > 0 } xmp)
        {
            ifd0.AddBytes(TiffTags.Xmp, Byte, xmp);
        }

        if (metadata.Iptc is { Length: > 0 } iptc)
        {
            var longs = new byte[(iptc.Length + 3) / 4 * 4];
            iptc.CopyTo(longs, 0);
            ifd0.AddBytes(TiffTags.Iptc, Long, longs);
        }
    }

    // IFD1 is left out because a TIFF's next directory is its second page.
    private static void AddExif(TiffIfdBuilder ifd0, byte[] block)
    {
        using IByteSource source = ByteSource.FromMemory(block);
        TiffReader reader;
        TiffIfd first;
        try
        {
            reader = TiffReader.Open(source, 0, ExifLimits, ExifHeader);
            first = reader.ReadIfd(reader.FirstIfdOffset);
        }
        catch (Exception e) when (e is MalformedFileException or ImageLimitExceededException)
        {
            return;
        }

        var visited = new HashSet<long> { first.Offset };
        TiffIfd? exif = Follow(reader, first, TiffTags.ExifIfd, visited);
        TiffIfd? gps = Follow(reader, first, TiffTags.GpsIfd, visited);
        TiffIfd? interop = exif is null ? null : Follow(reader, exif, TiffTags.InteropIfd, visited);

        long remaining = block.Length;
        Add(ifd0, Carried(reader, first, CarriedIfd0Tags.Contains, ref remaining));
        List<Value> exifEntries = exif is null ? [] : Carried(reader, exif, static tag => !NamesAnOffset(tag), ref remaining);
        List<Value> interopEntries = interop is null
            ? []
            : Carried(reader, interop, static tag => !NamesAnOffset(tag), ref remaining);
        if (exifEntries.Count > 0 || interopEntries.Count > 0)
        {
            TiffIfdBuilder exifIfd = ifd0.AddSubIfd(TiffTags.ExifIfd);
            Add(exifIfd, exifEntries);
            if (interopEntries.Count > 0)
            {
                Add(exifIfd.AddSubIfd(TiffTags.InteropIfd), interopEntries);
            }
        }

        List<Value> gpsEntries = gps is null ? [] : Carried(reader, gps, static tag => !NamesAnOffset(tag), ref remaining);
        if (gpsEntries.Count > 0)
        {
            Add(ifd0.AddSubIfd(TiffTags.GpsIfd), gpsEntries);
        }
    }

    // The directory one IFD offset of the pointer names, as the metadata module follows it: type LONG, IFD, LONG8 or
    // IFD8, count 1, not 0, not a directory already followed; null otherwise, or when it cannot be read.
    private static TiffIfd? Follow(TiffReader reader, TiffIfd parent, ushort pointerTag, HashSet<long> visited)
    {
        if (
            parent.Find(pointerTag) is not { Type: 4 or 13 or 16 or 18, Count: 1 } pointer
            || pointer.ValueOrOffset == 0
            || !visited.Add((long)Math.Min(pointer.ValueOrOffset, long.MaxValue))
        )
        {
            return null;
        }

        try
        {
            return reader.ReadIfd((long)Math.Min(pointer.ValueOrOffset, long.MaxValue));
        }
        catch (Exception e) when (e is MalformedFileException or ImageLimitExceededException)
        {
            return null;
        }
    }

    // The entries of a directory the rules carry, the first readable one of each tag, values in little-endian order. A
    // type with no known size or a BigTIFF one (a classic file cannot hold it), a value the module defers (over its 1 MiB,
    // or a strip, tile or free-space table), a value past the block and one over the remaining bytes are left out. Every
    // value read takes its bytes from the remaining ones, carried or not.
    private static List<Value> Carried(TiffReader reader, TiffIfd directory, Func<ushort, bool> keep, ref long remaining)
    {
        var seen = new HashSet<ushort>();
        var carried = new List<Value>();
        foreach (TiffEntry entry in directory.Entries)
        {
            int unit = SwapUnit(entry.Type);
            if (
                unit == 0
                || seen.Contains(entry.Tag)
                || !keep(entry.Tag)
                || TiffMetadataReader.StructureTags.Contains(entry.Tag)
                || entry.StoredSize > MaxValueBytes
                || entry.StoredSize > (ulong)remaining
            )
            {
                continue;
            }

            byte[] value;
            try
            {
                value = reader.ReadBytes(entry);
            }
            catch (MalformedFileException)
            {
                continue;
            }

            remaining -= value.Length;
            if (!reader.LittleEndian)
            {
                if (FollowsBlockOrder(entry.Tag, entry.Type, value))
                {
                    continue;
                }

                Swap(value, unit);
            }

            seen.Add(entry.Tag);
            carried.Add(new Value(entry.Tag, entry.Type, value));
        }

        return carried;
    }

    private static void Add(TiffIfdBuilder builder, List<Value> values)
    {
        foreach (Value value in values)
        {
            builder.AddBytes(value.Tag, value.Type, value.Bytes);
        }
    }

    // The pointers, which the writer makes anew, and the maker note, which often holds offsets from the source's TIFF
    // header that would name the wrong bytes in another file.
    private static bool NamesAnOffset(ushort tag) =>
        tag is TiffTags.SubIfds or TiffTags.ExifIfd or TiffTags.GpsIfd or TiffTags.InteropIfd or TiffTags.MakerNote;

    // UNDEFINED values that hold numbers or UTF-16 text in the byte order of their block. The type hides them from any
    // swap, so in a file of the other order they would read as different values.
    private static bool FollowsBlockOrder(ushort tag, ushort type, ReadOnlySpan<byte> value) =>
        type == Undefined
        && (
            tag
                is TiffTags.Oecf
                    or TiffTags.SpatialFrequencyResponse
                    or TiffTags.CfaPattern
                    or TiffTags.DeviceSettingDescription
                    or TiffTags.SourceExposureTimesOfCompositeImage
            || value.StartsWith("UNICODE\0"u8)
        );

    // The bytes that swap together in a value of a classic TIFF type; 0 for an offset (IFD), a BigTIFF type and a type of
    // no known size.
    private static int SwapUnit(ushort type) =>
        type switch
        {
            1 or 2 or 6 or 7 => 1,
            3 or 8 => 2,
            4 or 5 or 9 or 10 or 11 => 4,
            12 => 8,
            _ => 0,
        };

    private static void Swap(byte[] bytes, int unit)
    {
        for (int i = 0; unit > 1 && i + unit <= bytes.Length; i += unit)
        {
            bytes.AsSpan(i, unit).Reverse();
        }
    }

    private readonly record struct Value(ushort Tag, ushort Type, byte[] Bytes);
}
