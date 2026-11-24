using Darkraise.Imaging.Codecs;

namespace Darkraise.Imaging.Testing;

/// <summary>A sink that records the header and gathers plane 0 into one tight buffer, for codec tests.</summary>
public sealed class MemoryPixelSink : IPixelSink
{
    private int _rowBytes;

    public ImageHeader? Header { get; private set; }
    public byte[] Pixels { get; private set; } = [];
    public int RowsWritten { get; private set; }
    public int LargestWrite { get; private set; }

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
