using System.Buffers.Binary;
using Darkraise.IO;
using Darkraise.IO.Containers;

namespace Darkraise.Imaging.Codecs.Tiff;

// D11: the ICC profile (34675), XMP (700) and IPTC (33723) of a page's directory, and an EXIF block laid out from it
// in the file's byte order: the directory without its image-data, block and SubIFDs tags, plus the Exif, GPS and
// Interop directories. Entries of a type classic TIFF lacks, later duplicates of a tag, the maker note and values over
// the metadata module's MaxLoadedValueBytes are left out, and a value, directory or block that cannot be read is left
// out alone, so metadata never fails a readable picture; only passing MaxMetadataBytes, charged before anything is
// read, does. The EXIF block is left out when it holds only resolution tags, and IPTC loses the zeros that pad its
// LONG array when its data sets end cleanly before them, as WicTiffCodec does.
internal static class TiffMetadataReader
{
    internal const string IgnoredCode = "tiff.metadata-ignored";

    // The metadata module's MetadataLimits.MaxLoadedValueBytes: its EXIF block leaves a larger value out.
    private const int MaxValueBytes = 1_048_576;

    private static readonly HashSet<ushort> ImageDataTags =
    [
        TiffTags.NewSubfileType,
        TiffTags.SubfileType,
        TiffTags.ImageWidth,
        TiffTags.ImageLength,
        TiffTags.BitsPerSample,
        TiffTags.Compression,
        TiffTags.Photometric,
        TiffTags.StripOffsets,
        TiffTags.SamplesPerPixel,
        TiffTags.RowsPerStrip,
        TiffTags.StripByteCounts,
        TiffTags.PlanarConfiguration,
        TiffTags.FreeOffsets,
        TiffTags.FreeByteCounts,
        TiffTags.Predictor,
        TiffTags.ColorMap,
        TiffTags.TileWidth,
        TiffTags.TileLength,
        TiffTags.TileOffsets,
        TiffTags.TileByteCounts,
        TiffTags.ExtraSamples,
        TiffTags.SampleFormat,
        TiffTags.JpegTables,
        TiffTags.JpegInterchangeFormat,
        TiffTags.JpegInterchangeFormatLength,
        TiffTags.YCbCrSubsampling,
    ];

    private static readonly HashSet<ushort> BlockTags =
    [
        TiffTags.Xmp,
        TiffTags.Iptc,
        TiffTags.PhotoshopResources,
        TiffTags.IccProfile,
    ];

    // The metadata module defers these in every directory, so its EXIF block leaves them out.
    internal static readonly HashSet<ushort> StructureTags =
    [
        TiffTags.StripOffsets,
        TiffTags.StripByteCounts,
        TiffTags.TileOffsets,
        TiffTags.TileByteCounts,
        TiffTags.FreeOffsets,
        TiffTags.FreeByteCounts,
    ];

    // The blocks, and why the first thing left out was left out (null when nothing was).
    public static (ImageMetadata Blocks, string? Ignored) Read(
        TiffReader reader,
        TiffIfd directory,
        DecodeLimits limits,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(reader);
        ArgumentNullException.ThrowIfNull(directory);
        ArgumentNullException.ThrowIfNull(limits);
        var walk = new Walk(reader, limits, cancellationToken);
        byte[]? icc = walk.Block(directory, TiffTags.IccProfile, "the ICC profile");
        byte[]? xmp = walk.Block(directory, TiffTags.Xmp, "XMP");
        byte[]? iptc = walk.Block(directory, TiffTags.Iptc, "IPTC");
        byte[]? exif = walk.Exif(directory);
        return (new ImageMetadata(icc, exif, xmp, iptc is null ? null : WithoutPadding(iptc)), walk.Ignored);
    }

    // A later page's ICC profile alone, null when it has none or it cannot be read: each page's header carries its own
    // profile, and no caller sees a later page's other metadata. Its bytes also count against the call's reads, so
    // pages that share one large profile cannot multiply them.
    public static byte[]? ReadIccProfile(
        TiffReader reader,
        TiffIfd directory,
        DecodeLimits limits,
        TiffBudget budget,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(reader);
        ArgumentNullException.ThrowIfNull(directory);
        ArgumentNullException.ThrowIfNull(limits);
        return new Walk(reader, limits, cancellationToken, budget).Block(directory, TiffTags.IccProfile, "the ICC profile");
    }

