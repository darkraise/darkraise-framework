using System.Runtime.ExceptionServices;
using Darkraise.Imaging;

namespace Darkraise.Audio;

/// <summary>
/// The decoded samples of one audio file: frames of interleaved 32-bit floats, one sample per channel, nominally in
/// [-1, 1]. A stream is read by one caller at a time.
/// </summary>
public abstract class AudioStream : IDisposable
{
    private bool _disposed;
    private bool _isLost;
    private ExceptionDispatchInfo? _failure;

    /// <summary>Creates a stream at frame 0.</summary>
    /// <param name="info">What the stream holds.</param>
    protected AudioStream(AudioStreamInfo info)
    {
        ArgumentNullException.ThrowIfNull(info);
        Info = info;
    }

    /// <summary>What the stream holds.</summary>
    public AudioStreamInfo Info { get; }

    /// <summary>The frame the next <see cref="Read"/> returns first.</summary>
    public long Position { get; private set; }

    // Disposed with the stream: the source a registry opened from a path.
    internal IDisposable? OwnedSource { get; set; }

    /// <summary>
    /// Decodes up to <c>destination.Length / Info.Channels</c> frames into <paramref name="destination"/>, interleaved.
    /// </summary>
    /// <param name="destination">Receives the samples.</param>
    /// <param name="cancellationToken">Stops the read.</param>
    /// <returns>The frames written; 0 at the end of the stream or when the destination holds less than a frame.</returns>
    /// <exception cref="FileFormatException">The data is malformed or passes a limit.</exception>
    /// <exception cref="OperationCanceledException">The read was cancelled.</exception>
    public int Read(Span<float> destination, CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        int frames = destination.Length / Info.Channels;
        if (frames == 0)
            return 0;
        cancellationToken.ThrowIfCancellationRequested();
        if (_failure is { } failure)
        {
            _failure = null;
            failure.Throw();
        }

        if (_isLost)
        {
            Position = SeekFrames(Position, cancellationToken);
            _isLost = false;
        }

        int read = ReadFrames(destination[..(frames * Info.Channels)], cancellationToken);
        Position += read;
        return read;
    }

    /// <summary>
    /// Moves to <paramref name="frame"/>; past the end of a stream of known length moves to its end. When it fails or is
    /// cancelled, <see cref="Position"/> stays as it is, and the next <see cref="Read"/> goes on from there.
    /// </summary>
    /// <param name="frame">The frame to read next.</param>
    /// <param name="cancellationToken">Stops the seek.</param>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="frame"/> is negative.</exception>
    /// <exception cref="FileFormatException">The data is malformed.</exception>
    /// <exception cref="OperationCanceledException">The seek was cancelled.</exception>
    public void Seek(long frame, CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentOutOfRangeException.ThrowIfNegative(frame);
        if (Info.FrameCount is long count && frame > count)
            frame = count;
        _failure = null;
        _isLost = true;
        Position = SeekFrames(frame, cancellationToken);
        _isLost = false;
    }

    /// <inheritdoc />
    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;
        Dispose(true);
        OwnedSource?.Dispose();
        GC.SuppressFinalize(this);
    }

    /// <summary>
    /// Decodes on in the middle of a read. When that fails and there are frames that can be returned, it ends the read, and the next
    /// one fails.
    /// </summary>
    private protected bool TryGo(Func<CancellationToken, bool> decode, int done, CancellationToken cancellationToken)
    {
        try
        {
            return decode(cancellationToken);
        }
        catch (OperationCanceledException) when (done > 0)
        {
            return false;
        }
        catch (Exception failure) when (done > 0)
        {
            _failure = ExceptionDispatchInfo.Capture(failure);
            return false;
        }
    }

    /// <summary>Decodes whole frames into <paramref name="destination"/>, whose length is a non-zero multiple of the channel count.</summary>
    /// <param name="destination">Receives the samples.</param>
    /// <param name="cancellationToken">Stops the read.</param>
    /// <returns>The frames written; 0 only at the end.</returns>
    protected abstract int ReadFrames(Span<float> destination, CancellationToken cancellationToken);

    /// <summary>Moves to <paramref name="frame"/>, which is not negative and not past a known end.</summary>
    /// <param name="frame">The frame asked for.</param>
    /// <param name="cancellationToken">Stops the seek.</param>
    /// <returns>The frame reached: <paramref name="frame"/>, or the end when the stream is shorter than it said.</returns>
    /// <remarks>It may throw at any place on the way: before the next read it is called again, with <see cref="Position"/>.</remarks>
    protected abstract long SeekFrames(long frame, CancellationToken cancellationToken);

    /// <summary>Releases what the stream holds.</summary>
    /// <param name="disposing">True from <see cref="Dispose()"/>.</param>
    protected virtual void Dispose(bool disposing) { }
}

/// <summary>What an audio stream holds.</summary>
/// <param name="Codec">The codec's name, such as <c>PCM</c> or <c>Vorbis</c>.</param>
/// <param name="SampleRate">Frames per second.</param>
/// <param name="Channels">Samples per frame. They have the order of WAVE files, such as left, right, centre, low, back left, back right.</param>
/// <param name="FrameCount">
/// The number of frames, or null when the file does not say. Matroska and WebM round times, so for Vorbis in them it can be a few
/// frames more or less than reading gives.
/// </param>
/// <param name="BitRate">The encoded bits per second (nominal for a variable rate), or null when unknown.</param>
/// <param name="BitsPerSample">The stored bits per sample of an uncompressed codec, or null.</param>
public sealed record AudioStreamInfo(
    string Codec,
    int SampleRate,
    int Channels,
    long? FrameCount,
    int? BitRate,
    int? BitsPerSample
)
{
    /// <summary>The length, or null when the frame count is unknown.</summary>
    public TimeSpan? Duration => FrameCount is long frames ? TimeSpan.FromSeconds((double)frames / SampleRate) : null;
}
