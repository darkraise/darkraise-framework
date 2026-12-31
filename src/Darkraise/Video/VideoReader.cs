using System.Diagnostics.CodeAnalysis;
using Darkraise.Imaging;
using Darkraise.IO;
using Darkraise.Media;

namespace Darkraise.Video;

/// <summary>
/// Reads the pictures of a video file one after the other: MP4, Matroska and WebM, IVF, and MPEG transport streams, with video
/// that <see cref="VideoPacketDecoder"/> knows. Of several tracks it takes the first that is a default one, or else the first.
/// One caller at a time uses it.
/// </summary>
public sealed class VideoReader : IDisposable
{
    private readonly MediaReader _media;
    private readonly VideoPacketDecoder _decoder;

    // What a search read already: the picture at the time, and the one behind it.
    private readonly Queue<VideoFrame> _held = [];
    private bool _isDisposed;
    private bool _isFinished;

    private VideoReader(MediaReader media, MediaTrack track, VideoPacketDecoder decoder)
    {
        (_media, Track, _decoder) = (media, track, decoder);
        media.SelectTracks(track.Index);
    }

    /// <summary>The track that is read.</summary>
    public MediaTrack Track { get; }

    /// <summary>The name of the codec, such as <c>VP9</c>.</summary>
    public string Codec => _decoder.Codec;

    /// <summary>How long the file plays; null when it does not say.</summary>
    public TimeSpan? Duration => _media.Duration;

    /// <summary>
    /// How many packets were damaged, or needed others that were missing. Each was left out with those behind it, up to one with
    /// which decoding can begin.
    /// </summary>
    public int DamagedPackets { get; private set; }

    /// <summary>Opens a video.</summary>
    /// <param name="source">The bytes of the file, which are read until the reader is disposed, and not disposed with it.</param>
    /// <param name="options">The limits; <see cref="VideoDecodeOptions.Default"/> when null.</param>
    /// <param name="cancellationToken">Ends the opening.</param>
    /// <exception cref="UnsupportedFormatException">The file is of no format that is known, or has no video that is.</exception>
    /// <exception cref="FileFormatException">The file is damaged, or asks for more than the limits allow.</exception>
    public static VideoReader Open(
        IByteSource source,
        VideoDecodeOptions? options = null,
        CancellationToken cancellationToken = default
    ) => Open(MediaReader.Open(source, null, cancellationToken), options);

    /// <summary>Opens the video at a path, which is closed when the reader is disposed.</summary>
    /// <param name="path">The file.</param>
    /// <param name="options">The limits; <see cref="VideoDecodeOptions.Default"/> when null.</param>
    /// <param name="cancellationToken">Ends the opening.</param>
    /// <exception cref="UnsupportedFormatException">The file is of no format that is known, or has no video that is.</exception>
    /// <exception cref="FileFormatException">The file is damaged, or asks for more than the limits allow.</exception>
    public static VideoReader OpenFile(
        string path,
        VideoDecodeOptions? options = null,
        CancellationToken cancellationToken = default
    ) => Open(MediaReader.OpenFile(path, null, cancellationToken), options);

    private static VideoReader Open(MediaReader media, VideoDecodeOptions? options)
    {
        try
        {
            IEnumerable<MediaTrack> tracks = media
                .Tracks.Where(track => track.Kind == MediaKind.Video)
                .OrderBy(track => track.IsDefault ? 0 : 1);
            string? codec = null;
            string hint = "";
            foreach (MediaTrack track in tracks)
            {
                if (VideoPacketDecoder.TryCreate(track, options) is { } decoder)
                    return new VideoReader(media, track, decoder);
                if (codec is null && !track.IsEncrypted && track.Codec is MediaCodecs.H264 or MediaCodecs.Hevc)
                    hint = $" unless the options ask for it ({(track.Codec == MediaCodecs.H264 ? "WithH264" : "WithHevc")})";
                codec ??= track.IsEncrypted ? "encrypted video" : $"video of the codec '{track.Codec}'";
            }

            throw new UnsupportedFormatException(
                codec is null ? "The file has no video." : $"The file has {codec}, which is not supported{hint}."
            );
        }
        catch
        {
            media.Dispose();
            throw;
        }
    }

    /// <summary>Reads the next picture, in the order in which they are shown.</summary>
    /// <param name="frame">The picture, which the caller disposes.</param>
    /// <param name="cancellationToken">Ends the reading.</param>
    /// <returns>Whether there was one.</returns>
    /// <exception cref="FileFormatException">The file is damaged, or a picture is over a limit.</exception>
    public bool TryRead([NotNullWhen(true)] out VideoFrame? frame, CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_isDisposed, this);
        if (_held.TryDequeue(out frame))
            return true;
        while (!_decoder.TryTake(out frame))
        {
            if (!_media.TryRead(out MediaPacket packet, cancellationToken))
            {
                if (_isFinished)
                    return false;
                // Some frames wait for others that would be shown before them.
                _isFinished = true;
                _decoder.Finish();
                continue;
            }

            if (packet.Track == Track.Index && !_decoder.TryDecode(packet))
                DamagedPackets++;
        }

        return true;
    }

    /// <summary>
    /// Moves to a time: the next picture is the one that is seen then, the last whose time is not behind it. When there is none
    /// it is the first behind it. All pictures from the last one with which decoding can begin are decoded for that, and when that
    /// one was too late to show the picture, those from an earlier one.
    /// </summary>
    /// <param name="time">The time.</param>
    /// <param name="cancellationToken">Ends the search.</param>
    /// <exception cref="FileFormatException">The file is damaged, or a picture is over a limit.</exception>
    /// <remarks>When it ends with an exception the place is not known, and another call has to set it.</remarks>
    public void Seek(TimeSpan time, CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_isDisposed, this);
        // Some streams have no key pictures, and are only right some time behind the place where decoding begins.
        TimeSpan from = time,
            step = TimeSpan.FromSeconds(2);
        int damaged = DamagedPackets;
        while (!TrySeek(from, time, cancellationToken) && from > TimeSpan.Zero)
        {
            // The next search meets them again.
            DamagedPackets = damaged;
            from = from > step ? from - step : TimeSpan.Zero;
            step *= 2;
        }
    }

    // Gives false when no picture was found that is seen at the time.
    private bool TrySeek(TimeSpan from, TimeSpan time, CancellationToken cancellationToken)
    {
        LetGo();
        _decoder.Reset();
        _isFinished = false;
        _media.Seek(from, cancellationToken);
        VideoFrame? last = null;
        try
        {
            while (TryRead(out VideoFrame? next, cancellationToken))
            {
                if (next.Time > time)
                {
                    if (last is not null)
                        _held.Enqueue(last);
                    _held.Enqueue(next);
                    return last is not null;
                }

                last?.Dispose();
                last = next;
            }
        }
        catch
        {
            last?.Dispose();
            throw;
        }

        if (last is null)
            return false;
        _held.Enqueue(last);
        return true;
    }

    /// <inheritdoc />
    public void Dispose()
    {
        _isDisposed = true;
        LetGo();
        _decoder.Dispose();
        _media.Dispose();
    }

    private void LetGo()
    {
        while (_held.TryDequeue(out VideoFrame? frame))
            frame.Dispose();
    }
}
