using System.Buffers.Binary;
using Darkraise.Imaging;
using Darkraise.IO;

namespace Darkraise.Audio.Mpeg;

/// <summary>The sound of an MP3 file, or of one of layers I and II.</summary>
internal sealed class MpegStream : AudioStream
{
    // Every so many frames the place of one is kept.
    private const int MarkEvery = 64;

    private readonly MpegFrameWalker _walker;
    private readonly MpegFrameDecoder _decoder = new();
    private readonly float[] _decoded = new float[2 * MpegFrameDecoder.MostSamples];
    private readonly List<long> _marks;
    private readonly int _frameLength;
    private readonly int _before;
    private readonly long _end;
    private readonly long _most;
    private long _at;
    private long _frame;
    private long _skipTo;
    private int _pendingAt;
    private int _pendingCount;

    private MpegStream(AudioStreamInfo info, MpegFrameWalker walker, List<long> marks, int frameLength, int before, long most)
        : base(info)
    {
        (_walker, _marks, _frameLength, _before, _most) = (walker, marks, frameLength, before, most);
        _end = info.FrameCount + before ?? long.MaxValue;
        (_at, _skipTo) = (marks[0], before);
    }

    internal static MpegStream Open(IByteSource source, AudioLimits limits, CancellationToken cancellationToken)
    {
        const int DecoderDelay = 529;
        long end = EndOf(source);
        var walker = new MpegFrameWalker(source, end);
        long start = Id3v2.LengthOf(source);
        if (!walker.TryBegin(ref start, out MpegHeader first))
            throw new MalformedFileException("The file has no frames of MPEG audio.");
        if (first.Channels > limits.MaxChannels || first.SampleRate > limits.MaxSampleRate)
            throw new AudioLimitExceededException(
                $"The sound has {first.Channels} channels of {first.SampleRate} samples a second, and the limits are {limits.MaxChannels} and {limits.MaxSampleRate}."
            );
        int length = walker.LengthOf(first);
        ReadOnlySpan<byte> frame = walker.BytesAt(start, length);
        MpegInfoFrame? told = first.Layer == 3 ? MpegInfoFrame.Read(first, frame[..Math.Min(length, frame.Length)]) : null;
        long sound = told is null ? start : start + length;
        var marks = new List<long> { sound };
        int before = told?.Before + DecoderDelay ?? 0;
        // Files that were put behind each other begin with what the first says of itself alone.
        long count;
        if (
            told is { Frames: > 0 and var frames, Bytes: > 0 and var bytes }
            && Math.Abs(end - start - bytes) <= Math.Max(end - start >> 6, 1 << 10)
        )
            count = Math.Max(
                frames * (long)first.Samples - (told.Value.Before is null ? 0 : told.Value.Before.Value + told.Value.After),
                0
            );
        else
            count = Math.Max(Walk(walker, marks, long.MaxValue, cancellationToken) * first.Samples - before, 0);
        if (count > limits.MaxFrames)
            throw new AudioLimitExceededException($"The sound has {count} samples, and the limit is {limits.MaxFrames}.");
        int? bitRate = count > 0 ? (int)Math.Min((end - sound) * 8.0 * first.SampleRate / count, int.MaxValue) : null;
        var info = new AudioStreamInfo("MP" + first.Layer, first.SampleRate, first.Channels, count, bitRate, null);
        return new MpegStream(info, walker, marks, first.Samples, before, limits.MaxFrames);
    }

    protected override int ReadFrames(Span<float> destination, CancellationToken cancellationToken)
    {
        int channels = Info.Channels,
            wanted = destination.Length / channels,
            done = 0;
        while (done < wanted)
        {
            if (_pendingCount == 0 && !DecodeNext(cancellationToken))
                break;
            int count = Math.Min(_pendingCount, wanted - done);
            _decoded.AsSpan(_pendingAt * channels, count * channels).CopyTo(destination[(done * channels)..]);
            _pendingAt += count;
            _pendingCount -= count;
            done += count;
        }

        return done;
    }

