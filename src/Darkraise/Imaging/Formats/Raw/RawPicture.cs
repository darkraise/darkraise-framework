using System.Runtime.InteropServices;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Primitives;

namespace Darkraise.Imaging.Formats.Raw;

/// <summary>
/// A picture between the stages: 16-bit linear samples with black at 0 and white at 65535, except inside a stored
/// correction, where they are the file's own. It owns its buffer; whoever holds the picture disposes it. Several threads
/// may use different rows at once.
/// </summary>
internal sealed class RawPicture : IDisposable
{
    private readonly int _offset;
    private readonly int _stride;
    private byte[]? _samples;

    /// <summary>Takes ownership of <paramref name="samples"/>, which came from <see cref="CodecBuffers"/>.</summary>
    /// <param name="samples">The buffer.</param>
    /// <param name="offset">The byte offset of the first sample.</param>
    /// <param name="stride">The byte distance between rows.</param>
    /// <param name="width">The width in pixels.</param>
    /// <param name="height">The height in pixels.</param>
    /// <param name="channels">The interleaved channels: 1 or 3.</param>
    /// <param name="mosaic">The colour filter pattern from the picture's own top-left sample, or null.</param>
    public RawPicture(byte[] samples, int offset, int stride, int width, int height, int channels, RawMosaic? mosaic)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(stride, checked(width * channels * sizeof(ushort)));
        ArgumentOutOfRangeException.ThrowIfGreaterThan(
            offset + (long)(height - 1) * stride + (long)width * channels * sizeof(ushort),
            samples.Length,
            nameof(samples)
        );
        _samples = samples;
        _offset = offset;
        _stride = stride;
        Width = width;
        Height = height;
        Channels = channels;
        Mosaic = mosaic;
    }

    public int Width { get; }

    public int Height { get; }

    public int Channels { get; }

    public RawMosaic? Mosaic { get; }

    /// <summary>One row: <see cref="Width"/> times <see cref="Channels"/> samples.</summary>
    public Span<ushort> Row(int y)
    {
        ObjectDisposedException.ThrowIf(_samples is null, this);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual((uint)y, (uint)Height, nameof(y));
        return MemoryMarshal.Cast<byte, ushort>(_samples.AsSpan(_offset + y * _stride, Width * Channels * sizeof(ushort)));
    }

    /// <summary>
    /// The part of this picture inside <paramref name="area"/> (in this picture's coordinates), over the same buffer. This
    /// picture gives its buffer up and holds none afterwards. The colour filter pattern starts at the new corner, whatever
    /// the area's corner was: a DNG's pattern belongs to the picture that remains.
    /// </summary>
    public RawPicture Trim(RectI area)
    {
        byte[] samples = _samples ?? throw new ObjectDisposedException(nameof(RawPicture));
        var trimmed = new RawPicture(
            samples,
            _offset + area.Y * _stride + area.X * Channels * sizeof(ushort),
            _stride,
            area.Width,
            area.Height,
            Channels,
            Mosaic
        );
        _samples = null;
        return trimmed;
    }

    public void Dispose()
    {
        if (_samples is null)
            return;

        CodecBuffers.Return(_samples);
        _samples = null;
    }
}
