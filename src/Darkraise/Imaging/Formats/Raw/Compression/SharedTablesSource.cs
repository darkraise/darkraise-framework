using System.Buffers.Binary;
using Darkraise.IO;

namespace Darkraise.Imaging.Formats.Raw.Compression;

/// <summary>A JPEG segment with the tables its file states once for all of them put in front of its own markers.</summary>
internal sealed class SharedTablesSource : IByteSource
{
    private const int MarkerBytes = 2;
    private const byte Soi = 0xD8;
    private const byte Eoi = 0xD9;
    private const byte StartOfScan = 0xDA;
    private const byte QuantizationTables = 0xDB;
    private const byte HuffmanTables = 0xC4;

    private readonly byte[] _start;
    private readonly IByteSource _segment;

    /// <param name="start">What <see cref="Start"/> gave.</param>
    /// <param name="segment">The segment, from its SOI marker on; not disposed with this one.</param>
    public SharedTablesSource(byte[] start, IByteSource segment)
    {
        Span<byte> marker = stackalloc byte[MarkerBytes];
        if (segment.ReadAt(0, marker) < marker.Length || marker is not [0xFF, Soi])
            throw new MalformedFileException("A JPEG segment of the raw picture does not start with an SOI marker.");
        _start = start;
        _segment = segment;
    }

    public long Length => _start.Length + _segment.Length - MarkerBytes;

    /// <summary>
    /// An SOI marker and the quantization and Huffman tables of a tables-only stream, or null when the stream does not start as
    /// JPEG or ends inside a segment. Its other segments count for nothing, since a segment's own SOI marker takes back what
    /// they set.
    /// </summary>
    /// <param name="tables">The stream.</param>
    /// <param name="most">The bytes the result may take.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    /// <exception cref="ImageLimitExceededException">The tables take more than <paramref name="most"/>.</exception>
    public static byte[]? Start(ReadOnlySpan<byte> tables, long most, CancellationToken cancellationToken)
    {
        if (CopyTables(tables, [], cancellationToken) is not { } length)
            return null;
        if (length > most)
        {
            throw new ImageLimitExceededException(
                $"The raw picture's shared JPEG tables take {length} bytes; the limit leaves {most}."
            );
        }

        byte[] start = AllocationHook.Allocate<byte>(length);
        CopyTables(tables, start, cancellationToken);
        return start;
    }

    public int ReadAt(long offset, Span<byte> destination)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(offset);
        int copied = 0;
        if (offset < _start.Length)
        {
            ReadOnlySpan<byte> start = _start.AsSpan((int)offset);
            copied = Math.Min(start.Length, destination.Length);
            start[..copied].CopyTo(destination);
        }

        return copied == destination.Length
            ? copied
            : copied + _segment.ReadAt(offset + copied - _start.Length + MarkerBytes, destination[copied..]);
    }

    public void Dispose() { }

    // The length of the start, which is written only when there is a place for it.
    private static int? CopyTables(ReadOnlySpan<byte> tables, Span<byte> start, CancellationToken cancellationToken)
    {
        if (tables is not [0xFF, Soi, ..])
            return null;

        int copied = MarkerBytes;
        if (!start.IsEmpty)
            tables[..MarkerBytes].CopyTo(start);
        ReadOnlySpan<byte> rest = tables[MarkerBytes..];
        while (rest is [0xFF, var code, ..] && code is not (Eoi or StartOfScan))
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (code == 0xFF)
            {
                rest = rest[1..];
                continue;
            }

            int length = rest.Length < 4 ? 0 : BinaryPrimitives.ReadUInt16BigEndian(rest[MarkerBytes..]);
            if (length < 2 || length > rest.Length - MarkerBytes)
                return null;

            ReadOnlySpan<byte> segment = rest[..(MarkerBytes + length)];
            if (code is QuantizationTables or HuffmanTables)
            {
                if (!start.IsEmpty)
                    segment.CopyTo(start[copied..]);
                copied += segment.Length;
            }

            rest = rest[segment.Length..];
        }

        return copied;
    }
}
