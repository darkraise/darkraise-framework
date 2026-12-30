using Darkraise.Imaging;
using Darkraise.IO;

namespace Darkraise.Audio.Flac;

/// <summary>
/// The sound of a FLAC file. Frames that are damaged are heard as silence, for as long as the number of the next one says.
/// </summary>
internal sealed class FlacStream : AudioStream
{
    private readonly FlacFrames _frames;
    private readonly long _start;
    private readonly long _end;
    private readonly long _most;
    private bool _isNumbered;
    private long _at;
    private long _next;
    private long _silence;
    private long _skipTo;
    private int _pendingAt;
    private int _pendingCount;
    private int _bits;
    private bool _isLost;

    private FlacStream(AudioStreamInfo info, FlacFrames frames, long start, bool isNumbered, long most)
        : base(info)
    {
        (_frames, _start, _at, _isNumbered) = (frames, start, start, isNumbered);
        (_end, _most) = (info.FrameCount ?? long.MaxValue, most);
    }

    internal static FlacStream Open(IByteSource source, AudioLimits limits, CancellationToken cancellationToken)
    {
        FlacStreamInfo? told = FlacStreamInfo.Find(source, out long start);
        var frames = new FlacFrames(source, limits, told);
        if (frames.Find(start, source.Length, cancellationToken) is not { } first)
        {
            if (told is null || told.Samples > 0)
                throw new MalformedFileException("The FLAC file has no frame of sound.");
            return new FlacStream(
                new AudioStreamInfo("FLAC", told.SampleRate, told.Channels, 0, null, told.Bits),
                frames,
                start,
                false,
                limits.MaxFrames
            );
        }

        int channels = first.Header.Channels,
            rate = frames.RateOf(first.Header);
        if (rate == 0)
            throw new MalformedFileException("The FLAC file does not tell how many samples it has a second.");
        if (channels > limits.MaxChannels || rate > limits.MaxSampleRate)
            throw new AudioLimitExceededException(
                $"The sound has {channels} channels of {rate} samples a second, and the limits are {limits.MaxChannels} and {limits.MaxSampleRate}."
            );
        frames.Follow(first);
        long? count = told?.Samples is > 0 and var samples ? samples : null;
        bool isNumbered = false;
        if (frames.FindLast(first.Offset, cancellationToken) is { } last)
        {
            // What the frames say counts more than the head, which may never have been finished.
            long end = frames.PositionOf(last.Header) + last.Header.Samples;
            isNumbered = end >= last.Header.Samples && (last.Offset > first.Offset || end == last.Header.Samples);
            if (isNumbered)
                count = end;
        }

        if (count > FlacFrames.MostSamples(source.Length))
            (count, isNumbered) = (null, false);
        if (count > limits.MaxFrames)
            throw new AudioLimitExceededException($"The sound has {count} samples, and the limit is {limits.MaxFrames}.");
        int? bitRate = count > 0 ? (int)Math.Min((source.Length - start) * 8.0 * rate / count.Value, int.MaxValue) : null;
        var info = new AudioStreamInfo("FLAC", rate, channels, count, bitRate, frames.BitsOf(first.Header));
        return new FlacStream(info, frames, first.Offset, isNumbered, limits.MaxFrames);
    }

    protected override int ReadFrames(Span<float> destination, CancellationToken cancellationToken)
    {
        int channels = Info.Channels,
            wanted = destination.Length / channels,
            done = 0;
        while (done < wanted)
        {
            if (_silence > 0)
            {
                int quiet = (int)Math.Min(_silence, wanted - done);
                destination.Slice(done * channels, quiet * channels).Clear();
                _silence -= quiet;
                done += quiet;
                continue;
            }

            if (_pendingCount == 0 && !TryGo(DecodeNext, done, cancellationToken))
                break;
            int count = _silence > 0 ? 0 : Math.Min(_pendingCount, wanted - done);
            Convert(destination.Slice(done * channels, count * channels));
            _pendingAt += count;
            _pendingCount -= count;
            done += count;
        }

        return done;
    }

    protected override long SeekFrames(long frame, CancellationToken cancellationToken)
    {
        (_pendingCount, _silence, _skipTo) = (0, 0, frame);
        (_at, _next, _isLost) = (_start, 0, false);
        if (_isNumbered && frame > 0)
            Approach(frame, cancellationToken);
        while (_pendingCount == 0 && _silence == 0)
        {
            if (!DecodeNext(cancellationToken))
                return Math.Min(_next, frame);
        }

        return frame;
    }

    // Halves the file until little is left before the frame.
    private void Approach(long frame, CancellationToken cancellationToken)
    {
        const int Near = 1 << 15;
        long low = _start,
            high = _frames.Length;
        while (high - low > Near)
        {
            long middle = low + (high - low) / 2;
            if (
                _frames.Find(middle, high, cancellationToken) is { } found
                && _frames.PositionOf(found.Header) is >= 0 and var position
                && position <= frame
            )
                (low, _at, _next) = (found.Offset, found.Offset, position);
            else
                high = middle;
        }
    }

    // Decodes a frame of which something is to be heard; false at the end.
    private bool DecodeNext(CancellationToken cancellationToken)
    {
        while (_next < _end)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (_frames.TryDecode(_at) is not { } frame)
            {
                if (_frames.Find(_at + 1, _frames.Length, cancellationToken) is not { } found)
                    return false;
                (frame, _isLost) = (found, true);
            }

            FlacFrameHeader header = frame.Header;
            if (header.Channels != Info.Channels || _frames.RateOf(header) != Info.SampleRate)
                throw new UnsupportedFormatException(
                    "The FLAC file changes its channels or its sample rate, which is not supported."
                );
            long position = _frames.PositionOf(header);
            if (!_isLost)
                _isNumbered &= position == _next;
            else if (_isNumbered && position > _next)
                _silence = Math.Min(position, _end) - Math.Max(_next, Math.Min(_skipTo, position));
            if (_isLost && _isNumbered && position > _next)
                _next = position;
            if (_silence > FlacFrames.MostSamples(frame.Offset - _at))
                throw new MalformedFileException("The FLAC file is damaged: more sound is missing than its bytes could hold.");
            _isLost = false;
            _at = frame.End;
            _bits = _frames.BitsOf(header);
            long from = Math.Clamp(_skipTo - _next, 0, header.Samples),
                to = Math.Min(header.Samples, _end - _next);
            _next += header.Samples;
            if (_next > _most)
                throw new AudioLimitExceededException($"The sound has more than {_most} samples.");
            (_pendingAt, _pendingCount) = ((int)from, (int)Math.Max(to - from, 0));
            if (_pendingCount > 0 || _silence > 0)
                return true;
        }

        return false;
    }

    private void Convert(Span<float> destination)
    {
        int channels = Info.Channels;
        float scale = 1f / (1L << (_bits - 1));
        for (int i = 0; i < channels; i++)
        {
            ReadOnlySpan<int> samples = _frames.Channels[i].AsSpan(_pendingAt, destination.Length / channels);
            for (int j = 0; j < samples.Length; j++)
                destination[j * channels + i] = samples[j] * scale;
        }
    }
}
