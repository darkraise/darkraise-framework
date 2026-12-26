using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Formats.Ingest;
using Darkraise.Imaging.Pixels;
using Darkraise.Imaging.Primitives;

namespace Darkraise.Imaging.Tests.Formats;

// The raster-shaped calls these tests were written against, routed through the sink's codec entry points.
internal static class TileRasterSinkTestExtensions
{
    public static void Begin(this TileRasterSink sink, SizeI size, TileFormat format, int exifOrientation = 1) =>
        sink.Begin(
            new ImageHeader(
                size,
                format == TileFormat.Bgra16 ? PixelFormat.Bgra16
                    : format == TileFormat.Bgra8 ? PixelFormat.Bgra8
                    : throw new ArgumentException($"A decoder must write Bgra8 or Bgra16, not {format}.", nameof(format)),
                exifOrientation,
                null,
                new RectI(0, 0, size.Width, size.Height)
            )
        );

    public static void WriteRows(this TileRasterSink sink, int y, int rowCount, ReadOnlySpan<byte> pixels, int stride) =>
        sink.WriteRows(0, y, rowCount, pixels, stride);
}
