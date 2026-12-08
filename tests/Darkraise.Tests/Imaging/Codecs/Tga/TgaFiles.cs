using System.Buffers.Binary;

namespace Darkraise.Imaging.Tests.Codecs.Tga;

// Builds TGA files byte by byte: the 18-byte header, the image id, the colour map, the pixel data and, when asked,
// the version 2 footer behind an extension area.
internal static class TgaFiles
{
    internal const int HeaderBytes = 18;
    internal const int FooterBytes = 26;
    internal const int ExtensionBytes = 495;

    // The descriptor's origin bits: bit 5 is top-down, bit 4 right-to-left.
    internal const int BottomLeft = 0x00;
    internal const int BottomRight = 0x10;
    internal const int TopLeft = 0x20;
    internal const int TopRight = 0x30;

    // A colour map: the index of its first entry, the bits of an entry and the entries' bytes. Type is the header's
    // colour-map type.
    internal sealed record Map(int First, int Bits, byte[] Entries)
    {
        internal int Type { get; init; } = 1;

        internal int Count => Entries.Length / ((Bits + 7) / 8);
    }

    internal static byte[] Build(
        int type,
        int width,
        int height,
        int bits,
        byte[] pixels,
        int descriptor = TopLeft,
        Map? map = null,
        byte[]? imageId = null
    )
    {
        imageId ??= [];
        var head = new byte[HeaderBytes];
        head[0] = (byte)imageId.Length;
        head[1] = (byte)(map?.Type ?? 0);
        head[2] = (byte)type;
        BinaryPrimitives.WriteUInt16LittleEndian(head.AsSpan(3), (ushort)(map?.First ?? 0));
        BinaryPrimitives.WriteUInt16LittleEndian(head.AsSpan(5), (ushort)(map?.Count ?? 0));
        head[7] = (byte)(map?.Bits ?? 0);
        BinaryPrimitives.WriteUInt16LittleEndian(head.AsSpan(12), (ushort)width);
        BinaryPrimitives.WriteUInt16LittleEndian(head.AsSpan(14), (ushort)height);
        head[16] = (byte)bits;
        head[17] = (byte)descriptor;
        return [.. head, .. imageId, .. map?.Entries ?? [], .. pixels];
    }

    // A run packet: count copies of one pixel.
    internal static byte[] Run(int count, params byte[] pixel) => [(byte)(0x80 | (count - 1)), .. pixel];

    // A raw packet: count pixels, one after another.
    internal static byte[] Raw(int count, params byte[] pixels) => [(byte)(count - 1), .. pixels];

    // Appends the version 2 footer. With an attributes type, an extension area holding it comes first and the footer
    // points at it.
    internal static byte[] WithFooter(byte[] file, int? attributes = null)
    {
        byte[] area = [];
        var offsets = new byte[8];
        if (attributes is { } type)
        {
            area = new byte[ExtensionBytes];
            BinaryPrimitives.WriteUInt16LittleEndian(area, ExtensionBytes);
            area[^1] = (byte)type;
            BinaryPrimitives.WriteUInt32LittleEndian(offsets, (uint)file.Length);
        }
        return [.. file, .. area, .. offsets, .. "TRUEVISION-XFILE.\0"u8];
    }
}
