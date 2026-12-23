using Darkraise.Imaging.Color;

namespace Darkraise.Imaging.Formats.Raw.Dng;

/// <summary>Finds the rendered previews in the directories of a DNG.</summary>
internal static class DngPreviews
{
    private const long Preview = 1;
    private const long AlternativePreview = 0x10001;
    private const long BlackIsZero = 1;
    private const long Rgb = 2;
    private const long YCbCr = 6;

    // JPEG's longest side; it also keeps the bytes of a picture far from the range of a long.
    private const long LongestSide = 65535;

    public static IReadOnlyList<RawPreview> Read(DngFile file, long fileLength)
    {
        var previews = new List<RawPreview>();
        foreach (DngDirectory directory in file.Directories)
        {
            try
            {
                if (Read(directory, file, fileLength) is { } preview)
                    previews.Add(preview);
            }
            catch (FileFormatException)
            {
                // A damaged preview is left out; the others are still good.
            }
        }

        return previews;
    }

    private static RawPreview? Read(DngDirectory directory, DngFile file, long fileLength)
    {
        if (directory.Integer(DngTags.NewSubFileType) is not (Preview or AlternativePreview))
            return null;

        long width = directory.Integer(DngTags.ImageWidth) ?? 0;
        long height = directory.Integer(DngTags.ImageLength) ?? 0;
        if (width is < 0 or > LongestSide || height is < 0 or > LongestSide || Kind(directory) is not { } kind)
            return null;

        (long Offset, long Length)? data =
            kind == RawPreviewKind.Rgb8 ? Rows(directory, width, height) : Stream(directory, width, height);
        return data is var (offset, length) && offset > 0 && length > 0 && offset <= fileLength - length
            ? new RawPreview(kind, offset, length, (int)width, (int)height, file.Orientation, Profile(directory))
            : null;
    }

    // The specification's names for a preview's colours. 0 is unknown, 1 grey of gamma 2.2 and 2 sRGB; without the tag a grey
    // one is 1 and a colour one 2.
    private static ColorProfile? Profile(DngDirectory directory) =>
        directory.Integer(DngTags.PreviewColorSpace) switch
        {
            3 => ColorProfile.AdobeRgbCompatible,
            4 => new ColorProfile(
                new ColorProfileId("ProPhoto RGB"),
                "ProPhoto RGB",
                ColorSpaceClass.Rgb,
                Matrix3.ProPhotoToXyz,
                ReadOnlyMemory<byte>.Empty,
                ToneCurveSet.Uniform(new GammaToneCurve(1.8f))
            ),
            _ => null,
        };

    // What the specification stores each way. Compression 7 is lossless but for 8-bit grey and YCbCr, and a stream whose
    // tables are in a tag of their own is not complete.
    private static RawPreviewKind? Kind(DngDirectory directory)
    {
        long photometric = directory.Integer(DngTags.Photometric) ?? 0;
        long[] bits = directory.Integers(DngTags.BitsPerSample, 4);
        if (photometric is not (BlackIsZero or Rgb or YCbCr))
            return null;

        bool eight = bits.Length > 0 && !bits.AsSpan().ContainsAnyExcept(8);
        return (directory.Integer(DngTags.Compression) ?? 1) switch
        {
            1 when eight && photometric == Rgb && IsInterleavedRgb(directory) => RawPreviewKind.Rgb8,
            7 when eight && photometric != Rgb && !directory.Has(DngTags.JpegTables) => RawPreviewKind.Jpeg,
            34892 when eight && !directory.Has(DngTags.JpegTables) => RawPreviewKind.Jpeg,
            52546 => RawPreviewKind.JpegXl,
            _ => null,
        };
    }

    private static bool IsInterleavedRgb(DngDirectory directory) =>
        directory.Integer(DngTags.SamplesPerPixel) == 3
        && (directory.Integer(DngTags.PlanarConfiguration) ?? 1) == 1
        && !directory.Has(DngTags.TileWidth);

    // The one strip or tile that holds the whole picture.
    private static (long Offset, long Length)? Stream(DngDirectory directory, long width, long height)
    {
        bool tiled = directory.Has(DngTags.TileWidth);
        ushort offsets = tiled ? DngTags.TileOffsets : DngTags.StripOffsets;
        ushort counts = tiled ? DngTags.TileByteCounts : DngTags.StripByteCounts;
        bool whole = tiled
            ? directory.Integer(DngTags.TileWidth) >= width && directory.Integer(DngTags.TileLength) >= height
            : (directory.Integer(DngTags.RowsPerStrip) ?? height) >= height;
        return whole && directory.Integer(offsets) is { } offset && directory.Integer(counts) is { } length
            ? (offset, length)
            : null;
    }

    private static (long Offset, long Length)? Rows(DngDirectory directory, long width, long height)
    {
        long rowsPerStrip = Math.Min(directory.Integer(DngTags.RowsPerStrip) ?? height, height);
        if (rowsPerStrip < 1 || width < 1)
            return null;

        long strips = (height + rowsPerStrip - 1) / rowsPerStrip;
        long[] offsets = directory.Integers(DngTags.StripOffsets, strips);
        long[] counts = directory.Integers(DngTags.StripByteCounts, strips);
        if (offsets.Length != strips || counts.Length != strips)
            return null;

        long rowBytes = 3L * width;
        for (int strip = 0; strip < strips; strip++)
        {
            long before = strip * rowsPerStrip;
            long bytes = Math.Min(rowsPerStrip, height - before) * rowBytes;
            if (counts[strip] < bytes || offsets[strip] - offsets[0] != before * rowBytes)
                return null;
        }

        return (offsets[0], height * rowBytes);
    }
}
