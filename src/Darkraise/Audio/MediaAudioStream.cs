using Darkraise.Imaging;
using Darkraise.IO;

namespace Darkraise.Audio;

/// <summary>The sound of one track of a media file from its time 0 on.</summary>
internal sealed class MediaAudioStream : AudioStream
{
    private const int MostSilentSeconds = 3600;

    private readonly MediaSound _sound;
    private readonly long _end;
    private readonly long _most;
    private long _next;
    private long _silence;
    private long _silenceLeft;
    private int _pendingAt;
    private int _pendingCount;

    private MediaAudioStream(AudioStreamInfo info, MediaSound sound, long most)
        : base(info)
    {
        (_sound, _end, _most) = (sound, info.FrameCount ?? long.MaxValue, most);
        _silenceLeft = (long)MostSilentSeconds * info.SampleRate;
    }

    internal static MediaAudioStream Open(
        MediaSound sound,
        IByteSource source,
        AudioLimits limits,
        CancellationToken cancellationToken
    )
    {
        long? count = Count(sound, limits, cancellationToken) ?? sound.Told;
        if (count > limits.MaxFrames)
            throw new AudioLimitExceededException($"The sound has {count} samples, and the limit is {limits.MaxFrames}.");
        AudioPacketDecoder decoder = sound.Decoder;
        int? bitRate = count > 0 ? (int)Math.Min(source.Length * 8.0 * decoder.SampleRate / count.Value, int.MaxValue) : null;
        return new MediaAudioStream(
            new AudioStreamInfo(decoder.Codec, decoder.SampleRate, decoder.Channels, count, bitRate, decoder.BitsPerSample),
            sound,
            limits.MaxFrames
        );
    }

    protected override int ReadFrames(Span<float> destination, CancellationToken cancellationToken)
    {
        int channels = Info.Channels,
            wanted = destination.Length / channels,
            done = 0;
        while (done < wanted && (_silence > 0 || _pendingCount > 0 || TryGo(DecodeNext, done, cancellationToken)))
        {
            Span<float> target = destination[(done * channels)..(wanted * channels)];
            if (_silence > 0)
            {
                int quiet = (int)Math.Min(_silence, wanted - done);
                target[..(quiet * channels)].Clear();
                _silence -= quiet;
                done += quiet;
                continue;
            }

            int count = Math.Min(_pendingCount, wanted - done);
            _sound.Samples.Span.Slice(_pendingAt * channels, count * channels).CopyTo(target);
            _pendingAt += count;
            _pendingCount -= count;
            done += count;
        }

        return done;
    }

    protected override long SeekFrames(long frame, CancellationToken cancellationToken)
    {
        (_silence, _pendingCount) = (0, 0);
        _silenceLeft = (long)MostSilentSeconds * Info.SampleRate;
        _sound.Approach(frame, cancellationToken);
        _next = frame;
        return DecodeNext(cancellationToken) || frame >= _end ? frame : Math.Clamp(_sound.End, 0, frame);
    }

    /// <inheritdoc />
    protected override void Dispose(bool disposing)
    {
        if (disposing)
            _sound.Dispose();
        base.Dispose(disposing);
    }

    // Counts the frames by those of the last packets; null when that would take long.
    private static long? Count(MediaSound sound, AudioLimits limits, CancellationToken cancellationToken)
    {
        const int MostPackets = 4096;
        bool isEmpty = !sound.TryNext(cancellationToken);
        if (isEmpty || sound.IsExact && sound.Told is not null)
        {
            sound.Rewind(cancellationToken);
            return isEmpty ? 0 : sound.Told;
        }

        sound.Approach(sound.Nearly ?? limits.MaxFrames, cancellationToken);
        long end = 0;
        int packets = 0;
        while (packets < MostPackets && sound.TryNext(cancellationToken))
        {
            end = Math.Max(end, sound.End);
            packets++;
        }

        sound.Rewind(cancellationToken);
        return packets is 0 or MostPackets ? null : end;
    }

    // Decodes until there is something behind what was heard; false at the end.
    private bool DecodeNext(CancellationToken cancellationToken)
    {
        while (_next < _end && _sound.TryNext(cancellationToken))
        {
            if (_sound.End <= _next)
                continue;
            long place = Math.Max(_sound.Position, _next),
                end = Math.Min(_sound.End, _end);
            // What begins behind the end is not heard, and neither is the silence before it.
            if (place >= end)
                return false;
            _silence = place - _next;
            _silenceLeft -= _silence;
            if (_silenceLeft < 0)
                throw new MalformedFileException(
                    $"The media file is damaged: more than {MostSilentSeconds} seconds of its sound are missing."
                );
            (_pendingAt, _pendingCount) = ((int)(place - _sound.Position), (int)(end - place));
            _next = end;
            if (_next > _most)
                throw new AudioLimitExceededException($"The sound has more than {_most} samples.");
            return true;
        }

        return false;
    }
}
