namespace Darkraise.Imaging.Formats.Raw.Compression;

/// <summary>How the strips or tiles of a raw picture are stored, in the TIFF tags' own numbers.</summary>
/// <remarks>The reader has checked that every value is one the enclosing comment allows, and nothing about the data.</remarks>
internal sealed record RawSegmentLayout
{
    /// <summary>
    /// TIFF tag 259: 1, 7, 8, 9, 32946, 34892 or 52546. Any other fails with <see cref="UnsupportedFormatException"/>.
    /// 9 is GoPro's VC-5: integers in one segment that is the whole picture.
    /// </summary>
    public required int Compression { get; init; }

    /// <summary>TIFF tag 317: 1, 2, 3, 34892, 34893, 34894 or 34895; 1 when the compression has none.</summary>
    public int Predictor { get; init; } = 1;

    /// <summary>The stored depth: 8-32 for integers, 16, 24 or 32 for floats.</summary>
    public required int BitsPerSample { get; init; }

    /// <summary>
    /// Whether the samples are integers although the frame holds floats, which keep 24 bits of each. It is the form for depths
    /// over 16, and only for them: the white level of such a file may be far below the depth's largest number, and the picture
    /// then lies in the bits that a frame of 16-bit integers would drop. Such a depth needs compression 1, 8 or 32946.
    /// </summary>
    public required bool IntegersAsFloats { get; init; }

    /// <summary>
    /// The file's byte order, for uncompressed and Deflate samples of 16 and 32 bits and 24-bit floats; integers of every other
    /// depth, 24 bits included, are packed most significant bit first, each row padded to a byte.
    /// </summary>
    public required bool LittleEndian { get; init; }

    /// <summary>The width of a tile, or of the picture for strips. A tile's part outside the picture is dropped.</summary>
    public required int SegmentWidth { get; init; }

    /// <summary>The height of a tile, or the rows per strip. The last strip holds only the rows left.</summary>
    public required int SegmentHeight { get; init; }

    /// <summary>The first byte of each segment, row by row of segments. As many as the picture needs.</summary>
    public required long[] Offsets { get; init; }

    /// <summary>The bytes of each segment.</summary>
    public required long[] ByteCounts { get; init; }

    /// <summary>
    /// DNG tag 50975: the picture that was cut into segments held every n-th row first, then the rows after those, and so on;
    /// 1 for none. The regrouping spans the whole picture, not one segment: row y of the picture is stored in row y / n of
    /// field y mod n, and field f has (height - f + n - 1) / n rows.
    /// </summary>
    public int RowInterleave { get; init; } = 1;

    /// <summary>DNG tag 52547: the same for the picture's columns; 1 for none.</summary>
    public int ColumnInterleave { get; init; } = 1;

    /// <summary>DNG tag 50974: the rows of the blocks an uncompressed tile is cut into; 1 for none.</summary>
    public int BlockRows { get; init; } = 1;

    /// <summary>DNG tag 50974: the columns of the blocks an uncompressed tile is cut into; 1 for none.</summary>
    public int BlockColumns { get; init; } = 1;

    /// <summary>
    /// TIFF tag 347: a JPEG stream of the tables that the DCT JPEG segments leave out; null or empty for none. Lossless JPEG
    /// segments always hold their own.
    /// </summary>
    public byte[]? JpegTables { get; init; }

    /// <summary>
    /// Whether lossless JPEG difference category 16 carries 16 more bits, as DNG files before version 1.1 wrote it.
    /// </summary>
    public bool Category16HasBits { get; init; }
}
