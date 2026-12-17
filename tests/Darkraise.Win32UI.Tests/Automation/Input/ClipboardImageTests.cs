using System.Buffers.Binary;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Pixels;
using Darkraise.IO;
using Darkraise.Win32UI.Automation.Input;

namespace Darkraise.Win32UI.Tests.Automation.Input;

/// <summary>The payloads <see cref="Clipboard.SetImage"/> writes, built without touching the clipboard.</summary>
public class ClipboardImageTests
{
    // Two pixels on the top row (opaque red, half-transparent green) and one on the bottom (transparent), premultiplied BGRA.
    private static readonly byte[] Premultiplied =
    [
        0,
        0,
        255,
        255, /**/
        0,
        64,
        0,
        128, /**/
        0,
        0,
        0,
        0, /**/
        0,
        0,
        0,
        0,
    ];

    [Fact]
    public void DibV5_IsABottomUpThirtyTwoBitBitmapWithAnAlphaMask_AndStraightColour()
    {
        byte[] dib = ClipboardImage.DibV5(Premultiplied, 2, 2);

        Assert.Equal(124 + 16, dib.Length);
        Assert.Equal(124u, BinaryPrimitives.ReadUInt32LittleEndian(dib));
        Assert.Equal(2, BinaryPrimitives.ReadInt32LittleEndian(dib.AsSpan(4)));
        Assert.Equal(2, BinaryPrimitives.ReadInt32LittleEndian(dib.AsSpan(8)));
        Assert.Equal((ushort)1, BinaryPrimitives.ReadUInt16LittleEndian(dib.AsSpan(12)));
        Assert.Equal((ushort)32, BinaryPrimitives.ReadUInt16LittleEndian(dib.AsSpan(14)));
        Assert.Equal(3u, BinaryPrimitives.ReadUInt32LittleEndian(dib.AsSpan(16))); // BI_BITFIELDS
        Assert.Equal(16u, BinaryPrimitives.ReadUInt32LittleEndian(dib.AsSpan(20)));
        Assert.Equal(0x00FF0000u, BinaryPrimitives.ReadUInt32LittleEndian(dib.AsSpan(40)));
        Assert.Equal(0x0000FF00u, BinaryPrimitives.ReadUInt32LittleEndian(dib.AsSpan(44)));
        Assert.Equal(0x000000FFu, BinaryPrimitives.ReadUInt32LittleEndian(dib.AsSpan(48)));
        Assert.Equal(0xFF000000u, BinaryPrimitives.ReadUInt32LittleEndian(dib.AsSpan(52)));
        Assert.Equal(0x73524742u, BinaryPrimitives.ReadUInt32LittleEndian(dib.AsSpan(56))); // LCS_sRGB

        // The bottom row comes first; the green pixel's colour is made straight again.
        Assert.Equal<byte>([0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 255, 255, 0, 128, 0, 128], dib[124..]);
    }

    [Fact]
    public void Png_DecodesToTheStraightImage()
    {
        byte[] png = ClipboardImage.Png(Premultiplied, 2, 2);

        using IByteSource source = ByteSource.FromMemory(png);
        using PixelBuffer decoded = CodecRegistry.CreateDefault().DecodeToBuffer(source, target: PixelFormat.Rgba8);
        Assert.Equal((2, 2), (decoded.Width, decoded.Height));
        Assert.Equal<byte>([255, 0, 0, 255, 0, 128, 0, 128], decoded.GetRow(0, 0)[..8].ToArray());
        Assert.Equal<byte>([0, 0, 0, 0, 0, 0, 0, 0], decoded.GetRow(0, 1)[..8].ToArray());
    }

    [Theory]
    [InlineData(0, 1)]
    [InlineData(2, 3)]
    public void APayload_RefusesPixelsOfAnotherSize(int width, int height)
    {
        Assert.Throws<ArgumentException>(() => ClipboardImage.DibV5(Premultiplied, width, height));
        Assert.Throws<ArgumentException>(() => ClipboardImage.Png(Premultiplied, width, height));
    }
}
