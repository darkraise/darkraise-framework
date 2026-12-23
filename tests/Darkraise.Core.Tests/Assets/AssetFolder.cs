using System.Buffers.Binary;
using System.Text;
using Darkraise.Assets;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Pixels;

namespace Darkraise.Tests.Assets;

/// <summary>A temporary folder of test assets, deleted on dispose.</summary>
internal sealed class AssetFolder : IDisposable
{
    public string Root { get; } = Directory.CreateTempSubdirectory("darkraise-assets-").FullName;

    public void Dispose() => Directory.Delete(Root, recursive: true);

    public AssetEntry WritePng(string name, int width, int height, Func<int, int, (byte R, byte G, byte B, byte A)> pixel) =>
        WriteImage(name, "png", width, height, pixel);

    public AssetEntry WriteImage(
        string name,
        string formatId,
        int width,
        int height,
        Func<int, int, (byte R, byte G, byte B, byte A)> pixel
    )
    {
        using var buffer = PixelBuffer.Allocate(width, height, PixelFormat.Rgba8);
        for (int y = 0; y < height; y++)
        {
            Span<byte> row = buffer.GetRow(0, y);
            for (int x = 0; x < width; x++)
                (row[x * 4], row[(x * 4) + 1], row[(x * 4) + 2], row[(x * 4) + 3]) = pixel(x, y);
        }

        using var stream = new MemoryStream();
        CodecRegistry.CreateDefault().Encode(formatId, [new EncodeFrame(buffer)], stream, new EncoderOptions());
        return Write(name, stream.ToArray(), AssetKind.Image);
    }

    public AssetEntry Write(string name, byte[] bytes, AssetKind kind)
    {
        string path = WriteFile(name, bytes);
        return new AssetEntry(path, name, kind, bytes.Length, File.GetLastWriteTimeUtc(path));
    }

    /// <summary>Writes a file below the root, creating its folders, and returns its full path.</summary>
    public string WriteFile(string relativePath, byte[] bytes)
    {
        string path = PathOf(relativePath);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, bytes);
        return path;
    }

    public string WriteFile(string relativePath, int length) => WriteFile(relativePath, new byte[length]);

    public string WriteText(string relativePath, string text) => WriteFile(relativePath, Encoding.UTF8.GetBytes(text));

    public string PathOf(string relativePath) => Path.GetFullPath(Path.Combine(Root, relativePath));

    /// <summary>An opaque image of one colour in the format <paramref name="formatId"/> names.</summary>
    public static byte[] EncodeImage(string formatId, int width, int height)
    {
        using var buffer = PixelBuffer.Allocate(width, height, PixelFormat.Rgba8);
        for (int y = 0; y < height; y++)
            buffer.GetRow(0, y).Fill(255);

        using var stream = new MemoryStream();
        CodecRegistry.CreateDefault().Encode(formatId, [new EncodeFrame(buffer)], stream, new EncoderOptions());
        return stream.ToArray();
    }

    /// <summary>A JBIG2 file of one page without a region, so of one colour.</summary>
    public static byte[] Jbig2(byte width, byte height, bool black) =>
        [
            // The signature, sequential organisation and no page count; then page information, segment 0 of page 1.
            .. (ReadOnlySpan<byte>)[0x97, 0x4A, 0x42, 0x32, 0x0D, 0x0A, 0x1A, 0x0A, 3],
            .. (ReadOnlySpan<byte>)[0, 0, 0, 0, 48, 0, 1, 0, 0, 0, 19],
            .. (ReadOnlySpan<byte>)[0, 0, 0, width, 0, 0, 0, height, .. new byte[8], (byte)(black ? 4 : 0), 0, 0],
        ];

    /// <summary>
    /// A one-row, little-endian TIFF of three 8-bit samples a pixel in one strip, stored as given under the compression
    /// and photometric tags named.
    /// </summary>
    public static byte[] Tiff(int compression, int photometric, byte[] samples)
    {
        const int Entries = 9;
        int bitsPerSample = 8 + 2 + (Entries * 12) + 4;
        int data = bitsPerSample + 6;
        var file = new byte[data + samples.Length];
        "II*\0"u8.CopyTo(file);
        BinaryPrimitives.WriteUInt32LittleEndian(file.AsSpan(4), 8);
        BinaryPrimitives.WriteUInt16LittleEndian(file.AsSpan(8), Entries);
        // ImageWidth, ImageLength, BitsPerSample (its three values follow the directory), Compression,
        // PhotometricInterpretation, StripOffsets, SamplesPerPixel, RowsPerStrip and StripByteCounts.
        (ushort Tag, ushort Type, uint Count, uint Value)[] entries =
        [
            (256, 4, 1, (uint)(samples.Length / 3)),
            (257, 4, 1, 1),
            (258, 3, 3, (uint)bitsPerSample),
            (259, 3, 1, (uint)compression),
            (262, 3, 1, (uint)photometric),
            (273, 4, 1, (uint)data),
            (277, 3, 1, 3),
            (278, 4, 1, 1),
            (279, 4, 1, (uint)samples.Length),
        ];
        for (int i = 0; i < Entries; i++)
        {
            Span<byte> entry = file.AsSpan(10 + (12 * i), 12);
            (ushort tag, ushort type, uint count, uint value) = entries[i];
            BinaryPrimitives.WriteUInt16LittleEndian(entry, tag);
            BinaryPrimitives.WriteUInt16LittleEndian(entry[2..], type);
            BinaryPrimitives.WriteUInt32LittleEndian(entry[4..], count);
            if (type == 3 && count == 1)
                BinaryPrimitives.WriteUInt16LittleEndian(entry[8..], (ushort)value);
            else
                BinaryPrimitives.WriteUInt32LittleEndian(entry[8..], value);
        }

        for (int i = 0; i < 3; i++)
            BinaryPrimitives.WriteUInt16LittleEndian(file.AsSpan(bitsPerSample + (2 * i)), 8);
        samples.CopyTo(file, data);
        return file;
    }
}
