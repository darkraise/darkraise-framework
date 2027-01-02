using Darkraise.Imaging.Pixels;
using Darkraise.Imaging.Primitives;

namespace Darkraise.Imaging.Codecs;

// Narrows a decode that may deliver more than the region to what the frame contract asks for: the rows and columns
// outside it are dropped. A planar image goes through whole, since its chroma has no odd edges to cut at.
internal sealed class CroppingSink(IPixelSink inner, RectI region) : IFormatChoosingSink
{
    private RectI _kept;
    private int _pixelBytes;
    private bool _passes;

    public PixelFormat ChooseFormat(PixelFormat native, IReadOnlyList<PixelFormat> available) =>
        inner is IFormatChoosingSink chooser ? chooser.ChooseFormat(native, available) : native;

    public void Begin(ImageHeader header)
    {
        ArgumentNullException.ThrowIfNull(header);
        RectI extent = RectI.Intersect(region, header.Extent);
        if (extent.IsEmpty)
            throw new ArgumentOutOfRangeException(
                nameof(header),
                $"The region {region} misses the {header.Size.Width}x{header.Size.Height} image."
            );
        _passes = header.Format.PlaneCount != 1 || extent == header.Extent;
        _kept = new RectI(extent.X - header.Extent.X, extent.Y - header.Extent.Y, extent.Width, extent.Height);
        _pixelBytes = header.Format.BytesPerPixel(0);
        inner.Begin(_passes ? header : header with { Extent = extent });
    }

    public void WriteRows(int plane, int y, int rowCount, ReadOnlySpan<byte> rows, int stride)
    {
        if (_passes)
        {
            inner.WriteRows(plane, y, rowCount, rows, stride);
            return;
        }
        int first = Math.Max(y, _kept.Y);
        int end = Math.Min(y + rowCount, _kept.Bottom);
        if (first >= end)
            return;
        int offset = ((first - y) * stride) + (_kept.X * _pixelBytes);
        int length = ((end - first - 1) * stride) + (_kept.Width * _pixelBytes);
        inner.WriteRows(plane, first - _kept.Y, end - first, rows.Slice(offset, length), stride);
    }
}
