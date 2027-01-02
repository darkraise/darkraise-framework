using Darkraise.Imaging.Pixels;
using Darkraise.Imaging.Primitives;
using Darkraise.IO;

namespace Darkraise.Imaging.Codecs;

/// <summary>
/// Gathers a decoded image into a <see cref="PixelBuffer"/> the size of the header's extent, in the header's format,
/// carrying its orientation and ICC profile.
/// </summary>
public sealed class BufferSink : IPixelSink, IDisposable
{
    /// <summary>Creates a sink that has not begun an image.</summary>
    public BufferSink() { }

    private PixelBuffer? _buffer;
    private bool _taken;

    // Whether a decoder has the memory and has not said that every byte of it is written.
    private bool _unwritten;

    /// <inheritdoc />
    /// <exception cref="LimitExceededException">A plane of the extent would exceed <see cref="Array.MaxLength"/> bytes.</exception>
    /// <exception cref="InvalidOperationException">The sink has already begun an image.</exception>
    public void Begin(ImageHeader header) => Begin(header, cleared: true);

    // Begins an image of one plane and gives its memory, rows without a gap. The decoder writes every byte there in place
    // of calling WriteRows, and then calls EndDirect; until then the memory may hold what another picture left there.
    internal Memory<byte> BeginDirect(ImageHeader header)
    {
        Memory<byte> memory = Begin(header, cleared: false).GetPlane(0);
        _unwritten = true;
        return memory;
    }

    internal void EndDirect() => _unwritten = false;

    private PixelBuffer Begin(ImageHeader header, bool cleared)
    {
        ArgumentNullException.ThrowIfNull(header);
        if (_buffer is not null || _taken)
            throw new InvalidOperationException("The sink has already begun an image.");
        var buffer = PixelBuffer.Create(header.Extent.Width, header.Extent.Height, header.Format, cleared);
        buffer.Orientation = header.Orientation;
        buffer.IccProfile = header.IccProfile;
        return _buffer = buffer;
    }

    /// <inheritdoc />
    public void WriteRows(int plane, int y, int rowCount, ReadOnlySpan<byte> rows, int stride)
    {
        PixelBuffer buffer =
            _buffer ?? throw new InvalidOperationException("Begin has not been called, or the buffer was taken.");
        SizeI size = buffer.Format.PlaneSize(plane, buffer.Width, buffer.Height);
        ArgumentOutOfRangeException.ThrowIfNegative(y);
        ArgumentOutOfRangeException.ThrowIfNegative(rowCount);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(y + rowCount, size.Height);
        int rowBytes = buffer.Format.MinStride(plane, buffer.Width);
        for (int r = 0; r < rowCount; r++)
            rows.Slice(r * stride, rowBytes).CopyTo(buffer.GetRow(plane, y + r));
    }

    /// <summary>
    /// Hands the gathered buffer to the caller, who then owns and disposes it. After a decode that failed, the rows it had
    /// not written are zero, and those it had written may be.
    /// </summary>
    /// <exception cref="InvalidOperationException">No image has begun, or the buffer was already taken.</exception>
    public PixelBuffer TakeBuffer()
    {
        PixelBuffer buffer =
            _buffer
            ?? throw new InvalidOperationException(_taken ? "The buffer has already been taken." : "Begin has not been called.");
        if (_unwritten)
            buffer.GetPlane(0).Span.Clear();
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
}
