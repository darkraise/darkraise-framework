using Darkraise.Imaging.Pixels;

namespace Darkraise.Imaging.Codecs;

/// <summary>
/// Converts rows to a target format through <see cref="PixelConverter"/> before passing them on; rows already in the
/// target format pass through without a copy.
/// </summary>
public sealed class ConvertingSink : IFormatChoosingSink
{
    private readonly IPixelSink _inner;
    private readonly Func<PixelFormat, PixelFormat> _selectTarget;
    private PixelFormat _source;
    private PixelFormat _target;
    private int _width;
    private bool _passThrough;
    private bool _begun;

    /// <summary>Converts every image to <paramref name="target"/>.</summary>
    /// <param name="inner">Receives the converted rows.</param>
    /// <param name="target">The target format.</param>
    public ConvertingSink(IPixelSink inner, PixelFormat target)
        : this(inner, _ => target) { }

    /// <summary>Converts each image to the format <paramref name="selectTarget"/> picks for its source format.</summary>
    /// <param name="inner">Receives the converted rows.</param>
    /// <param name="selectTarget">Picks the target format from the source format.</param>
    public ConvertingSink(IPixelSink inner, Func<PixelFormat, PixelFormat> selectTarget)
    {
        ArgumentNullException.ThrowIfNull(inner);
        ArgumentNullException.ThrowIfNull(selectTarget);
        _inner = inner;
        _selectTarget = selectTarget;
    }

    /// <inheritdoc />
    public PixelFormat ChooseFormat(PixelFormat native, IReadOnlyList<PixelFormat> available)
    {
        ArgumentNullException.ThrowIfNull(available);
        PixelFormat target = _selectTarget(native);
        return available.Contains(target) ? target : native;
    }

    /// <inheritdoc />
    /// <exception cref="CodecUnavailableException">No conversion exists from the header's format to the target.</exception>
    public void Begin(ImageHeader header)
    {
        ArgumentNullException.ThrowIfNull(header);
        PixelFormat target = _selectTarget(header.Format);
        bool passThrough = target == header.Format;
        if (!passThrough && !PixelConverter.CanConvert(header.Format, target))
        {
            throw new CodecUnavailableException($"No conversion from {header.Format} to {target}.");
        }

        _source = header.Format;
        _target = target;
        _width = header.Extent.Width;
        _passThrough = passThrough;
        _begun = true;
        _inner.Begin(passThrough ? header : header with { Format = target });
    }

    /// <inheritdoc />
    public void WriteRows(int plane, int y, int rowCount, ReadOnlySpan<byte> rows, int stride)
    {
        if (!_begun)
        {
            throw new InvalidOperationException("WriteRows was called before Begin.");
        }

        if (_passThrough)
        {
            _inner.WriteRows(plane, y, rowCount, rows, stride);
            return;
        }

        int targetStride = _target.MinStride(0, _width);
        int length = checked(targetStride * rowCount);
        byte[] band = CodecBuffers.Rent(length);
        try
        {
            PixelConverter.ConvertRows(_source, rows, stride, _target, band, targetStride, _width, rowCount);
            _inner.WriteRows(plane, y, rowCount, band.AsSpan(0, length), targetStride);
        }
        finally
        {
            CodecBuffers.Return(band);
        }
    }
}
