using Darkraise.Imaging.Pixels;
using Darkraise.Imaging.Primitives;
using Darkraise.IO;

namespace Darkraise.Imaging.Codecs;

/// <summary>
/// Keeps only <c>region</c> of a decoded image, in stored pixel coordinates, gathering it into a region-sized
/// <see cref="PixelBuffer"/> in the header's format; rows and columns outside it are dropped as they arrive. A planar
/// format crops each plane by the region's subsampled rectangle.
/// </summary>
public sealed class RegionSink : IPixelSink, IDisposable
{
    private readonly RectI _region;
    private ImageHeader? _header;
    private PixelBuffer? _buffer;
    private bool _taken;

    /// <summary>Keeps <paramref name="region"/> of the image.</summary>
    /// <param name="region">The rectangle to keep, in stored pixel coordinates.</param>
    /// <exception cref="ArgumentException">The region is empty.</exception>
    public RegionSink(RectI region)
    {
        if (region.IsEmpty)
            throw new ArgumentException($"The region {region} is empty.", nameof(region));
        _region = region;
    }

    /// <inheritdoc />
    /// <exception cref="ArgumentOutOfRangeException">The region is not inside the image, or misses the header's extent.</exception>
    /// <exception cref="LimitExceededException">A plane of the region would exceed <see cref="Array.MaxLength"/> bytes.</exception>
    /// <exception cref="InvalidOperationException">The sink has already begun an image.</exception>
    public void Begin(ImageHeader header)
    {
        ArgumentNullException.ThrowIfNull(header);
        if (_header is not null || _taken)
            throw new InvalidOperationException("The sink has already begun an image.");
        if (_region.X < 0 || _region.Y < 0 || _region.Right > header.Size.Width || _region.Bottom > header.Size.Height)
        {
            throw new ArgumentOutOfRangeException(
                nameof(header),
                $"The region {_region} is not inside the {header.Size.Width}x{header.Size.Height} image."
            );
        }
        if (RectI.Intersect(_region, header.Extent).IsEmpty)
            throw new ArgumentOutOfRangeException(
                nameof(header),
                $"The region {_region} misses the decoded extent {header.Extent}."
            );
        _buffer = PixelBuffer.Allocate(_region.Width, _region.Height, header.Format);
        _buffer.Orientation = header.Orientation;
        _buffer.IccProfile = header.IccProfile;
        _header = header;
    }

    /// <inheritdoc />
    public void WriteRows(int plane, int y, int rowCount, ReadOnlySpan<byte> rows, int stride)
    {
        PixelBuffer buffer =
            _buffer ?? throw new InvalidOperationException("Begin has not been called, or the buffer was taken.");
        ImageHeader header = _header!;
        PixelFormat format = header.Format;
        (int sx, int sy) = Subsampling(format, plane);
        int extentX = header.Extent.X / sx;
        int extentY = header.Extent.Y / sy;
        int extentWidth = format.PlaneSize(plane, header.Extent.Width, header.Extent.Height).Width;
        int regionX = _region.X / sx;
        int regionY = _region.Y / sy;
        SizeI regionSize = format.PlaneSize(plane, _region.Width, _region.Height);

        int left = Math.Max(extentX, regionX);
        int right = Math.Min(extentX + extentWidth, regionX + regionSize.Width);
        if (right <= left)
            return;
        int bpp = format.BytesPerPixel(plane);
        int sourceOffset = (left - extentX) * bpp;
        int destinationOffset = (left - regionX) * bpp;
        int bytes = (right - left) * bpp;
        for (int r = 0; r < rowCount; r++)
        {
            int target = extentY + y + r - regionY;
            if (target < 0 || target >= regionSize.Height)
                continue;
            rows.Slice((r * stride) + sourceOffset, bytes).CopyTo(buffer.GetRow(plane, target)[destinationOffset..]);
        }
    }

    /// <summary>Hands the gathered region to the caller, who then owns and disposes it.</summary>
    /// <exception cref="InvalidOperationException">No image has begun, or the buffer was already taken.</exception>
    public PixelBuffer TakeBuffer()
    {
        PixelBuffer buffer =
            _buffer
            ?? throw new InvalidOperationException(_taken ? "The buffer has already been taken." : "Begin has not been called.");
        _buffer = null;
        _taken = true;
        return buffer;
    }

    /// <summary>Disposes the buffer unless it was taken.</summary>
    public void Dispose()
    {
        _buffer?.Dispose();
        _buffer = null;
    }

    private static (int X, int Y) Subsampling(PixelFormat format, int plane) =>
        plane == 0
            ? (1, 1)
            : format.Subsampling switch
            {
                ChromaSubsampling.Y422 => (2, 1),
                ChromaSubsampling.Y420 => (2, 2),
                _ => (1, 1),
            };
}
