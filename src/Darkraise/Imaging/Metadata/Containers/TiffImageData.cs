using Darkraise.IO;
using Darkraise.IO.Containers;

namespace Darkraise.Imaging.Metadata.Containers;

// The places of the pictures that directories of a TIFF-family file name: strips, tiles, JPEGInterchangeFormat streams
// and an RW2's raw data (whose place is unknown where the file states no size for it). A rewrite writes into none of
// them, and refuses a file where one runs past the end, because a decoder would take the appended bytes for pixels. A few
// wrong sizes that cameras are known to write are a warning instead.
internal sealed class TiffImageData(IByteSource source, TiffReader reader, MetadataLimits limits, List<MetadataWarning> warnings)
{
    // Panasonic's RawDataOffset, which stands for StripOffsets in an RW2 and is MinSampleValue in any other file.
    private const ushort RawDataOffset = 0x0118;

    // The sensor's width and height in an RW2.
    private const ushort SensorWidth = 0x0002;

    private const ushort SensorHeight = 0x0003;

    private const ushort Rw2Magic = 0x0055;

    private const ushort YCbCrSubSampling = 0x0212;

    private const ushort YCbCr = 6;

    private const ushort ColorFilterArray = 32803;

    private const ushort LinearRaw = 34892;

    private const ushort LosslessJpeg = 7;

    private List<(long Start, long End)> _ranges = [];
    private long _located;

    // Sorted and disjoint once every directory was added.
    public IReadOnlyList<(long Start, long End)> Ranges => _ranges;

    // Adds the places the directory names, for an output of outputLength bytes that starts with the source's.
    public void Add(TiffIfd ifd, long outputLength)
    {
        // The TIFF codec takes the last of either tag for strips and tiles alike.
        var counts = Last(ifd, ExifTags.StripByteCounts, ExifTags.TileByteCounts);
        if (Last(ifd, ExifTags.StripOffsets, ExifTags.TileOffsets) is { } offsets)
        {
            AddSegments(ifd, offsets, counts, outputLength);
        }

        if (reader.Magic == Rw2Magic && ifd.Find(RawDataOffset) is { ValueOrOffset: > 0 } raw)
        {
            AddSegments(ifd, raw, counts, outputLength);
        }

        if (
            ifd.Find(ExifTags.JpegInterchangeFormat) is { Count: 1 } jpeg
            && ifd.Find(ExifTags.JpegInterchangeFormatLength) is { Count: 1 } length
        )
        {
            AddSegments(ifd, jpeg, length, outputLength);
        }
    }

    public void Complete() => _ranges = TiffAppendWriter.Merge(_ranges);

    private void AddSegments(TiffIfd ifd, TiffEntry offsetsEntry, TiffEntry? countsEntry, long outputLength)
    {
        if (Values(offsetsEntry) is not { } offsets)
        {
            return;
        }

        ulong[]? counts = countsEntry is { Count: > 0 } stored ? Values(stored) : null;
        bool isStream = offsetsEntry.Tag is ExifTags.JpegInterchangeFormat or RawDataOffset;
        bool isRaw = IsRaw(ifd);
        ulong compression = First(ifd, ExifTags.Compression) ?? 1;
        bool isTiled = ifd.Find(ExifTags.TileWidth) is not null || ifd.Find(ExifTags.TileLength) is not null;
        ulong size = isStream ? 0 : UncompressedSize(ifd, isTiled);
        ulong needed = isRaw || compression != 1 ? 0 : size;

        // The TIFF codec takes an offset that is missing for 0, so the strips or tiles without one start at the header.
        int places = isStream ? offsets.Length : Math.Max(offsets.Length, counts?.Length ?? Planes(ifd));
        for (int i = 0; i < places && (counts is null || i < counts.Length); i++)
        {
            ulong offset = i < offsets.Length ? offsets[i] : 0;
            ulong count = counts is null ? needed : counts[i];

            // The TIFF codec, as libtiff, reads the picture's size where the stored count of a single strip is smaller.
            if (i == 0 && !isTiled && offset != 0 && count < needed)
            {
                if (count > 0 && !IsInside(offset, needed) && IsPreview(ifd))
                {
                    Warn(ifd, "smaller than its picture, which would run");
                }
                else
                {
                    count = needed;
                }
            }

            if (count == 0 || offset >= (ulong)outputLength)
            {
                continue;
            }

            if (IsInside(offset, count))
            {
                _ranges.Add(((long)offset, (long)(offset + count)));
            }
            else if (isRaw && compression == LosslessJpeg && count == size)
            {
                // Hasselblad's 3FR states the size its compressed raw data would take uncompressed, more than the file
                // holds, and a decoder finds the end of the data itself.
                Warn(ifd, "running");
            }
            else if (
                offset < (ulong)source.Length
                && (
                    IsUnpackedRw2(ifd, count)
                    || (!isStream && !isTiled && compression == 1 && IsUnsubsampledToTheEnd(ifd, offset, count))
                )
            )
            {
                // The stated size is wrong, so everything to the file's end counts as the picture.
                Warn(ifd, "running");
                _ranges.Add(((long)offset, source.Length));
            }
            else
            {
                throw new MalformedFileException(
                    $"The image data that the IFD at {ifd.Offset} names runs past the end of the {source.Length}-byte file, where the metadata would be appended, so the file is not rewritten: the metadata would be read as pixels."
                );
            }
        }
    }