    protected override long SeekFrames(long frame, CancellationToken cancellationToken)
    {
        _skipTo = frame + _before;
        _pendingCount = 0;
        long first = Math.Max(_skipTo / _frameLength - MpegFrameDecoder.FramesBefore, 0);
        if (_marks.Count <= first / MarkEvery)
            Walk(_walker, _marks, first, cancellationToken);
        int mark = (int)Math.Min(first / MarkEvery, _marks.Count - 1);
        (_at, _frame) = (_marks[mark], (long)mark * MarkEvery);
        while (_frame < first && _walker.TryRead(ref _at, out MpegHeader header, cancellationToken))
        {
            _at += _walker.LengthOf(header);
            _frame++;
        }

        _decoder.Reset();
        while (_pendingCount == 0)
        {
            if (!DecodeNext(cancellationToken))
                return Math.Clamp(Math.Min(_frame * _frameLength, _end) - _before, 0, frame);
        }

        return frame;
    }

    // Tags of two kinds may stand behind the sound.
    private static long EndOf(IByteSource source)
    {
        const int OldTag = 128,
            ApeFooter = 32;
        long end = source.Length;
        Span<byte> data = stackalloc byte[ApeFooter];
        for (int i = 0; i < 2; i++)
        {
            if (end >= OldTag && source.ReadAt(end - OldTag, data[..3]) == 3 && data.StartsWith("TAG"u8))
                end -= OldTag;
            if (end < ApeFooter || source.ReadAt(end - ApeFooter, data) != ApeFooter || !data.StartsWith("APETAGEX"u8))
                continue;
            bool hasHeader = (data[23] & 0x80) != 0;
            long length = BinaryPrimitives.ReadUInt32LittleEndian(data[12..]) + (hasHeader ? ApeFooter : 0L);
            if (length <= end)
                end -= length;
        }

        return end;
    }

    // Counts frames up to one, or all of them, and keeps the places of some.
    private static long Walk(MpegFrameWalker walker, List<long> marks, long to, CancellationToken cancellationToken)
    {
        long at = marks[^1],
            count = (marks.Count - 1L) * MarkEvery;
        for (; count < to && walker.TryRead(ref at, out MpegHeader header, cancellationToken); count++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (count % MarkEvery == 0 && count / MarkEvery == marks.Count)
                marks.Add(at);
            at += walker.LengthOf(header);
        }

        return count;
    }

    // Decodes frames up to one of which something is to be heard; false at the end.
    private bool DecodeNext(CancellationToken cancellationToken)
    {
        while (_frame * _frameLength < _end)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!_walker.TryRead(ref _at, out MpegHeader header, cancellationToken))
                return false;
            long start = _frame * _frameLength;
            if (start - _before > _most)
                throw new AudioLimitExceededException($"The sound has more than {_most} samples.");
            int length = _walker.LengthOf(header);
            _decoder.TryDecode(header, _walker.BytesAt(_at, length)[..length], _decoded);
            Mix(header.Channels);
            _at += length;
            _frame++;
            long from = Math.Clamp(_skipTo - start, 0, _frameLength),
                to = Math.Min(_end - start, _frameLength);
            if (to <= from)
                continue;
            (_pendingAt, _pendingCount) = ((int)from, (int)(to - from));
            return true;
        }

        return false;
    }

    // A frame may have one channel in a file of two.
    private void Mix(int channels)
    {
        if (channels == Info.Channels)
            return;
        if (channels == 1)
        {
            for (int i = _frameLength - 1; i >= 0; i--)
                _decoded[2 * i] = _decoded[2 * i + 1] = _decoded[i];
            return;
        }

        for (int i = 0; i < _frameLength; i++)
            _decoded[i] = (_decoded[2 * i] + _decoded[2 * i + 1]) / 2;
    }
}
