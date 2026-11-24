using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Pixels;
using Darkraise.Imaging.Primitives;

namespace Darkraise.Imaging.Testing;

/// <summary>Feeds a codec's Bgra8 or Bgra16 rows to a <see cref="MemoryRasterSink"/>, so raster-sink assertions keep working.</summary>
public sealed class RasterPixelSink(MemoryRasterSink inner) : IPixelSink
{
    public void Begin(ImageHeader header)
    {
        ArgumentNullException.ThrowIfNull(header);
        TileFormat format =
            header.Format == PixelFormat.Bgra8 ? TileFormat.Bgra8
            : header.Format == PixelFormat.Bgra16 ? TileFormat.Bgra16
            : throw new ArgumentException($"Expected Bgra8 or Bgra16, not {header.Format}.", nameof(header));
        inner.Begin(header.Size, format, header.Orientation);
    }

    public void WriteRows(int plane, int y, int rowCount, ReadOnlySpan<byte> rows, int stride)
    {
        ArgumentOutOfRangeException.ThrowIfNotEqual(plane, 0);
        inner.WriteRows(y, rowCount, rows, stride);
    }
}
