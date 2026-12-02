using Darkraise.Imaging.Pixels;
using Darkraise.Imaging.Primitives;

namespace Darkraise.Imaging.Codecs.Png;

/// <summary>
/// The frames of an encode that cannot write as it pulls (several frames, or no count): each frame is checked against
/// frame 0 and copied into pooled memory as it is pulled, because the caller may reuse its buffer once the enumerator
/// advances, so every frame and option is checked before the first byte is written.
/// </summary>
internal sealed class PngFrameBuffer : IDisposable
{
    private readonly List<byte[]> _rented = [];
    private readonly List<PixelBuffer> _frames = [];
    private readonly List<TimeSpan> _delays = [];

    private PngFrameBuffer() { }

    public IReadOnlyList<PixelBuffer> Frames => _frames;

    public IReadOnlyList<TimeSpan> Delays => _delays;

    /// <summary>Pulls every frame of <paramref name="frames"/>.</summary>
    /// <exception cref="ArgumentException">There is no frame, a frame's format is not one PNG encodes, or a frame's
    /// size or format differs from frame 0's.</exception>
    public static PngFrameBuffer Pull(
        IEnumerable<EncodeFrame> frames,
        Action<PixelFormat> checkFormat,
        string paramName,
        CancellationToken cancellationToken
    )
    {
        var buffered = new PngFrameBuffer();
        try
        {
            foreach (EncodeFrame frame in frames)
            {
                buffered.Add(frame, checkFormat, paramName, cancellationToken);
            }
            if (buffered._frames.Count == 0)
                throw new ArgumentException("There is no frame to encode.", paramName);
            return buffered;
        }
        catch
        {
            buffered.Dispose();
            throw;
        }
    }

    /// <summary>
    /// The region of <paramref name="current"/> whose pixels differ from <paramref name="previous"/>, or a 1×1 region at
    /// (0, 0) when none differ.
    /// </summary>
    public static RectI Changed(PixelBuffer previous, PixelBuffer current, CancellationToken cancellationToken)
    {
        int pixelBytes = current.Format.BytesPerPixel(0);
        int left = int.MaxValue,
            right = -1,
            top = -1,
            bottom = -1;
        for (int y = 0; y < current.Height; y++)
        {
            if (y % PngCodec.BandRows == 0)
                cancellationToken.ThrowIfCancellationRequested();
            ReadOnlySpan<byte> a = previous.GetRow(0, y);
            ReadOnlySpan<byte> b = current.GetRow(0, y);
            int first = a.CommonPrefixLength(b);
            if (first == a.Length)
                continue;
            int last = LastDifference(a, b);
            left = Math.Min(left, first / pixelBytes);
            right = Math.Max(right, last / pixelBytes);
            if (top < 0)
                top = y;
            bottom = y;
        }
        return top < 0 ? new RectI(0, 0, 1, 1) : new RectI(left, top, right - left + 1, bottom - top + 1);
    }

    /// <summary>A view of <paramref name="region"/> of <paramref name="frame"/>, sharing its memory.</summary>
    public static PixelBuffer Crop(PixelBuffer frame, RectI region)
    {
        int stride = frame.GetStride(0);
        int start = (region.Y * stride) + (region.X * frame.Format.BytesPerPixel(0));
        return PixelBuffer.Wrap(frame.GetPlane(0)[start..], region.Width, region.Height, frame.Format, stride);
    }

    public void Dispose()
    {
        foreach (PixelBuffer frame in _frames)
            frame.Dispose();
        foreach (byte[] array in _rented)
            CodecBuffers.Return(array);
        _frames.Clear();
        _rented.Clear();
    }

    private void Add(EncodeFrame frame, Action<PixelFormat> checkFormat, string paramName, CancellationToken cancellationToken)
    {
        PixelBuffer source = frame.Buffer;
        int index = _frames.Count;
        if (index == 0)
            checkFormat(source.Format);
        if (index > 0)
        {
            PixelBuffer first = _frames[0];
            if (source.Format != first.Format)
            {
                throw new ArgumentException(
                    $"Frame {index} is {source.Format}; every frame must be frame 0's {first.Format}.",
                    paramName
                );
            }
            if (source.Width != first.Width || source.Height != first.Height)
            {
                throw new ArgumentException(
                    $"Frame {index} is {source.Width}x{source.Height}; every frame must be frame 0's {first.Width}x{first.Height}.",
                    paramName
                );
            }
        }

        int rowBytes = source.Format.MinStride(0, source.Width);
        byte[] array = CodecBuffers.Rent(rowBytes * source.Height);
        _rented.Add(array);
        for (int y = 0; y < source.Height; y++)
        {
            if (y % PngCodec.BandRows == 0)
                cancellationToken.ThrowIfCancellationRequested();
            source.GetRow(0, y).CopyTo(array.AsSpan(y * rowBytes, rowBytes));
        }
        PixelBuffer copy = PixelBuffer.Wrap(
            array.AsMemory(0, rowBytes * source.Height),
            source.Width,
            source.Height,
            source.Format,
            rowBytes
        );
        copy.Orientation = source.Orientation;
        _frames.Add(copy);
        _delays.Add(frame.Delay);
    }

    private static int LastDifference(ReadOnlySpan<byte> a, ReadOnlySpan<byte> b)
    {
        for (int i = a.Length - 1; i >= 0; i--)
        {
            if (a[i] != b[i])
                return i;
        }
        return -1;
    }
}
