using System.Buffers.Binary;
using Darkraise.Imaging.Formats.WebP;
using Darkraise.Imaging.Primitives;

namespace Darkraise.Imaging.Testing;

/// <summary>
/// Stands in for libwebp in portable tests: a RIFF/WEBP/VP8L envelope whose payload is the five-byte VP8L header
/// (signature 0x2F, width - 1, height - 1, alpha hint) followed by the pixels verbatim. libwebp cannot decode it.
/// </summary>
public sealed class FixtureWebPEncoder : IWebPEncoder
{
    public const int HeaderBytes = 5;

    public List<(SizeI Size, bool Lossless, int Quality)> Calls { get; } = [];

    public byte[] Encode(ReadOnlySpan<byte> bgraStraight, SizeI size, bool lossless, int quality)
    {
        Calls.Add((size, lossless, quality));
        return StillFile(bgraStraight, size);
    }

    public static byte[] StillFile(ReadOnlySpan<byte> bgraStraight, SizeI size)
    {
        int payload = HeaderBytes + bgraStraight.Length;
        var file = new byte[12 + 8 + payload + (payload & 1)];
        "RIFF"u8.CopyTo(file);
        BinaryPrimitives.WriteUInt32LittleEndian(file.AsSpan(4), (uint)(file.Length - 8));
        "WEBP"u8.CopyTo(file.AsSpan(8));
        "VP8L"u8.CopyTo(file.AsSpan(12));
        BinaryPrimitives.WriteUInt32LittleEndian(file.AsSpan(16), (uint)payload);
        file[20] = 0x2F;
        uint bits = (uint)(size.Width - 1) | ((uint)(size.Height - 1) << 14) | (1u << 28);
        BinaryPrimitives.WriteUInt32LittleEndian(file.AsSpan(21), bits);
        bgraStraight.CopyTo(file.AsSpan(25));
        return file;
    }

    public static byte[] PixelsOf(ReadOnlySpan<byte> stillFile)
    {
        uint payload = BinaryPrimitives.ReadUInt32LittleEndian(stillFile[16..]);
        return stillFile.Slice(25, (int)payload - HeaderBytes).ToArray();
    }
}
