using Darkraise.Imaging;
using Darkraise.IO;

namespace Darkraise.Audio.Vorbis;

/// <summary>
/// Decodes Ogg Vorbis files, written from the Vorbis I specification. A chained file decodes its first link; floor type
/// 0, which no libvorbis release since 2002 writes, is refused as unsupported. Seeking is exact to the frame.
/// </summary>
public sealed class VorbisDecoder : IAudioDecoder
{
    /// <inheritdoc />
    public AudioFormatInfo Format { get; } = new("ogg", "Ogg Vorbis", [".ogg", ".oga"]);

    /// <inheritdoc />
    public bool CanDecode(ReadOnlySpan<byte> header, string? extension) =>
        header.StartsWith("OggS"u8)
        || (extension is not null && Format.Extensions.Contains(extension, StringComparer.OrdinalIgnoreCase));

    /// <inheritdoc />
    public AudioStream Open(IByteSource source, AudioDecodeOptions options, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(options);
        cancellationToken.ThrowIfCancellationRequested();
        AudioLimits limits = options.Limits;
        if (source.Length > limits.MaxInputBytes)
            throw new AudioLimitExceededException(
                $"the file holds {source.Length} bytes, over the MaxInputBytes cap of {limits.MaxInputBytes}."
            );
        List<OggPage> pages = OggPages.Index(source, limits, cancellationToken);
        return VorbisStream.Open(source, pages, limits, cancellationToken);
    }
}

internal sealed class VorbisStream : AudioStream
{
    private readonly List<OggPage> _pages;
    private readonly OggPacketReader _reader;
    private readonly VorbisCodec _codec;
    private readonly VorbisBits _bits = new();
    private readonly float[] _decoded;
    private readonly long _start; // the granule of frame 0
    private readonly long _end; // the granule past the last frame
    private readonly int _endPage; // the page whose granule is _end, or -1
    private readonly long _firstCenter; // the granule of the first sample decoded from the stream's start
    private readonly int _setupPage; // the page that completes the setup header; no seek starts at or before it

    private int _pendingOffset;
    private int _pendingCount;
    private long _nextGranule;
    private long _skipBefore;

    private VorbisStream(
        AudioStreamInfo info,
        List<OggPage> pages,
        OggPacketReader reader,
        VorbisCodec codec,
        long start,
        long end,
        int endPage,
        long firstCenter,
        int setupPage
    )
        : base(info)
    {
        _pages = pages;
        _reader = reader;
        _codec = codec;
        _decoded = new float[codec.MaxFramesPerPacket * codec.Channels];
        _start = start;
        _end = end;
        _endPage = endPage;
        _firstCenter = firstCenter;
        _setupPage = setupPage;
        RestartAtBeginning();
        _skipBefore = start;
    }

    /// <summary>Opens the Vorbis stream of an Ogg file: reads its three header packets from <paramref name="pages"/>, finds
    /// its length from the last page with a granule position, and refuses one over <see cref="AudioLimits.MaxFrames"/>.</summary>
    public static VorbisStream Open(
        IByteSource source,
        List<OggPage> pages,
        AudioLimits limits,
        CancellationToken cancellationToken
    )
    {
        var reader = new OggPacketReader(source, pages, limits.MaxPacketBytes);
        reader.Reset(0);
        VorbisIdentification id = VorbisCodec.ReadIdentification(reader.Packet, NextHeader(reader, 1).Length, limits);
        NextHeader(reader, 3);
        OggPacket setup = NextHeader(reader, 5);
        VorbisCodec codec = VorbisCodec.ReadSetup(id, reader.Packet, setup.Length, limits, cancellationToken);

        int endPage = pages.FindLastIndex(page => page.HasGranule);
        long? center = FirstCenter(reader, codec, pages, endPage, cancellationToken);
        long firstCenter = center ?? 0;
        long start = Math.Max(firstCenter, 0);
        long? frames = endPage >= 0 ? Math.Max(pages[endPage].Granule - start, 0) : null;
        if (frames > limits.MaxFrames)
            throw new AudioLimitExceededException(
                $"the file declares {frames} frames, over the MaxFrames cap of {limits.MaxFrames}."
            );

        int? bitRate = id.BitRate;
        if (bitRate is null && frames > 0)
        {
            long bytes = pages.Sum(page => (long)page.HeaderLength + page.BodyLength);
            bitRate = (int)Math.Min(bytes * 8 * id.SampleRate / frames.Value, int.MaxValue);
        }

        var info = new AudioStreamInfo("Vorbis", id.SampleRate, id.Channels, frames, bitRate, null);
        return new VorbisStream(
            info,
            pages,
            reader,
            codec,
            start,
            endPage >= 0 ? pages[endPage].Granule : long.MaxValue,
            endPage,
            firstCenter,
            setup.Page
        );
    }

