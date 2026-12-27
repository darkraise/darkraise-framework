// Ported from djvu-rs 0.43.0, MIT License, Copyright (c) 2026 Lev Matyushkin.

using System.Buffers.Binary;
using Darkraise.Documents.Djvu.Coding;
using Darkraise.Documents.Djvu.Mask;

namespace Darkraise.Documents.Djvu.Rendering;

/// <summary>The colours of the shapes on a page (FGbz).</summary>
/// <param name="Colours">Red, green and blue of each.</param>
/// <param name="Places">Which colour each shape has; empty when the shapes have the colours in order.</param>
internal sealed record Palette(byte[] Colours, ushort[] Places)
{
    internal static Palette Read(ReadOnlySpan<byte> data, long maxBytes)
    {
        if (data.Length < 3)
            throw DjvuFile.Damaged("the colours of a page end too early");
        int count = BinaryPrimitives.ReadUInt16BigEndian(data[1..]),
            end = 3 + (count * 3);
        if (data.Length < end)
            throw DjvuFile.Damaged("the colours of a page end too early");
        byte[] colours = new byte[count * 3];
        for (int i = 0; i < colours.Length; i += 3)
            (colours[i], colours[i + 1], colours[i + 2]) = (data[5 + i], data[4 + i], data[3 + i]);
        if ((data[0] & 0x80) == 0 || data.Length < end + 3)
            return new Palette(colours, []);
        int shapes = (data[end] << 16) | (data[end + 1] << 8) | data[end + 2];
        byte[] places = BzzDecoder.Decode(data[(end + 3)..], maxBytes, shapes * 2L);
        ushort[] found = new ushort[Math.Min(shapes, places.Length / 2)];
        for (int i = 0; i < found.Length; i++)
            found[i] = BinaryPrimitives.ReadUInt16BigEndian(places.AsSpan(i * 2));
        return new Palette(colours, found);
    }

    /// <summary>The place in the palette of the shape of a number.</summary>
    internal ushort Find(int shape)
    {
        int place =
            Places.Length == 0 ? shape
            : shape < Places.Length ? Places[shape]
            : PageMask.NoColour;
        return place < Colours.Length / 3 ? (ushort)place : PageMask.NoColour;
    }
}
