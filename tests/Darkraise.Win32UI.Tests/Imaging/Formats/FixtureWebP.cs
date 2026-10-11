using System.Buffers.Binary;
using System.Collections.Immutable;
using Darkraise.Imaging;
using Darkraise.Imaging.Formats;
using Darkraise.Imaging.Primitives;

namespace Darkraise.Imaging.Tests.Formats;

/// <summary>
/// A WebP-shaped stand-in for engine tests (D-IM13): a RIFF/WEBP envelope, so the probe routes it as
/// WebP, around a payload of exact BGRA8 pixels that <see cref="FixtureCodecPlugin"/> decodes.
/// Tests of libwebp itself use the real codec.
/// </summary>
internal static class FixtureWebP
{
    internal static ReadOnlySpan<byte> Marker => "DFWEBFIX"u8;

    internal static byte[] Encode(byte[] bgra, SizeI size)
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

internal sealed class FixtureCodecPlugin : IImageCodecPlugin
{
    public FileFormat Format => FileFormat.WebP;

    public ImmutableArray<string> Extensions { get; } = [".webp"];

    public bool AdvertisesEncode => true;

    public void Decode(ReadOnlySpan<byte> file, IRasterSink sink, CancellationToken ct)
    {
        if (file.Length < 28 || !file[12..20].SequenceEqual(FixtureWebP.Marker))
            throw new MalformedFileException("Not a fixture WebP stand-in.");
        var size = new SizeI(
            BinaryPrimitives.ReadInt32LittleEndian(file[20..]),
            BinaryPrimitives.ReadInt32LittleEndian(file[24..])
        );
        int stride = size.Width * 4;
        if (file.Length - 28 < (long)stride * size.Height)
            throw new MalformedFileException("The fixture WebP stand-in is truncated.");
        sink.Begin(size, TileFormat.Bgra8);
        sink.WriteRows(0, size.Height, file[28..], stride);
    }
}