    // Tag 33723 is an array of LONGs, so writers pad the IIM with up to three zeros. They are cut only when the data
    // sets end cleanly right before them.
    internal static byte[] WithoutPadding(byte[] iim)
    {
        ReadOnlySpan<byte> bytes = iim;
        int end = 0;
        while (end < bytes.Length && bytes[end] == 0x1C)
        {
            if (bytes.Length - end < 5)
            {
                return iim;
            }

            uint length = BinaryPrimitives.ReadUInt16BigEndian(bytes[(end + 3)..]);
            int start = end + 5;
            if ((length & 0x8000) != 0)
            {
                int lengthBytes = (int)(length & 0x7FFF);
                if (lengthBytes is 0 or > 4 || bytes.Length - start < lengthBytes)
                {
                    return iim;
                }

                length = 0;
                foreach (byte part in bytes.Slice(start, lengthBytes))
                {
                    length = (length << 8) | part;
                }

                start += lengthBytes;
            }

            if (length > bytes.Length - start)
            {
                return iim;
            }

            end = start + (int)length;
        }

        ReadOnlySpan<byte> rest = bytes[end..];
        return end > 0 && rest.Length is > 0 and < 4 && !rest.ContainsAnyExcept((byte)0) ? iim[..end] : iim;
    }

    private sealed class Walk(
        TiffReader reader,
        DecodeLimits limits,
        CancellationToken cancellationToken,
        TiffBudget? budget = null
    )
    {
        private long _charged;

        public string? Ignored { get; private set; }

        public byte[]? Block(TiffIfd directory, ushort tag, string what)
        {
            if (directory.Find(tag) is not { } entry)
            {
                return null;
            }

            if (!Readable(entry, $"{what} (tag {tag})"))
            {
                return null;
            }

            Charge((long)entry.StoredSize, $"{what} (tag {tag})");
            budget?.Read((long)entry.StoredSize, $"TIFF {what} of the directory at {directory.Offset}");
            return reader.ReadBytes(entry);
        }

        public byte[]? Exif(TiffIfd ifd0)
        {
            var visited = new HashSet<long> { ifd0.Offset };
            TiffIfd? exif = Follow(ifd0, TiffTags.ExifIfd, visited);
            TiffIfd? gps = Follow(ifd0, TiffTags.GpsIfd, visited);
            TiffIfd? interop = exif is null ? null : Follow(exif, TiffTags.InteropIfd, visited);

            List<TiffEntry> main = Kept(ifd0, KeptInIfd0);
            List<TiffEntry>? exifEntries = exif is null
                ? null
                : Kept(exif, tag => tag is not (TiffTags.MakerNote or TiffTags.InteropIfd));
            List<TiffEntry>? gpsEntries = gps is null ? null : Kept(gps, static _ => true);
            List<TiffEntry>? interopEntries = interop is null ? null : Kept(interop, static _ => true);
            if (exifEntries is null && gpsEntries is null && main.TrueForAll(IsResolution))
            {
                return null;
            }

            int directories = 1 + (exifEntries is null ? 0 : 1) + (gpsEntries is null ? 0 : 1) + (interopEntries is null ? 0 : 1);
            int pointers = directories - 1;
            long size = 8 + (6L * directories) + (12L * pointers);
            foreach (List<TiffEntry>? entries in (List<TiffEntry>?[])[main, exifEntries, gpsEntries, interopEntries])
            {
                foreach (TiffEntry entry in entries ?? [])
                {
                    long stored = (long)entry.StoredSize;
                    size += 12 + (stored > 4 ? (stored + 1) & ~1L : 0);
                }
            }

            if (size > uint.MaxValue || size > Array.MaxLength)
            {
                throw new LimitExceededException(
                    $"The TIFF's EXIF block would take {size} bytes, more than one array and 32-bit offsets can hold."
                );
            }

            Charge(size, "the EXIF block");
            var writer = new TiffIfdWriter(reader.LittleEndian);
            TiffIfdBuilder root = writer.AddIfd();
            Add(root, main);
            if (exifEntries is not null)
            {
                TiffIfdBuilder exifBuilder = root.AddSubIfd(TiffTags.ExifIfd);
                Add(exifBuilder, exifEntries);
                if (interopEntries is not null)
                {
                    Add(exifBuilder.AddSubIfd(TiffTags.InteropIfd), interopEntries);
                }
            }

            if (gpsEntries is not null)
            {
                Add(root.AddSubIfd(TiffTags.GpsIfd), gpsEntries);
            }

            TiffLayout layout = writer.Layout(8);
            var block = new byte[layout.TotalSize];
            writer.WriteTo(block, withHeader: true);
            return block;
        }

        private static bool KeptInIfd0(ushort tag) =>
            !ImageDataTags.Contains(tag)
            && !BlockTags.Contains(tag)
            && tag is not (TiffTags.SubIfds or TiffTags.ExifIfd or TiffTags.GpsIfd);

        private static bool IsResolution(TiffEntry entry) =>
            entry.Tag is TiffTags.XResolution or TiffTags.YResolution or TiffTags.ResolutionUnit;

        // The directory one IFD offset of the pointer names, as the metadata module follows it: type LONG, IFD,
        // LONG8 or IFD8, count 1, not 0, not a directory already followed. Null, with the reason kept, otherwise.
        private TiffIfd? Follow(TiffIfd parent, ushort pointerTag, HashSet<long> visited)
        {
            if (parent.Find(pointerTag) is not { } pointer)
            {
                return null;
            }

            string what = $"the directory of pointer tag {pointerTag}";
            if (pointer.Type is not (4 or 13 or 16 or 18) || pointer.Count != 1 || pointer.ValueOrOffset == 0)
            {
                Ignore($"{what}: the pointer has type {pointer.Type}, count {pointer.Count} and value {pointer.ValueOrOffset}");
                return null;
            }

            long offset = (long)Math.Min(reader.ReadUInt64s(pointer)[0], long.MaxValue);
            if (!visited.Add(offset))
            {
                Ignore($"{what}: offset {offset} names a directory already read");
                return null;
            }

            try
            {
                return reader.ReadIfd(offset);
            }
            catch (Exception e) when (e is MalformedFileException or LimitExceededException)
            {
                Ignore($"{what}: {e.Message}");
                return null;
            }
        }

        // The entries an EXIF directory keeps, one per tag, in tag order.
        private List<TiffEntry> Kept(TiffIfd directory, Func<ushort, bool> keep)
        {
            var seen = new HashSet<ushort>();
            var kept = new List<TiffEntry>();
            foreach (TiffEntry entry in directory.Entries)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (seen.Contains(entry.Tag) || !keep(entry.Tag) || StructureTags.Contains(entry.Tag))
                {
                    continue;
                }

                // A type classic TIFF lacks and a value over the module's cap are sound data the block cannot or does
                // not carry, so only an unreadable value is reported. A later entry of the tag stands in for one left
                // out, as it does in the module's block.
                if (entry.Type is 0 or > 13 || entry.StoredSize > MaxValueBytes || !Readable(entry, $"EXIF tag {entry.Tag}"))
                {
                    continue;
                }

                seen.Add(entry.Tag);
                kept.Add(entry);
            }

            kept.Sort(static (a, b) => a.Tag.CompareTo(b.Tag));
            return kept;
        }

        private void Add(TiffIfdBuilder builder, List<TiffEntry> entries)
        {
            foreach (TiffEntry entry in entries)
            {
                builder.AddBytes(entry.Tag, entry.Type, reader.ReadBytes(entry));
            }
        }

        // Whether the value lies inside the file in a known type; the reason is kept when it does not.
        private bool Readable(TiffEntry entry, string what)
        {
            try
            {
                reader.ReadBytes(entry, []);
                return true;
            }
            catch (MalformedFileException e)
            {
                Ignore($"{what}: {e.Message}");
                return false;
            }
        }

        private void Charge(long bytes, string what)
        {
            if (bytes > limits.MaxMetadataBytes - _charged)
            {
                throw new LimitExceededException(
                    $"The TIFF's {what} brings its metadata to {_charged + bytes} bytes; the MaxMetadataBytes limit is {limits.MaxMetadataBytes}."
                );
            }

            _charged += bytes;
        }

        private void Ignore(string reason) => Ignored ??= reason;
    }
}
