using System.IO.Compression;
using System.Runtime.InteropServices;

namespace Darkraise.Win32UI.Automation.Screen;

internal static class ImageEncoder
{
    public static byte[] EncodePng(ImageData image)
    {
        if (image.Width == 0 || image.Height == 0)
            return [];

        using var ms = new MemoryStream();
        WritePng(ms, image);
        return ms.ToArray();
    }

    private static void WritePng(Stream stream, ImageData image)
    {
        var w = image.Width;
        var h = image.Height;

        // PNG signature
        stream.Write([0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]);

        // IHDR chunk
        WriteChunk(
            stream,
            "IHDR"u8,
            writer =>
            {
                WriteBigEndian(writer, w);
                WriteBigEndian(writer, h);
                writer.WriteByte(8); // bit depth
                writer.WriteByte(6); // color type: RGBA
                writer.WriteByte(0); // compression
                writer.WriteByte(0); // filter
                writer.WriteByte(0); // interlace
            }
        );

        // IDAT chunk — raw pixel data compressed with zlib
        WriteChunk(
            stream,
            "IDAT"u8,
            writer =>
            {
                // zlib header
                writer.WriteByte(0x78);
                writer.WriteByte(0x01);

                using var deflate = new DeflateStream(writer, CompressionLevel.Fastest, leaveOpen: true);
                var row = new byte[1 + w * 4]; // filter byte + RGBA
                for (int y = 0; y < h; y++)
                {
                    row[0] = 0; // filter: none
                    for (int x = 0; x < w; x++)
                    {
                        var pixel = image[x, y]; // 0xAARRGGBB
                        var offset = 1 + x * 4;
                        row[offset + 0] = (byte)((pixel >> 16) & 0xFF); // R
                        row[offset + 1] = (byte)((pixel >> 8) & 0xFF); // G
                        row[offset + 2] = (byte)(pixel & 0xFF); // B
                        row[offset + 3] = (byte)((pixel >> 24) & 0xFF); // A
                    }

                    deflate.Write(row, 0, row.Length);
                }
            }
        );

        // IEND chunk
        WriteChunk(stream, "IEND"u8, _ => { });
    }

    private static void WriteChunk(Stream stream, ReadOnlySpan<byte> type, Action<Stream> writeData)
    {
        using var dataMs = new MemoryStream();
        dataMs.Write(type);
        writeData(dataMs);

        var data = dataMs.ToArray();
        var length = data.Length - 4; // exclude type bytes from length

        WriteBigEndian(stream, length);
        stream.Write(data);

        var crc = Crc32(data);
        WriteBigEndian(stream, (int)crc);
    }

    private static void WriteBigEndian(Stream stream, int value)
    {
        stream.WriteByte((byte)((value >> 24) & 0xFF));
        stream.WriteByte((byte)((value >> 16) & 0xFF));
        stream.WriteByte((byte)((value >> 8) & 0xFF));
        stream.WriteByte((byte)(value & 0xFF));
    }

    private static uint Crc32(ReadOnlySpan<byte> data)
    {
        uint crc = 0xFFFFFFFF;
        foreach (var b in data)
        {
            crc ^= b;
            for (int i = 0; i < 8; i++)
                crc = (crc >> 1) ^ (0xEDB88320 & ~((crc & 1) - 1));
        }
        return crc ^ 0xFFFFFFFF;
    }
}
