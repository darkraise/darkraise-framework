using System.IO.Compression;
using System.Runtime.InteropServices;

namespace Darkraise.Pdf.Filters;

/// <summary>Deflated data. The checksum at its end is not looked at, since damaged files have wrong ones.</summary>
internal static class FlateFilter
{
    private const int Block = 16_384;

    /// <summary>Whether the data ended as it should.</summary>
    internal static bool Decode(ReadOnlyMemory<byte> data, FilterOutput output)
    {
        ReadOnlySpan<byte> start = data.Span;
        // The two bytes before the data: method 8, and together a multiple of 31. Some files have a line break first.
        while (start.Length > 2 && start[0] is (byte)'\r' or (byte)'\n')
            start = start[1..];
        bool hasHeader = start.Length >= 2 && (start[0] & 15) == 8 && ((start[0] << 8) | start[1]) % 31 == 0;
        data = data[(data.Length - start.Length + (hasHeader ? 2 : 0))..];
        if (Inflate(data, output, 0, Block))
            return true;
        // The bytes before the damage are lost with the block they are in, so they are read again one by one, all but the last.
        Inflate(data, output, output.Length, 1);
        return false;
    }

    // Passes over the bytes that are there already.
    private static bool Inflate(ReadOnlyMemory<byte> data, FilterOutput output, int skipped, int block)
    {
        using Stream packed = MemoryMarshal.TryGetArray(data, out ArraySegment<byte> array)
            ? new MemoryStream(array.Array!, array.Offset, array.Count, writable: false)
            : new MemoryStream(data.ToArray(), writable: false);
        using var inflater = new DeflateStream(packed, CompressionMode.Decompress);
        try
        {
            byte[] passed = new byte[Math.Min(skipped, Block)];
            while (skipped > 0)
            {
                int read = inflater.Read(passed, 0, Math.Min(skipped, passed.Length));
                if (read == 0)
                    return false;
                skipped -= read;
            }

            for (int most = block == 1 ? Block : int.MaxValue; most > 0; most--)
            {
                int read = inflater.Read(output.GetSpan(block));
                if (read == 0)
                    return true;
                output.Advance(read);
            }

            return true;
        }
        catch (InvalidDataException)
        {
            return false;
        }
    }
}
