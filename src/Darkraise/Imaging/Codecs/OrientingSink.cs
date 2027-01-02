using Darkraise.Imaging.Pixels;
using Darkraise.Imaging.Primitives;

namespace Darkraise.Imaging.Codecs;

// Bakes an EXIF orientation into a buffer the caller allocated at the oriented size. Each incoming pixel is
// scattered to its destination under ExifOrientationTransform's permutation, the forward inverse of its gather:
//   transpose: dx = flipX ? destW-1-sy : sy;  dy = flipY ? destH-1-sx : sx;
//   otherwise: dx = flipX ? destW-1-sx : sx;  dy = flipY ? destH-1-sy : sy;
// Rows arrive extent-wide, so the extent is the stored image being oriented.
internal sealed class OrientingSink(PixelBuffer target, int orientation) : IPixelSink
{
    private readonly PixelBuffer _target = target ?? throw new ArgumentNullException(nameof(target));
    private bool _transpose;
    private bool _flipX;
    private bool _flipY;
    private int _bytesPerPixel;
    private int _storedWidth;
    private int _storedHeight;
    private bool _begun;

    /// <summary>The picture as it is shown. A picture that has to be turned is disposed, and a new one returned.</summary>
    internal static PixelBuffer Upright(PixelBuffer picture)
    {
        int orientation = picture.Orientation;
        if (orientation == 1)
            return picture;
        using (picture)
        {
            bool isOnSide = orientation >= 5;
            PixelBuffer turned = PixelBuffer.Allocate(
                isOnSide ? picture.Height : picture.Width,
                isOnSide ? picture.Width : picture.Height,
                picture.Format
            );
            var sink = new OrientingSink(turned, orientation);
            var size = new SizeI(picture.Width, picture.Height);
            sink.Begin(new ImageHeader(size, picture.Format, orientation, null, new RectI(0, 0, size.Width, size.Height)));
            sink.WriteRows(0, 0, size.Height, picture.GetPlane(0).Span, picture.GetStride(0));
            turned.IccProfile = picture.IccProfile;
            return turned;
        }
    }

    public void Begin(ImageHeader header)
    {
        ArgumentNullException.ThrowIfNull(header);
        if (_begun)
            throw new InvalidOperationException("Begin was already called on this sink.");
        if (header.Format.PlaneCount != 1)
            throw new ArgumentException($"OrientingSink takes an interleaved format; {header.Format} is planar.", nameof(header));
        if (header.Format != _target.Format)
        {
            throw new ArgumentException($"The rows are {header.Format} but the target is {_target.Format}.", nameof(header));
        }

        (_transpose, _flipX, _flipY) = ExifOrientationTransform.For(orientation);
        var stored = new SizeI(header.Extent.Width, header.Extent.Height);
        SizeI oriented = _transpose ? new SizeI(stored.Height, stored.Width) : stored;
        if (oriented.Width != _target.Width || oriented.Height != _target.Height)
        {
            throw new ArgumentException(
                $"Orientation {orientation} turns {stored.Width}x{stored.Height} into {oriented.Width}x{oriented.Height}, "
                    + $"but the target is {_target.Width}x{_target.Height}.",
                nameof(header)
            );
        }

        _bytesPerPixel = header.Format.BytesPerPixel(0);
        _storedWidth = stored.Width;
        _storedHeight = stored.Height;
        _target.Orientation = 1;
        _begun = true;
    }

    public void WriteRows(int plane, int y, int rowCount, ReadOnlySpan<byte> rows, int stride)
    {
        if (!_begun)
            throw new InvalidOperationException("Begin has not been called.");
        ArgumentOutOfRangeException.ThrowIfNotEqual(plane, 0);
        ArgumentOutOfRangeException.ThrowIfNegative(y);
        ArgumentOutOfRangeException.ThrowIfNegative(rowCount);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(y + rowCount, _storedHeight);

        int bpp = _bytesPerPixel;
        int destW = _target.Width;
        int destH = _target.Height;
        if (!_transpose && !_flipX)
        {
            int rowBytes = _storedWidth * bpp;
            for (int r = 0; r < rowCount; r++)
            {
                int sy = y + r;
                int dy = _flipY ? destH - 1 - sy : sy;
                rows.Slice(r * stride, rowBytes).CopyTo(_target.GetRow(0, dy));
            }

            return;
        }

        Span<byte> plane0 = _target.GetPlane(0).Span;
        int destStride = _target.GetStride(0);
        for (int r = 0; r < rowCount; r++)
        {
            int sy = y + r;
            ReadOnlySpan<byte> source = rows.Slice(r * stride, _storedWidth * bpp);
            for (int sx = 0; sx < _storedWidth; sx++)
            {
                int dx,
                    dy;
                if (_transpose)
                {
                    dx = _flipX ? destW - 1 - sy : sy;
                    dy = _flipY ? destH - 1 - sx : sx;
                }
                else
                {
                    dx = _flipX ? destW - 1 - sx : sx;
                    dy = _flipY ? destH - 1 - sy : sy;
                }

                source.Slice(sx * bpp, bpp).CopyTo(plane0.Slice((dy * destStride) + (dx * bpp), bpp));
            }
        }
    }
}
