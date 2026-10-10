using System.Runtime.InteropServices;
using Darkraise.Imaging.Formats;
using Darkraise.Imaging.Primitives;

namespace Darkraise.Imaging.Tests.Formats;

/// <summary>A sink that keeps the decoded image as one flat buffer, for decoder tests.</summary>
internal sealed class MemoryRasterSink : IRasterSink
{
    private int _stride;

    public SizeI Size { get; private set; }
    public TileFormat Format { get; private set; }
    public byte[] Pixels { get; private set; } = [];
    public int RowsWritten { get; private set; }
    public int LargestWrite { get; private set; }
    public int ExifOrientation { get; private set; } = 1;

    public void Begin(SizeI size, TileFormat format, int exifOrientation = 1)
    {
        Size = size;
        Format = format;
        ExifOrientation = exifOrientation;
        _stride = size.Width * format.BytesPerPixel;
        Pixels = new byte[(long)_stride * size.Height];
    }

    public void WriteRows(int y, int rowCount, ReadOnlySpan<byte> pixels, int stride)
    {
        if (y != RowsWritten)
            throw new InvalidOperationException($"expected row {RowsWritten}, got {y}");
        for (int row = 0; row < rowCount; row++)
            pixels.Slice(row * stride, _stride).CopyTo(Pixels.AsSpan((y + row) * _stride, _stride));
        RowsWritten += rowCount;
        LargestWrite = Math.Max(LargestWrite, rowCount);
    }

    public ushort[] Pixel16At(int x, int y) =>
        MemoryMarshal.Cast<byte, ushort>(Pixels.AsSpan((y * _stride) + (x * 8), 8)).ToArray();

    public byte[] Pixel8At(int x, int y) => Pixels.AsSpan((y * _stride) + (x * 4), 4).ToArray();
}
