using System.Buffers;

namespace Darkraise.Imaging.Codecs.Gif;

// GifEncoder's Local mode one frame at a time; its pull path is a loop over this session. The header goes out with
// frame 0, frame k when frame k + 1 arrives (the one frame of lookahead that picks disposal 2), and the last frame and
// the trailer at Finish. The session retains no encoded bytes: only owned copies of T(k-1), T(k) and T(k+1).
internal sealed class GifPushSession : IPushEncodeSession
{
    private readonly Stream _output;
    private readonly GifEncoderOptions _options;
    private readonly string _paramName;
    private readonly CancellationToken _ct;

    private int _width;
    private int _height;
    private int _pixelCount;
    private uint[]? _previous;
    private uint[]? _current;
    private uint[]? _next;
    private int _index = -1;
    private int _delay;
    private bool _firstHasTransparent;
    private bool _finished;

    // paramName is the name frame errors carry: the pull Encode's sequence, or Add's frame.
    internal GifPushSession(Stream output, GifEncoderOptions options, string paramName, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(options);
        if (options.Palette == GifPaletteMode.Global)
            throw new NotSupportedException("A GIF with one global table needs every frame before it writes; push Local frames.");
        GifEncoder.CheckXmp(options);
        _output = output;
        _options = options;
        _paramName = paramName;
        _ct = cancellationToken;
    }

    public long Add(EncodeFrame frame)
    {
        if (_finished)
            throw new InvalidOperationException("The GIF sequence has been finished.");
        ArgumentNullException.ThrowIfNull(frame, _paramName);
        if (_index < 0)
        {
            (_width, _height) = GifEncoder.Sides(frame, _paramName);
            _pixelCount = _width * _height;
            _previous = ArrayPool<uint>.Shared.Rent(_pixelCount);
            _current = ArrayPool<uint>.Shared.Rent(_pixelCount);
            _next = ArrayPool<uint>.Shared.Rent(_pixelCount);
            Span<uint> current = _current.AsSpan(0, _pixelCount);
            _delay = GifEncoder.Pull(frame, _width, _height, current, _ct);
            GifEncoder.WriteHeader(_output, _width, _height, _options, null);
            _previous.AsSpan(0, _pixelCount).Clear();
            _firstHasTransparent = current.Contains(0u);
            _index = 0;
            return 0;
        }

        Span<uint> previous = _previous.AsSpan(0, _pixelCount),
            present = _current.AsSpan(0, _pixelCount),
            next = _next.AsSpan(0, _pixelCount);
        int nextDelay = GifEncoder.Pull(frame, _width, _height, next, _ct);
        int disposal = WriteCurrent(more: true, next);
        GifEncoder.Advance(previous, present, disposal);
        (_current, _next) = (_next, _current);
        _delay = nextDelay;
        _index++;
        return 0;
    }

    public void Finish()
    {
        if (_finished)
            throw new InvalidOperationException("The GIF sequence has been finished.");
        _finished = true;
        if (_index < 0)
            throw new ArgumentException("There is no frame to encode.", _paramName);
        WriteCurrent(more: false, default);
        _output.WriteByte(0x3B);
    }

    public void Dispose()
    {
        ReturnArray(ref _previous);
        ReturnArray(ref _current);
        ReturnArray(ref _next);
    }

    private int WriteCurrent(bool more, ReadOnlySpan<uint> next)
    {
        ReadOnlySpan<uint> current = _current.AsSpan(0, _pixelCount);
        GifEncoder.FrameKind kind = GifEncoder.Kind(_index, more, current, next, _firstHasTransparent);
        return GifEncoder.WriteFrame(
            _output,
            _index,
            kind,
            _previous.AsSpan(0, _pixelCount),
            current,
            _width,
            _height,
            _delay,
            _options,
            _ct
        );
    }

    private static void ReturnArray(ref uint[]? array)
    {
        if (array is not null)
            ArrayPool<uint>.Shared.Return(array);
        array = null;
    }
}