    protected override int ReadFrames(Span<float> destination, CancellationToken cancellationToken)
    {
        int channels = Info.Channels;
        int wanted = destination.Length / channels;
        int done = 0;
        while (done < wanted)
        {
            if (_pendingCount == 0)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (!DecodeNext())
                    break;
                continue;
            }

            int count = Math.Min(_pendingCount, wanted - done);
            _decoded.AsSpan(_pendingOffset * channels, count * channels).CopyTo(destination[(done * channels)..]);
            _pendingOffset += count;
            _pendingCount -= count;
            done += count;
        }

        return done;
    }

    protected override long SeekFrames(long frame, CancellationToken cancellationToken)
    {
        long target = _start + frame;
        int page = _pages.Count - 1;
        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            while (page >= 0 && !(_pages[page].HasGranule && _pages[page].Granule <= target))
                page--;
            // A page holding header packets would set the position to its own granule as its last packet ends, not to
            // the centre counted back from the audio after it (vorbis-decode crash-1d957c3d13ee): start over instead.
            if (page <= _setupPage)
                break;
            _reader.Reset(page);
            long? center = FirstCenter(_reader, _codec, _pages, _endPage, cancellationToken);
            if (center is long c && c <= target && c >= _firstCenter)
            {
                _reader.Reset(page);
                _codec.Reset();
                _nextGranule = c;
                _pendingCount = 0;
                _skipBefore = target;
                return frame;
            }

            page--;
        }

        RestartAtBeginning();
        _skipBefore = target;
        return frame;
    }

    // Decodes packets until one yields frames inside the stream; false at its end.
    private bool DecodeNext()
    {
        while (_reader.TryNext(out OggPacket packet))
        {
            _bits.Start(_reader.Packet, packet.Length);
            int frames = _codec.Decode(_bits, _decoded);
            long first = _nextGranule;
            if (frames > 0)
                _nextGranule += frames;
            OggPage page = _pages[packet.Page];
            if (packet.LastOnPage && page.HasGranule && packet.Page != _endPage)
                _nextGranule = page.Granule;

            if (frames > 0)
            {
                long low = Math.Max(_start, _skipBefore);
                long from = Math.Max(first, low) - first;
                long to = Math.Min(first + frames, _end) - first;
                if (to > from)
                {
                    _pendingOffset = (int)from;
                    _pendingCount = (int)(to - from);
                    return true;
                }

                if (first >= _end)
                    return false;
            }
        }

        return false;
    }

    private void RestartAtBeginning()
    {
        _reader.Reset(0);
        for (int i = 0; i < 3; i++)
            _reader.TryNext(out _);
        _codec.Reset();
        _nextGranule = _firstCenter;
        _pendingCount = 0;
    }

    private static OggPacket NextHeader(OggPacketReader reader, int type)
    {
        if (!reader.TryNext(out OggPacket packet) || packet.Length < 7 || reader.Packet[0] != type)
            throw new MalformedFileException($"the Vorbis header of type {type} is missing.");
        return packet;
    }

    // The granule of the first sample the reader's next audio packet leads to, counted back from the granule of the
    // first page after it that completes a packet; null when that page is the stream's last, whose granule may cut
    // the end short, or when there is none.
    private static long? FirstCenter(
        OggPacketReader reader,
        VorbisCodec codec,
        List<OggPage> pages,
        int endPage,
        CancellationToken cancellationToken
    )
    {
        long offset = 0;
        int previous = 0;
        while (reader.TryNext(out OggPacket packet))
        {
            cancellationToken.ThrowIfCancellationRequested();
            int size = codec.BlockSizeOf(reader.Packet, packet.Length);
            if (size > 0)
            {
                if (previous > 0)
                    offset += (previous / 4) + (size / 4);
                previous = size;
            }

            if (!packet.LastOnPage || !pages[packet.Page].HasGranule || previous == 0)
                continue;
            if (packet.Page == endPage)
                return null;
            return pages[packet.Page].Granule - offset;
        }

        return null;
    }
}
