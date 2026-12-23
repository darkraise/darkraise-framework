using Darkraise.IO;

namespace Darkraise.Imaging.Formats.Raw.Cameras;

/// <summary>How the bits of a maker's stream follow each other.</summary>
internal enum RawBitOrder
{
    /// <summary>Byte after byte, the highest bit of each first.</summary>
    Bytes,

    /// <summary>Little-endian 32-bit words counted from the start of the range, the highest bit of each first.</summary>
    LittleEndianWords,

    /// <summary>Big-endian 32-bit words, likewise. The bits come as in <see cref="Bytes"/>; whole words are taken.</summary>
    BigEndianWords,
}

/// <summary>
/// Reads bits from one range of a file through a window of <see cref="WindowBytes"/>. For one thread; the caller disposes it.
/// </summary>
/// <remarks>
/// Past the range it reads zeros, for makers' streams end up to <see cref="Overrun"/> bytes short of what their decoders
/// ask for; past those it throws <see cref="MalformedFileException"/>.
/// </remarks>
internal sealed class RawBitReader : IDisposable
{
    /// <summary>The most bytes of the file held at once.</summary>
    public const int WindowBytes = 64 * 1024;

    /// <summary>The zero bytes given past the range.</summary>
    public const int Overrun = 16;

    /// <param name="source">The file.</param>
    /// <param name="offset">The first byte.</param>
    /// <param name="length">The bytes of the range; it is cut to the file.</param>
    /// <param name="order">How the bits follow each other.</param>
    /// <param name="skipZeroAfterFF">
    /// Whether a zero byte after 0xFF is no data, as in a JPEG stream; only with <see cref="RawBitOrder.Bytes"/>.
    /// </param>
    /// <param name="context">The decode; the token is checked at each new window.</param>
    /// <exception cref="MalformedFileException">The range starts outside the file.</exception>
    public RawBitReader(
        IByteSource source,
        long offset,
        long length,
        RawBitOrder order,
        bool skipZeroAfterFF,
        RawDecodeContext context
    ) => throw new NotImplementedException();

    /// <summary>
    /// The offset in the file of the byte that holds the next bit; with words, the end of the last word taken. A word is
    /// taken only when a read asks for more bits than are left.
    /// </summary>
    public long Position => throw new NotImplementedException();

    /// <summary>The next <paramref name="count"/> bits, 0-25, the first one highest.</summary>
    public uint Bits(int count) => throw new NotImplementedException();

    /// <summary>The value of the next code of <paramref name="table"/>.</summary>
    public int Symbol(RawHuffmanTable table) => throw new NotImplementedException();

    /// <summary>
    /// The next <paramref name="count"/> bits, 0-16, as JPEG codes a difference: a first bit of 0 means a negative number.
    /// </summary>
    public int Difference(int count) => throw new NotImplementedException();

    /// <summary>
    /// Drops the bits left in the current byte, or in the word taken last, then <paramref name="bytes"/> bytes of the file.
    /// </summary>
    public void AlignAndSkip(int bytes) => throw new NotImplementedException();

    /// <summary>
    /// Drops every bit held and goes on at <paramref name="offset"/> in the file, for streams with a table of their rows. Words
    /// count from there.
    /// </summary>
    /// <exception cref="MalformedFileException">The offset is outside the range.</exception>
    public void Seek(long offset) => throw new NotImplementedException();

    public void Dispose() => throw new NotImplementedException();
}
