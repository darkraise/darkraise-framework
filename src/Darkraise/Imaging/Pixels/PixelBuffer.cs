using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Primitives;
using Darkraise.IO;

namespace Darkraise.Imaging.Pixels;

/// <summary>
/// The pixels of one frame: one block of memory and stride per plane, plus the frame's ICC profile and orientation.
/// A buffer from <see cref="Allocate"/> owns pooled memory and returns it on <see cref="Dispose"/>; one from
/// <see cref="Wrap"/> releases nothing.
/// </summary>
public sealed class PixelBuffer : IDisposable
{
    private readonly byte[]?[] _rented;
    private readonly Memory<byte>[] _planes;
    private readonly int[] _strides;
    private readonly int _width;
    private readonly int _height;
    private readonly PixelFormat _format;
    private byte[]? _iccProfile;
    private int _orientation = 1;
    private bool _disposed;

    private PixelBuffer(int width, int height, PixelFormat format, byte[]?[] rented, Memory<byte>[] planes, int[] strides)
    {
        _width = width;
        _height = height;
        _format = format;
        _rented = rented;
        _planes = planes;
        _strides = strides;
    }

    /// <summary>The width in pixels.</summary>
    public int Width => Live()._width;

    /// <summary>The height in pixels.</summary>
    public int Height => Live()._height;

    /// <summary>The pixel format.</summary>
    public PixelFormat Format => Live()._format;

    /// <summary>The frame's ICC profile, or null.</summary>
    public byte[]? IccProfile
    {
        get => Live()._iccProfile;
        set => Live()._iccProfile = value;
    }

    /// <summary>The frame's EXIF orientation, 1-8; a codec never bakes it into the pixels.</summary>
    /// <exception cref="ArgumentOutOfRangeException">The value is outside 1-8.</exception>
    public int Orientation
    {
        get => Live()._orientation;
        set
        {
            ArgumentOutOfRangeException.ThrowIfLessThan(value, 1);
            ArgumentOutOfRangeException.ThrowIfGreaterThan(value, 8);
            Live()._orientation = value;
        }
    }

    /// <summary>A buffer of pooled memory with tight strides; its contents start undefined.</summary>
    /// <param name="width">The width in pixels.</param>
    /// <param name="height">The height in pixels.</param>
    /// <param name="format">The pixel format.</param>
    /// <exception cref="LimitExceededException">A plane would exceed <see cref="Array.MaxLength"/> bytes.</exception>
    public static PixelBuffer Allocate(int width, int height, PixelFormat format) => Create(width, height, format, cleared: true);

    // Not cleared, it holds whatever used its memory last: only for a caller that writes every byte.
    internal static PixelBuffer Create(int width, int height, PixelFormat format, bool cleared)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(width);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(height);
        int planeCount = format.PlaneCount;
        long[] bytes = new long[planeCount];
        for (int plane = 0; plane < planeCount; plane++)
        {
            SizeI size = format.PlaneSize(plane, width, height);
            bytes[plane] = (long)size.Width * format.BytesPerPixel(plane) * size.Height;
            if (bytes[plane] > Array.MaxLength)
            {
                throw new LimitExceededException(
                    $"Plane {plane} of a {width}x{height} {format} image needs {bytes[plane]} bytes; the limit is {Array.MaxLength}."
                );
            }
        }

        byte[]?[] rented = new byte[]?[planeCount];
        Memory<byte>[] planes = new Memory<byte>[planeCount];
        int[] strides = new int[planeCount];
        for (int plane = 0; plane < planeCount; plane++)
        {
            byte[] array = CodecBuffers.Rent((int)bytes[plane]);
            // A pooled array holds whatever image used it last, and a decode may leave rows unwritten.
            if (cleared)
                Array.Clear(array, 0, (int)bytes[plane]);
            rented[plane] = array;
            planes[plane] = array.AsMemory(0, (int)bytes[plane]);
            strides[plane] = format.MinStride(plane, width);
        }

        return new PixelBuffer(width, height, format, rented, planes, strides);
    }

    /// <summary>A buffer over the caller's memory, which it shares and never releases.</summary>
    /// <param name="memory">The pixels, row after row.</param>
    /// <param name="width">The width in pixels.</param>
    /// <param name="height">The height in pixels.</param>
    /// <param name="format">An interleaved pixel format.</param>
    /// <param name="stride">The byte distance between rows.</param>
    /// <exception cref="ArgumentException">The format is planar, or the memory is too small for the rows.</exception>
    public static PixelBuffer Wrap(Memory<byte> memory, int width, int height, PixelFormat format, int stride)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(width);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(height);
        if (format.PlaneCount != 1)
        {
            throw new ArgumentException($"Wrap takes an interleaved format; {format} is planar.", nameof(format));
        }

        int rowBytes = format.MinStride(0, width);
        ArgumentOutOfRangeException.ThrowIfLessThan(stride, rowBytes);
        if (memory.Length < ((long)stride * (height - 1)) + rowBytes)
        {
            throw new ArgumentException("The memory is too small for the rows.", nameof(memory));
        }

        return new PixelBuffer(width, height, format, [null], [memory], [stride]);
    }

    /// <summary>The memory of one plane.</summary>
    /// <param name="plane">The plane index.</param>
    public Memory<byte> GetPlane(int plane) => Live()._planes[CheckPlane(plane)];

    /// <summary>The byte distance between rows of one plane.</summary>
    /// <param name="plane">The plane index.</param>
    public int GetStride(int plane) => Live()._strides[CheckPlane(plane)];

    /// <summary>The pixels of one row of one plane, without the stride's padding.</summary>
    /// <param name="plane">The plane index.</param>
    /// <param name="y">The row index within the plane.</param>
    public Span<byte> GetRow(int plane, int y)
    {
        Live();
        CheckPlane(plane);
        SizeI size = _format.PlaneSize(plane, _width, _height);
        ArgumentOutOfRangeException.ThrowIfNegative(y);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(y, size.Height);
        return _planes[plane].Span.Slice(y * _strides[plane], _format.MinStride(plane, _width));
    }

    /// <summary>Returns owned memory to the pool; later use of the buffer throws <see cref="ObjectDisposedException"/>.</summary>
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        for (int plane = 0; plane < _rented.Length; plane++)
        {
            if (_rented[plane] is { } array)
            {
                _rented[plane] = null;
                CodecBuffers.Return(array);
            }
        }
    }

    private PixelBuffer Live()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        return this;
    }

    private int CheckPlane(int plane)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(plane);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(plane, _planes.Length);
        return plane;
    }
}
