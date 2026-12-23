using Darkraise.IO;

namespace Darkraise.Imaging.Formats.Raw.Cameras;

/// <summary>How uncompressed samples of one size lie in a file.</summary>
/// <param name="Offset">The first byte of the first row.</param>
/// <param name="RowBytes">The bytes from one stored row to the next, padding included.</param>
/// <param name="BitsPerSample">The bits of a sample, 8-16.</param>
/// <param name="UnitBytes">
/// 1-8: the file holds the bit stream in little-endian units of so many bytes, the highest bit of a unit first. They count from
/// <paramref name="Offset"/>, and for the odd rows from <see cref="OddRowsOffset"/> when it is set; a row may start inside a
/// unit, unless <see cref="UnitsStartAtRow"/>.
/// </param>
internal sealed record PackedLayout(long Offset, long RowBytes, int BitsPerSample, int UnitBytes)
{
    /// <summary>
    /// Whether every row starts a new unit, so that a row's padding need not be whole units. Nikon's rows padded to 16 bytes
    /// need it: 14 bits in units of 7 bytes with a <see cref="ColumnSwap"/> of 3, 12 bits in units of 3 with one of 1.
    /// </summary>
    public bool UnitsStartAtRow { get; init; }

    /// <summary>Whether a sample is the low <see cref="BitsPerSample"/> bits of a 16-bit word; then no other bit is packed.</summary>
    public bool IsWords { get; init; }

    /// <summary>The byte order of the words; only with <see cref="IsWords"/>.</summary>
    public bool BigEndianWords { get; init; }

    /// <summary>The bits a word is shifted right by; only with <see cref="IsWords"/>.</summary>
    public int WordShift { get; init; }

    /// <summary>Whether every tenth sample is followed by a byte that holds none.</summary>
    public bool ByteAfterTenSamples { get; init; }

    /// <summary>0-3: the sample stored at column c belongs at column c XOR this.</summary>
    public int ColumnSwap { get; init; }

    /// <summary>
    /// Null when the rows are stored top to bottom. Otherwise the even rows follow each other from <see cref="Offset"/> on, and
    /// the odd ones from here.
    /// </summary>
    public long? OddRowsOffset { get; init; }
}

/// <summary>Uncompressed samples: whole words, or bits packed without gaps.</summary>
internal static class PackedSamples
{
    /// <summary>
    /// Fills every row of <paramref name="frame"/>, each on one of the context's workers. A file that ends inside a row leaves
    /// that row's rest and every row stored after it 0, as cameras' short files need, when at least half of the rows are there.
    /// </summary>
    /// <exception cref="MalformedFileException">Fewer rows are there, or a row's samples need more than its bytes.</exception>
    public static void Decode(IByteSource source, PackedLayout layout, RawFrame frame, RawDecodeContext context) =>
        throw new NotImplementedException();
}
