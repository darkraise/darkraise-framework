using System.Buffers.Binary;
using System.Collections.Immutable;
using Darkraise.Imaging;
using Darkraise.Imaging.Formats;
using Darkraise.Imaging.Primitives;

namespace Darkraise.Imaging.Testing;

/// <summary>
/// A WebP-shaped stand-in for engine tests (D-IM13): a RIFF/WEBP envelope, so the probe routes it as
/// WebP, around a payload of exact BGRA8 pixels that <see cref="FixtureCodecPlugin"/> decodes.
/// Tests of libwebp itself use the real codec.
/// </summary>
public static class FixtureWebP
{
    public static ReadOnlySpan<byte> Marker => "DFWEBFIX"u8;

    public static byte[] Encode(byte[] bgra, SizeI size)
    {
        int payload = 8 + 8 + bgra.Length;
        var file = new byte[12 + payload];
        "RIFF"u8.CopyTo(file);
        BinaryPrimitives.WriteUInt32LittleEndian(file.AsSpan(4), (uint)(file.Length - 8));
        "WEBP"u8.CopyTo(file.AsSpan(8));
        Marker.CopyTo(file.AsSpan(12));
        BinaryPrimitives.WriteInt32LittleEndian(file.AsSpan(20), size.Width);
        BinaryPrimitives.WriteInt32LittleEndian(file.AsSpan(24), size.Height);
        bgra.CopyTo(file.AsSpan(28));
        return file;
    }
}
