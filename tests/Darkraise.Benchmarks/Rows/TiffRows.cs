using System.Buffers.Binary;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Codecs.Tiff;
using Darkraise.Imaging.Pixels;

namespace Darkraise.Benchmarks;

// Decodes the first `photos` of benchmark.png's photographs from TIFF to RGBA 8-bit, against tiff_bench's libtiff: as
// TiffCodec writes them with LZW, and as uncompressed one-bit pictures, which it does not write.
internal static class TiffRows
{
    public const string LzwId = "tiff.decode.lzw";
    public const string OneBitId = "tiff.decode.onebit";

    private const string RowName = "a TIFF row";

    public static RowResult Decode(
        CodecRegistry registry,
        IReadOnlyList<byte[]> inputs,
        string options,
        bool oneBit,
        int warmup,
        int passes
    ) =>
        CodecRowHelpers.DecodePhotographs(
            registry,
            inputs,
            CodecRowHelpers.Photos(options, RowName),
            RowName,
            oneBit ? OneBitFile : LzwFile,
            warmup,
            passes
        );

    private static byte[] LzwFile(PixelBuffer photo)
    {
        using var file = new MemoryStream();
        var options = new TiffEncoderOptions { Compression = TiffCompression.Lzw };
        new TiffCodec().Encode([new EncodeFrame(photo)], file, options, CancellationToken.None);
        return file.ToArray();
    }

    // A pixel is white where its green is at least 128, as tiff_bench has it.
    internal static byte[] OneBitFile(PixelBuffer photo)
    {
        ArgumentNullException.ThrowIfNull(photo);
        const int Header = 8;
        const ushort Short = 3;
        const ushort Long = 4;
        int stride = (photo.Width + 7) / 8;
        (ushort Tag, ushort Type, uint Value)[] entries =
        [
            (256, Long, (uint)photo.Width),
            (257, Long, (uint)photo.Height),
            (258, Short, 1), // bits a sample
            (259, Short, 1), // no compression
            (262, Short, 1), // 0 is black
            (273, Long, Header), // the only strip
            (277, Short, 1), // samples a pixel
            (278, Long, (uint)photo.Height),
            (279, Long, (uint)(stride * photo.Height)),
        ];
        int directory = Header + (((stride * photo.Height) + 1) & ~1);
        byte[] file = new byte[directory + 2 + (12 * entries.Length) + 4];
        "II*\0"u8.CopyTo(file);
        BinaryPrimitives.WriteInt32LittleEndian(file.AsSpan(4), directory);
        ReadOnlySpan<byte> pixels = photo.GetPlane(0).Span;
        for (int y = 0; y < photo.Height; y++)
        {
            ReadOnlySpan<byte> row = pixels.Slice(y * photo.GetStride(0), photo.Width * 3);
            for (int x = 0; x < photo.Width; x++)
            {
                if (row[(x * 3) + 1] >= 128)
                    file[Header + (y * stride) + (x / 8)] |= (byte)(0x80 >> (x % 8));
            }
        }

        BinaryPrimitives.WriteUInt16LittleEndian(file.AsSpan(directory), (ushort)entries.Length);
        Span<byte> entry = file.AsSpan(directory + 2);
        foreach ((ushort tag, ushort type, uint value) in entries)
        {
            BinaryPrimitives.WriteUInt16LittleEndian(entry, tag);
            BinaryPrimitives.WriteUInt16LittleEndian(entry[2..], type);
            BinaryPrimitives.WriteUInt32LittleEndian(entry[4..], 1);
            BinaryPrimitives.WriteUInt32LittleEndian(entry[8..], value);
            entry = entry[12..];
        }

        return file;
    }
}
