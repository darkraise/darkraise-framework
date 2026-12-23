namespace Darkraise.Imaging.Formats.Raw.Cameras;

/// <summary>A Huffman table of values 0-255 in dcraw's form. Immutable; safe to read from several threads.</summary>
internal sealed class RawHuffmanTable
{
    /// <summary>The most bits of a code.</summary>
    public const int MaxBits = 16;

    private RawHuffmanTable() { }

    /// <summary>
    /// Reads sixteen counts, of the codes of 1-16 bits, then the codes' values in the order of the codes. dcraw's tables hold
    /// zeros after their values; bytes past the last value are not read.
    /// </summary>
    /// <exception cref="MalformedFileException">
    /// The counts name more codes than their lengths allow, no code, or more values than <paramref name="counted"/> holds.
    /// </exception>
    public static RawHuffmanTable Create(ReadOnlySpan<byte> counted) => throw new NotImplementedException();

    /// <summary>Reads pairs of a length, 1-16, and a value, in the order of the codes, as Samsung and Pentax store them.</summary>
    /// <exception cref="MalformedFileException">As <see cref="Create"/>.</exception>
    public static RawHuffmanTable FromLengths(ReadOnlySpan<byte> lengths, ReadOnlySpan<byte> values) =>
        throw new NotImplementedException();
}
