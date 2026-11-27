using System.Buffers.Binary;
using System.Collections.Immutable;
using Darkraise.Imaging;
using Darkraise.Imaging.Formats;
using Darkraise.Imaging.Primitives;

namespace Darkraise.Imaging.Tests.Formats;

/// <summary>
/// A stand-in for a host's own format (modder-adoption spec §3.1): four magic bytes the built-in table
/// does not know, a width and a height, then BGRA8 rows.
/// </summary>
internal static class FixturePluginFormat
{
    internal static byte[] Encode(ReadOnlySpan<byte> magic, byte[] bgra, SizeI size)
    {
        var file = new byte[12 + bgra.Length];
        magic[..4].CopyTo(file);
        BinaryPrimitives.WriteInt32LittleEndian(file.AsSpan(4), size.Width);
        BinaryPrimitives.WriteInt32LittleEndian(file.AsSpan(8), size.Height);
        bgra.CopyTo(file.AsSpan(12));
        return file;
    }
}
