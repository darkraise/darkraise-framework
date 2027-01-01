using Darkraise.Imaging;
using Darkraise.Imaging.Codecs;
using Darkraise.IO;
using Darkraise.Media;
using Darkraise.Video.Av1;
using Darkraise.Video.Vp8;
using Darkraise.Video.Vp9;

namespace Darkraise.Video;

/// <summary>
/// Decodes the packets of one track of video that a <see cref="MediaReader"/> gives, one after the other. For a whole file
/// a reader is easier. One caller at a time uses it.
/// </summary>
/// <remarks>After each <see cref="TryDecode"/> all frames that are ready are taken with <see cref="TryTake"/>.</remarks>
public abstract class VideoPacketDecoder : IDisposable
{
    private readonly Queue<VideoFrame> _ready = [];
    private readonly MediaTrack _track;
    private bool _isDisposed;

    private protected VideoPacketDecoder(string codec, MediaTrack track, VideoDecodeOptions options)
    {
        (Codec, _track, Options) = (codec, track, options);
    }

    /// <summary>The name of the codec, such as <c>VP9</c>.</summary>
    public string Codec { get; }

    private protected VideoDecodeOptions Options { get; }

    /// <summary>Makes a decoder for a track of VP8, VP9 or AV1, or of H.264 or HEVC where the options turn that on.</summary>
    /// <param name="track">The track.</param>
    /// <param name="options">The limits; <see cref="VideoDecodeOptions.Default"/> when null.</param>
    /// <returns>The decoder; null when there is none for the codec, or the track is encrypted.</returns>
    /// <exception cref="ArgumentOutOfRangeException">The options ask for fewer than 0 threads.</exception>
    /// <exception cref="FileFormatException">What the track says of its codec is damaged, passes a limit or is not supported.</exception>
    public static VideoPacketDecoder? TryCreate(MediaTrack track, VideoDecodeOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(track);
        options ??= VideoDecodeOptions.Default;
        options.Check();
        if (track.IsEncrypted)
            return null;
        return track.Codec switch
        {
            MediaCodecs.Vp8 => new Vp8PacketDecoder(track, options),
            MediaCodecs.Vp9 => new Vp9PacketDecoder(track, options),
            MediaCodecs.Av1 => new Av1PacketDecoder(track, options),
            MediaCodecs.H264 => options.CreateH264?.Invoke(track, options),
            MediaCodecs.Hevc => options.CreateHevc?.Invoke(track, options),
            _ => null,
        };
    }

    /// <summary>Decodes the next packet of the track.</summary>
    /// <param name="packet">The packet.</param>
    /// <returns>
    /// False when the packet is damaged, or needs others that are missing. Those behind it are then left out up to one with which
    /// decoding can begin.
    /// </returns>
    /// <exception cref="LimitExceededException">
    /// The packet or its picture is over a limit. Those behind it are left out as behind a damaged one.
    /// </exception>
    /// <exception cref="UnsupportedFormatException">No frame was ready yet, and the track is of a kind that is not supported.</exception>
    public bool TryDecode(in MediaPacket packet)
    {
        ObjectDisposedException.ThrowIf(_isDisposed, this);
        try
        {
            if (packet.Data.Length > Options.Limits.MaxPacketBytes)
                throw new LimitExceededException(
                    $"A packet has {packet.Data.Length} bytes, and the limit is {Options.Limits.MaxPacketBytes}."
                );
            return TryDecodeNext(packet);
        }
        catch
        {
            Forget();
            throw;
        }
    }

    /// <summary>
    /// Says that no packets follow. Codecs whose frames are shown in another order than they are decoded then give the last ones.
    /// </summary>
    /// <remarks>Packets that come all the same have to begin with a key picture.</remarks>
    public void Finish()
    {
        ObjectDisposedException.ThrowIf(_isDisposed, this);
        FinishLast();
        Forget();
    }

    /// <summary>Takes the next frame, in the order in which they are shown.</summary>
    /// <param name="frame">The frame, which the caller disposes.</param>
    /// <returns>Whether there was one.</returns>
    public bool TryTake([System.Diagnostics.CodeAnalysis.NotNullWhen(true)] out VideoFrame? frame) =>
        _ready.TryDequeue(out frame);

    /// <summary>Forgets the packets before, because the next one does not follow them.</summary>
    public void Reset()
    {
        while (_ready.TryDequeue(out VideoFrame? frame))
            frame.Dispose();
        Forget();
    }

    /// <summary>Gives back what the decoder holds. Frames that were taken stay good.</summary>
    public void Dispose()
    {
        _isDisposed = true;
        Reset();
        GC.SuppressFinalize(this);
    }

    private protected abstract bool TryDecodeNext(in MediaPacket packet);

    // Shows the frames that wait for others.
    private protected virtual void FinishLast() { }

    private protected abstract void Forget();

    private protected void Show(VideoFrame frame)
    {
        frame.Color = Complete(frame.Color, _track.Color, _track.Codec == MediaCodecs.Vp9);
        _ready.Enqueue(frame);
    }

    // What the pictures do not say of their colours the container may. Those of VP9 tell how they are mixed, and what else is
    // known of them was only taken from that.
    private static CicpColour? Complete(CicpColour? own, MediaColor? told, bool isGuess)
    {
        const int Untold = 2;
        if (told is null)
            return own;
        // Red, green and blue themselves (0) are told by the pictures; a container that says it of others is wrong. What nobody can
        // undo is of no use.
        if (told.Matrix is not (1 or >= 4 and <= 9 or 12))
            told = told with { Matrix = Untold };
        if (own is null)
            return new CicpColour(told.Primaries, told.Transfer, told.Matrix, told.IsFullRange);
        return own with
        {
            Primaries = own.Primaries == Untold || isGuess && told.Primaries != Untold ? told.Primaries : own.Primaries,
            Transfer = own.Transfer == Untold || isGuess && told.Transfer != Untold ? told.Transfer : own.Transfer,
            Matrix = own.Matrix == Untold ? told.Matrix : own.Matrix,
        };
    }

    private protected TimeSpan TimeOf(long time) => _track.TimeBase.ToTimeSpan(time);
}
