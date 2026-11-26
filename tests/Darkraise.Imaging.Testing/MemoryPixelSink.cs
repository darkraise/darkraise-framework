using System.Runtime.InteropServices;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Pixels;
using Darkraise.Imaging.Primitives;

namespace Darkraise.Imaging.Testing;

/// <summary>A sink that records the header and gathers plane 0 into one tight buffer, for codec tests.</summary>
public sealed class MemoryPixelSink : IPixelSink
{
    private int _rowBytes;

    public ImageHeader? Header { get; private set; }
    public byte[] Pixels { get; private set; } = [];
    public int RowsWritten { get; private set; }
    public int LargestWrite { get; private set; }

    public SizeI Size => Header?.Size ?? default;

    /// <summary>The header's format as a tile format, for sinks fed Bgra8 or Bgra16.</summary>
    public TileFormat Format =>
        Header?.Format == PixelFormat.Bgra16 ? TileFormat.Bgra16
        : Header?.Format == PixelFormat.Bgra8 ? TileFormat.Bgra8
        : throw new InvalidOperationException($"The sink holds {Header?.Format}, not Bgra8 or Bgra16.");

    public int ExifOrientation => Header?.Orientation ?? 1;

    public ushort[] Pixel16At(int x, int y) =>
        MemoryMarshal.Cast<byte, ushort>(Pixels.AsSpan((y * _rowBytes) + (x * 8), 8)).ToArray();

    public byte[] Pixel8At(int x, int y) => Pixels.AsSpan((y * _rowBytes) + (x * 4), 4).ToArray();

    public void Begin(ImageHeader header)
    {
        ArgumentNullException.ThrowIfNull(header);
        Header = header;
        _rowBytes = header.Format.MinStride(0, header.Extent.Width);
        Pixels = new byte[(long)_rowBytes * header.Extent.Height];
    }

    public void WriteRows(int plane, int y, int rowCount, ReadOnlySpan<byte> rows, int stride)
    {
        if (plane != 0)
            return;
        if (y != RowsWritten)
            throw new InvalidOperationException($"expected row {RowsWritten}, got {y}");
        for (int row = 0; row < rowCount; row++)
            rows.Slice(row * stride, _rowBytes).CopyTo(Pixels.AsSpan((y + row) * _rowBytes, _rowBytes));
        RowsWritten += rowCount;
        LargestWrite = Math.Max(LargestWrite, rowCount);
    }
}
