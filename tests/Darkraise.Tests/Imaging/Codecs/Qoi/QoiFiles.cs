using System.Buffers.Binary;
using System.Text;

namespace Darkraise.Imaging.Tests.Codecs.Qoi;

// Builds QOI files byte by byte: the 14-byte header, then the chunks as given, with or without the end marker.
internal static class QoiFiles
{
    internal const int HeaderBytes = 14;

    internal static readonly byte[] End = [0, 0, 0, 0, 0, 0, 0, 1];

    internal static byte[] Header(uint width, uint height, int channels = 4, int colourspace = 0, string magic = "qoif")
    {
        var header = new byte[HeaderBytes];
        Encoding.ASCII.GetBytes(magic, header);
        BinaryPrimitives.WriteUInt32BigEndian(header.AsSpan(4), width);
        BinaryPrimitives.WriteUInt32BigEndian(header.AsSpan(8), height);
        header[12] = (byte)channels;
        header[13] = (byte)colourspace;
        return header;
    }

    // A file that ends with the end marker.
    internal static byte[] File(int width, int height, int channels, params byte[] chunks) =>
        [.. Open(width, height, channels, chunks), .. End];

    // A file that ends with its last chunk byte.
    internal static byte[] Open(int width, int height, int channels, params byte[] chunks) =>
        [.. Header((uint)width, (uint)height, channels), .. chunks];

    internal static byte[] Rgb(int red, int green, int blue) => [0xFE, (byte)red, (byte)green, (byte)blue];

    internal static byte[] Rgba(int red, int green, int blue, int alpha) =>
        [0xFF, (byte)red, (byte)green, (byte)blue, (byte)alpha];

    // A run of 1 to 62 copies of the pixel before it.
    internal static byte[] Run(int count) => [(byte)(0xC0 | (count - 1))];
}
