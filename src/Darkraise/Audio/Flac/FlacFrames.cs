using Darkraise.Imaging;
using Darkraise.IO;

namespace Darkraise.Audio.Flac;

/// <summary>Finds the frames of a file, which stand behind each other without a word of their lengths.</summary>
/// <param name="source">The file.</param>
/// <param name="limits">What a file may ask for.</param>
/// <param name="told">What the file says of its sound.</param>
internal sealed class FlacFrames(IByteSource source, AudioLimits limits, FlacStreamInfo? told)
{
    /// <summary>A frame that was decoded.</summary>
    /// <param name="Header">Its header.</param>
    /// <param name="Offset">Where it begins.</param>
    /// <param name="Length">How many bytes it has.</param>
    internal readonly record struct Frame(FlacFrameHeader Header, long Offset, int Length)
    {
        internal long End => Offset + Length;
    }

    private readonly SourceWindow _window = new(source);
    private readonly FlacFrameDecoder _decoder = new();
    private FlacFrameHeader? _first;
    private int _blockSize;
    private long _base;
    private long _waste = 1L << 29;

    internal long Length => source.Length;

    /// <summary>The samples of the frame that was decoded last.</summary>
    internal ReadOnlySpan<int[]> Channels => _decoder.Channels;

    internal int RateOf(in FlacFrameHeader header) => header.SampleRate > 0 ? header.SampleRate : told?.SampleRate ?? 0;

    internal int BitsOf(in FlacFrameHeader header) => header.Bits > 0 ? header.Bits : told?.Bits ?? 16;

    /// <summary>Takes only frames that go with this one, with which the sound begins.</summary>
    internal void Follow(in Frame first)
    {
        FlacFrameHeader header = first.Header;
        _first = header;
        // The last frame may be shorter, and be the only one.
        _blockSize = told is { } one && one.LeastBlock == one.MostBlock && header.Number > 0 ? one.MostBlock : header.Samples;
        // Old encoders count the samples and do not say so.
        if (TryDecode(first.End) is { } second && second.Header.Number - header.Number == header.Samples)
            _blockSize = 1;
        _base = PositionOf(header);
    }

    /// <summary>Which sample is the first of a frame, by its number.</summary>
    internal long PositionOf(in FlacFrameHeader header) =>
        (header.IsSampleNumber ? header.Number : header.Number * _blockSize) - _base;

    /// <summary>The most samples that so many bytes can hold: no frame has fewer than ten bytes.</summary>
    internal static long MostSamples(long bytes) => (bytes / 10 + 1) * (ushort.MaxValue + 1);

    /// <summary>Decodes the frame that begins at a place; null when none does that is whole.</summary>
    internal Frame? TryDecode(long offset)
    {
        long tried = 0;
        for (int wanted = 1 << 15; ; wanted *= 2)
        {
            ReadOnlySpan<byte> data = _window.At(offset, wanted);
            if (FlacFrameHeader.Read(data) is not { } header)
                return null;
            int samples = header.Samples * header.Channels;
            if (_decoder.TryDecode(data, header, BitsOf(header), out int length, out bool isCut))
            {
                _waste += samples;
                return new Frame(header, offset, length);
            }

            tried += samples + data.Length;
            if (!isCut || data.Length < wanted)
            {
                _waste -= tried;
                return _waste >= 0 ? null : throw new MalformedFileException("The FLAC file is damaged in too many places.");
            }

            if (wanted >= limits.MaxPacketBytes)
                throw new AudioLimitExceededException($"A frame has more than {limits.MaxPacketBytes} bytes.");
        }
    }

    /// <summary>Finds the first frame that begins from a place on and before another; null when there is none.</summary>
    internal Frame? Find(long from, long to, CancellationToken cancellationToken)
    {
        for (long at = from; at < to; at++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            ReadOnlySpan<byte> data = _window.At(at, FlacFrameHeader.MostBytes);
            if (data.Length < 2)
                return null;
            int next = 0;
            while (next < data.Length - 1 && !FlacFrameHeader.IsSync(data[next], data[next + 1]))
            {
                int found = data[(next + 1)..].IndexOf((byte)0xFF);
                next = found < 0 ? data.Length - 1 : next + 1 + found;
            }

            at += next;
            if (at < to && Belongs(at) && TryDecode(at) is { } frame)
                return frame;
        }

        return null;
    }

    /// <summary>Finds the last frame of the file.</summary>
    internal Frame? FindLast(long start, CancellationToken cancellationToken)
    {
        const int Part = 1 << 15,
            Most = 1 << 22;
        for (long end = source.Length, first = Math.Max(start, end - Most); end > first; end -= Part)
        {
            for (long at = end - 1, low = Math.Max(first, end - Part); at >= low; at--)
            {
                cancellationToken.ThrowIfCancellationRequested();
                ReadOnlySpan<byte> data = _window.At(low, (int)(at - low) + 1);
                int found = data[..(int)(at - low + 1)].LastIndexOf((byte)0xFF);
                if (found < 0)
                    break;
                at = low + found;
                if (TryDecode(at) is { } frame)
                    return frame;
            }
        }

        return null;
    }

    private bool Belongs(long offset) =>
        FlacFrameHeader.Read(_window.At(offset, FlacFrameHeader.MostBytes)) is { } header
        && (_first is not { } first || header.Channels == first.Channels && RateOf(header) == RateOf(first));
}