    // Whether an RW2 states two bytes for each photosite of its sensor, as the Lumix FX150, FZ28 and LX3 do for packed
    // samples that take less. Where StripOffsets alone names the raw data, as in the Lumix L10, decoders tell packed from
    // unpacked samples by the file's length, which the appended metadata changes.
    private bool IsUnpackedRw2(TiffIfd ifd, ulong count) =>
        reader.Magic == Rw2Magic
        && ifd.Find(RawDataOffset) is { ValueOrOffset: > 0 }
        && First(ifd, SensorWidth) is { } width
        && First(ifd, SensorHeight) is { } height
        && count == (UInt128)width * height * 2;

    // Whether a strip of subsampled YCbCr that ends the file states the size it would take without subsampling, as the
    // preview in the DNGs of Samsung's Galaxy S9 and S10 does. Its samples have 8 bits, whatever BitsPerSample says: the
    // S9 and the S10 state 12, which a whole pixel takes, and the S9+ states 4, 2 and 0.
    private bool IsUnsubsampledToTheEnd(TiffIfd ifd, ulong offset, ulong count)
    {
        if (
            First(ifd, ExifTags.PhotometricInterpretation) != YCbCr
            || First(ifd, ExifTags.SamplesPerPixel) != 3
            || First(ifd, ExifTags.PlanarConfiguration) == 2
        )
        {
            return false;
        }

        UInt128 width = First(ifd, ExifTags.ImageWidth) ?? 0;
        UInt128 rows = Math.Min(First(ifd, ExifTags.ImageLength) ?? 0, First(ifd, ExifTags.RowsPerStrip) ?? ulong.MaxValue);
        (ulong across, ulong down) = Subsampling(ifd);
        UInt128 size = (width + across - 1) / across * ((rows + down - 1) / down) * ((across * down) + 2);
        return count == width * rows * 3 && offset + size == (ulong)source.Length;
    }

    private void Warn(TiffIfd ifd, string how) =>
        warnings.Add(
            new MetadataWarning(
                MetadataWarningKind.Exif,
                ifd.Offset,
                nameof(MalformedFileException),
                $"The IFD at {ifd.Offset} states a size for its image data {how} past the end of the {source.Length}-byte file, where the metadata is appended: a decoder may read it as pixels."
            )
        );

    private bool IsInside(ulong offset, ulong count) => (UInt128)offset + count <= (ulong)source.Length;

    // Whether a directory's picture is a camera's sensor data.
    private bool IsRaw(TiffIfd ifd) =>
        reader.Magic is not (42 or 43) || First(ifd, ExifTags.PhotometricInterpretation) is ColorFilterArray or LinearRaw;

