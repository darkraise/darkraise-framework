using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Formats.Raw.Compression;

namespace Darkraise.Imaging.Formats.Raw.Dng;

/// <summary>Reads how the strips or tiles of the raw picture are stored.</summary>
internal static class DngLayout
{
    // The offset and the size of one strip or tile.
    private const int BytesPerSegment = 2 * sizeof(long);

    // Every byte of a tile's rows is read, however little of the tile lies in the picture, so a small picture may not have
    // tiles of any size. Those of 65,536 are the first past the largest JPEG frame.
    private const int LargestPaddedSide = 65_536;

    // A codec decodes a whole tile too, in time that no memory limit bounds. Tiles no larger than the picture hold less than
    // four times its pixels, and a tile of 1024x1024 may hold a picture of any size below its own.
    private const int TilePixelsPerPixel = 4;
    private const int LeastTilePixels = 1024 * 1024;

    private const uint Version11 = 0x0101_0000;

    /// <summary>What a layout keeps of the memory limit while the samples are decoded.</summary>
    public static long HeldBytes(RawSegmentLayout layout) =>
        layout.Offsets.LongLength * BytesPerSegment + (layout.JpegTables?.Length ?? 0);

    /// <summary>Whether the segments lie inside the file is not checked.</summary>
    /// <exception cref="ImageLimitExceededException">
    /// The tiles are too large, or the frame, the lists of its segments and its JPEG tables together pass the memory limit.
    /// </exception>
    public static RawSegmentLayout Read(DngDirectory raw, in DngPicture picture, uint version, DecodeLimits limits)
    {
        bool tiled = raw.Has(DngTags.TileWidth) || raw.Has(DngTags.TileLength);
        (int width, int height) = tiled ? TileSize(raw, picture) : (picture.Width, StripRows(raw, picture.Height));
        long needed = Segments(picture.Width, width) * Segments(picture.Height, height);
        Int128 pixels = (Int128)needed * width * height;
        Int128 mostPixels = Int128.Max(LeastTilePixels, (Int128)TilePixelsPerPixel * picture.Width * picture.Height);
        if (pixels > mostPixels)
        {
            throw new ImageLimitExceededException(
                $"The {needed} tiles of {width}x{height} hold {pixels} pixels; those of a raw picture of {picture.Width}x{picture.Height} may hold {mostPixels}."
            );
        }

        int compression = (int)Math.Clamp(raw.Integer(DngTags.Compression) ?? 1, 0, int.MaxValue);
        Int128 tables = compression is 7 or 34892 ? raw.StoredBytes(DngTags.JpegTables) : 0;
        if (picture.FrameBytes + (Int128)needed * BytesPerSegment + tables > limits.MaxDecompressedBytes)
        {
            throw new ImageLimitExceededException(
                $"The raw picture takes {picture.FrameBytes} bytes, its {needed} strips or tiles {BytesPerSegment} each to locate and its shared JPEG tables {tables}; the most a decode may hold is {limits.MaxDecompressedBytes}."
            );
        }

        (int blockRows, int blockColumns) = BlockSize(raw, width, height);
        return new RawSegmentLayout
        {
            Compression = compression,
            Predictor = compression is 8 or 32946 ? Predictor(raw) : 1,
            BitsPerSample = picture.Bits,
            IntegersAsFloats = !picture.IsFloat && picture.FrameIsFloat,
            LittleEndian = raw.LittleEndian,
            SegmentWidth = width,
            SegmentHeight = height,
            Offsets = Values(raw, tiled ? DngTags.TileOffsets : DngTags.StripOffsets, needed),
            ByteCounts = Values(raw, tiled ? DngTags.TileByteCounts : DngTags.StripByteCounts, needed),
            RowInterleave = Interleave(raw, DngTags.RowInterleaveFactor, picture.Height),
            ColumnInterleave = Interleave(raw, DngTags.ColumnInterleaveFactor, picture.Width),
            BlockRows = blockRows,
            BlockColumns = blockColumns,
            JpegTables = tables > 0 ? raw.Bytes(DngTags.JpegTables) : null,
            Category16HasBits = version < Version11,
        };
    }

    private static long Segments(int size, int segment) => ((long)size + segment - 1) / segment;

    // A tile may be larger than the whole picture, so the limits of the picture's size are not its own; what its rows take is
    // checked with the memory.
    private static (int Width, int Height) TileSize(DngDirectory raw, in DngPicture picture)
    {
        long width = raw.Integer(DngTags.TileWidth) ?? 0;
        long height = raw.Integer(DngTags.TileLength) ?? 0;
        if (width < 1 || height < 1)
            throw new MalformedFileException($"The tiles are {width}x{height} pixels.");
        if (width > LargestSide(picture.Width) || height > LargestSide(picture.Height))
        {
            throw new ImageLimitExceededException(
                $"The tiles are {width}x{height} pixels, too large for a picture of {picture.Width}x{picture.Height}."
            );
        }

        return ((int)width, (int)height);
    }

    // The sides of a tile are multiples of 16.
    private static long LargestSide(int picture) => Math.Clamp(picture + 15L, LargestPaddedSide, int.MaxValue);

    private static int StripRows(DngDirectory raw, int height)
    {
        long rows = raw.Integer(DngTags.RowsPerStrip) ?? height;
        return rows < 1 ? throw new MalformedFileException($"RowsPerStrip is {rows}.") : (int)Math.Min(rows, height);
    }

    private static long[] Values(DngDirectory raw, ushort tag, long needed)
    {
        long[] values = raw.Integers(tag, needed);
        return values.Length == needed
            ? values
            : throw new MalformedFileException($"The raw picture needs {needed} strips or tiles; tag {tag} has {values.Length}.");
    }

    private static int Predictor(DngDirectory raw)
    {
        long predictor = raw.Integer(DngTags.Predictor) ?? 1;
        return predictor is 1 or 2 or 3 or (>= 34892 and <= 34895)
            ? (int)predictor
            : throw new UnsupportedFormatException($"Predictor {predictor} is not supported.");
    }

    // More fields than rows leave the rows in their order, as many fields as rows do.
    private static int Interleave(DngDirectory raw, ushort tag, int size)
    {
        long factor = raw.Integer(tag) ?? 1;
        return factor < 1
            ? throw new MalformedFileException($"The interleave factor in tag {tag} is {factor}.")
            : (int)Math.Min(factor, size);
    }

    private static (int Rows, int Columns) BlockSize(DngDirectory raw, int width, int height)
    {
        long[] size = raw.Integers(DngTags.SubTileBlockSize, 2);
        if (size.Length == 0)
            return (1, 1);
        if (size.Length < 2 || size[0] < 1 || size[0] > height || size[1] < 1 || size[1] > width)
        {
            throw new MalformedFileException(
                $"SubTileBlockSize is {string.Join("x", size)} rows and columns in segments of {width}x{height} pixels."
            );
        }

        return ((int)size[0], (int)size[1]);
    }
}
