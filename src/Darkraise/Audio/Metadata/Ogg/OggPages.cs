using System.Buffers.Binary;
using Darkraise.IO;

namespace Darkraise.Audio.Metadata.Ogg;

// Reads and checks single pages of an Ogg file.
internal static class OggPages
{
    public const int MaxPageBytes = 27 + 255 + (255 * 255);
    private const uint Capture = 0x5367674F; // "OggS"

    private static readonly uint[] CrcTable = BuildCrcTable();

    // The page at offset into buffer, with its length; 0 when no whole page fits before the end; -1 when the bytes there
    // are not a page with a valid CRC.
    public static int TryReadPage(IByteSource source, long offset, byte[] buffer)
    {
        Span<byte> header = buffer.AsSpan(0, 27);
        if (source.ReadAt(offset, header) < 27)
            return 0;
        if (BinaryPrimitives.ReadUInt32LittleEndian(header) != Capture || header[4] != 0)
            return -1;
        int segments = header[26];
        if (source.ReadAt(offset + 27, buffer.AsSpan(27, segments)) < segments)
            return 0;
        int body = 0;
        for (int i = 0; i < segments; i++)
            body += buffer[27 + i];
        int length = 27 + segments + body;
        if (source.ReadAt(offset + 27 + segments, buffer.AsSpan(27 + segments, body)) < body)
            return 0;
        uint stored = BinaryPrimitives.ReadUInt32LittleEndian(buffer.AsSpan(22));
        return Crc(buffer.AsSpan(0, length)) == stored ? length : -1;
    }

    public static long FindCapture(IByteSource source, long from, CancellationToken cancellationToken)
    {
        var chunk = new byte[65_536];
        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            int read = source.ReadAt(from, chunk);
            if (read < 4)
                return -1;
            int at = chunk.AsSpan(0, read).IndexOf("OggS"u8);
            if (at >= 0)
                return from + at;
            from += read - 3;
        }
    }

    // The CRC field itself counts as zero.
    public static uint Crc(ReadOnlySpan<byte> page)
    {
        uint crc = 0;
        for (int i = 0; i < page.Length; i++)
        {
            byte value = i is >= 22 and < 26 ? (byte)0 : page[i];
            crc = (crc << 8) ^ CrcTable[(crc >> 24) ^ value];
        }

        return crc;
    }

    private static uint[] BuildCrcTable()
    {
        var table = new uint[256];
        for (uint i = 0; i < 256; i++)
        {
            uint r = i << 24;
            for (int j = 0; j < 8; j++)
                r = (r & 0x80000000) != 0 ? (r << 1) ^ 0x04C11DB7 : r << 1;
            table[i] = r;
        }

        return table;
    }
}