    // Whether a directory's picture is a small copy beside the file's own: a reduced-resolution one, or a page of a CR2,
    // whose pictures but the raw one are previews.
    private bool IsPreview(TiffIfd ifd)
    {
        Span<byte> marker = stackalloc byte[2];
        return (First(ifd, ExifTags.NewSubfileType) & 1) == 1 || (source.ReadAt(8, marker) == 2 && marker.SequenceEqual("CR"u8));
    }

    // The bytes one strip or tile of the picture takes uncompressed, which the codec reads where the counts are missing or
    // wrong; 0 where it is not known.
    private ulong UncompressedSize(TiffIfd ifd, bool isTiled)
    {
        ulong width = First(ifd, isTiled ? ExifTags.TileWidth : ExifTags.ImageWidth) ?? 0;
        ulong length = First(ifd, ExifTags.ImageLength) ?? 0;
        ulong rows = isTiled
            ? First(ifd, ExifTags.TileLength) ?? 0
            : Math.Min(length, First(ifd, ExifTags.RowsPerStrip) ?? ulong.MaxValue);
        ulong bits = First(ifd, ExifTags.BitsPerSample) ?? 1;
        bool planar = First(ifd, ExifTags.PlanarConfiguration) == 2;
        ulong samples = planar ? 1 : First(ifd, ExifTags.SamplesPerPixel) ?? 1;
        if (First(ifd, ExifTags.PhotometricInterpretation) == YCbCr && !planar)
        {
            // Subsampled YCbCr is stored in units of across x down luma samples and two chroma samples.
            (ulong across, ulong down) = Subsampling(ifd);
            if (across * down > 1)
            {
                samples = (across * down) + 2;
                width = (width + across - 1) / across;
                rows = (rows + down - 1) / down;
            }
        }

        if (width > uint.MaxValue || rows > uint.MaxValue || bits > 64 || samples > ushort.MaxValue)
        {
            return 0;
        }

        UInt128 size = (((UInt128)width * bits * samples) + 7) / 8 * rows;
        return size > long.MaxValue ? 0 : (ulong)size;
    }

    // YCbCrSubSampling as the codec reads it, 2x2 where it is missing.
    private (ulong Across, ulong Down) Subsampling(TiffIfd ifd) =>
        ifd.Find(YCbCrSubSampling) is { Count: 2 } entry
        && Values(entry) is [(1 or 2 or 4) and var across, (1 or 2 or 4) and var down]
            ? (across, down)
            : (2, 2);

    private int Planes(TiffIfd ifd) =>
        First(ifd, ExifTags.PlanarConfiguration) == 2
            ? (int)Math.Min(First(ifd, ExifTags.SamplesPerPixel) ?? 1, ushort.MaxValue)
            : 1;

    private static TiffEntry? Last(TiffIfd ifd, ushort first, ushort second)
    {
        TiffEntry? found = null;
        foreach (var entry in ifd.Entries)
        {
            if (entry.Tag == first || entry.Tag == second)
            {
                found = entry;
            }
        }

        return found;
    }

    private ulong? First(TiffIfd ifd, ushort tag) =>
        ifd.Find(tag) is { Count: > 0 } entry && Values(entry, 1) is { } values ? values[0] : null;

    // An entry's integers, at most count of them; null for a value past the source's end. The read refuses the file where
    // the type is not an unsigned integer one: a decoder may still read it, and the picture's place would not be known.
    private ulong[]? Values(TiffEntry entry, int count = int.MaxValue)
    {
        if (!entry.IsInline && entry.ValueOrOffset + entry.StoredSize > (ulong)source.Length)
        {
            return null;
        }

        long read = (long)Math.Min(entry.Count, (ulong)count);
        _located += read * sizeof(ulong);
        if (_located > limits.MaxTotalBytes)
        {
            throw new ImageLimitExceededException(
                $"The TIFF's strips and tiles take more than {limits.MaxTotalBytes} bytes to locate, the MaxTotalBytes cap, at {entry.EntryOffset}."
            );
        }

        var values = new ulong[read];
        reader.ReadUInt64s(entry, values);
        return values;
    }
}
