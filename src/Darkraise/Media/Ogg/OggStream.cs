using System.Buffers;
using System.Buffers.Binary;
using Darkraise.Imaging;
using Darkraise.IO;
using Darkraise.Media.Codecs;

namespace Darkraise.Media.Ogg;

/// <summary>A stream of an Ogg file, whose packets are put together from its pages.</summary>
/// <param name="serial">The number that pages call it by.</param>
/// <param name="codec">The codec.</param>
/// <param name="headerCount">With how many packets it begins that hold no sound.</param>
internal sealed class OggStream(uint serial, string codec, int headerCount)
{
    /// <summary>A packet of sound.</summary>
    /// <param name="Data">Its bytes.</param>
    /// <param name="Start">When it is heard, in samples from the start of the stream.</param>
    /// <param name="Samples">How many samples of it are heard.</param>
    /// <param name="Cut">How many it has behind them.</param>
    internal readonly record struct Packet(ReadOnlyMemory<byte> Data, long Start, long Samples, long Cut);

    private readonly List<ReadOnlyMemory<byte>> _headers = [];
    private ArrayBufferWriter<byte>? _partial;
    private VorbisConfig? _vorbis;
    private long? _position;
    private uint? _sequence;
    private bool _isDone;
    private long _preSkip;
    private (long Time, MediaTimeBase Unit) _begin = (0, MediaTimeBase.PerSecond(1));
    private long _untimed;
    private bool _hasLostStart;

    // What the pages call the time at which the sound begins.
    private long _zero;
    private int _headersLeft = headerCount;

    internal uint Serial => serial;

    internal string Codec => codec;

    /// <summary>The index of the track that it belongs to; -1 when there is none.</summary>
    internal int Track { get; set; } = -1;

    /// <summary>What a decoder needs, once <see cref="IsReady"/>.</summary>
    internal ReadOnlyMemory<byte> CodecData { get; private set; }

    /// <summary>Whether all packets before the sound have been read.</summary>
    internal bool IsReady => _headersLeft == 0;

    /// <summary>Where the page is with which the packets before the sound end.</summary>
    internal long HeadsAt { get; private set; }

    internal int SampleRate { get; private set; }

    internal int Channels { get; private set; }

    /// <summary>
    /// What the pages say of where the first sample that was read has its place, also of one that is not heard; null before a page
    /// tells it. In what was recorded from a running stream that is not 0.
    /// </summary>
    internal long? First { get; private set; }

    /// <summary>Whether the file has bytes before the next page that belong to no whole one.</summary>
    internal bool IsBehindDamage { get; set; }

    /// <summary>Where the sound that was read ends.</summary>
    internal long End { get; private set; }

    /// <summary>Tells what the stream is of by its first page; null when it is of no codec that is known.</summary>
    internal static OggStream? Begin(OggPage page, ReadOnlySpan<byte> body)
    {
        const int FlacCountAt = 7;
        if (body.StartsWith("OpusHead"u8))
            return new OggStream(page.Serial, MediaCodecs.Opus, 2);
        if (body.StartsWith("\u0001vorbis"u8))
            return new OggStream(page.Serial, MediaCodecs.Vorbis, 3);
        if (body.StartsWith("\u007FFLAC"u8) && body.Length > FlacCountAt + 2)
            return new OggStream(
                page.Serial,
                MediaCodecs.Flac,
                BinaryPrimitives.ReadUInt16BigEndian(body[FlacCountAt..]) is > 0 and var count ? count + 1 : int.MaxValue
            );
        return null;
    }

    /// <summary>How long the stream is when its last page says so much.</summary>
    internal long LengthAt(long granule) => Math.Max(granule - _zero, 0);

    /// <summary>Tells what the pages of the file call its time 0.</summary>
    internal void BeginAt(long time, MediaTimeBase unit)
    {
        _begin = (time, unit);
        if (SampleRate > 0)
            _zero = _preSkip + MediaTimeBase.Scale(time, unit, MediaTimeBase.PerSecond(SampleRate));
    }

    /// <summary>Forgets where it is, behind a place that was sought.</summary>
    internal void Reset()
    {
        (_partial, _position, _sequence, _isDone, End) = (null, null, null, false, 0);
        _vorbis?.Reset();
    }

    /// <summary>Takes the next page of the stream.</summary>
    /// <param name="page">The page.</param>
    /// <param name="body">Its content.</param>
    /// <param name="packets">Gets the packets that end on it.</param>
    /// <param name="limits">How long a packet may be.</param>
    internal void Add(OggPage page, ReadOnlyMemory<byte> body, List<Packet> packets, MediaLimits limits)
    {
        if (_isDone)
            return;
        _isDone = page.IsLast;
        // Where a page is missing, what it had of a packet is too.
        if (_sequence is { } before && page.Sequence != before + 1)
        {
            _partial = null;
            _hasLostStart |= IsBehindDamage && First is null;
        }

        _sequence = page.Sequence;
        // Of a packet whose start was not read the rest is left out.
        bool isLost = page.IsContinued && _partial is null;
        if (!page.IsContinued)
            _partial = null;
        var whole = new List<ReadOnlyMemory<byte>>();
        int start = 0,
            at = 0;
        foreach (byte length in page.Lacing)
        {
            at += length;
            if (length == 255)
                continue;
            ReadOnlyMemory<byte> data = body[start..at];
            start = at;
            if (isLost)
            {
                isLost = false;
                continue;
            }

            if (_partial is not null)
            {
                Append(data.Span, limits);
                data = _partial!.WrittenMemory;
                _partial = null;
            }

            whole.Add(data);
        }

        if (start < at && !isLost)
            Append(body.Span[start..at], limits);
        if (!IsReady)
            HeadsAt = page.Offset;
        AddWhole(page, whole, packets);
    }

    private void AddWhole(OggPage page, List<ReadOnlyMemory<byte>> whole, List<Packet> packets)
    {
        while (_headersLeft > 0 && whole.Count > 0 && !(_headersLeft > ushort.MaxValue && IsFlacFrame(whole[0].Span)))
        {
            _headers.Add(whole[0]);
            whole.RemoveAt(0);
            if (--_headersLeft == 0)
                Finish();
        }

        if (_headersLeft > 0 && whole.Count > 0)
        {
            _headersLeft = 0;
            Finish();
        }

        if (whole.Count == 0)
            return;
        long[] samples = [.. whole.Select(packet => (long)SamplesOf(packet.Span))];
        long sum = samples.Sum(),
            granule = page.Granule;
        FindFirst(sum, granule);
        // The last page may tell a shorter time than its packets have, to cut off their end. Any other tells where they end.
        long position = page.IsLast ? _position ?? Math.Max(granule - sum, 0) : granule - sum;
        if (granule < 0)
            position = _position ?? _zero - _preSkip;
        for (int i = 0; i < whole.Count; i++)
        {
            long length = samples[i];
            if (page.IsLast && granule >= 0)
                length = Math.Clamp(granule - position, 0, length);
            packets.Add(new Packet(whole[i], position - _zero, length, samples[i] - length));
            position += samples[i];
        }

        _position = position;
        // A page that comes again may lie before others.
        End = Math.Max(End, (page.IsLast && granule >= 0 ? Math.Min(granule, position) : position) - _zero);
    }

    private void FindFirst(long samples, long granule)
    {
        // Behind it are only times that cannot be.
        const long Latest = 1L << 56;
        // As much sound as a few damaged pages have.
        const int MostLostSeconds = 10;
        if (First is not null)
            return;
        if (granule < 0)
        {
            _untimed += samples;
            return;
        }

        long begin = granule <= Latest ? Math.Max(granule - samples - _untimed, 0) : 0;
        // Pages are also missing where a running stream was joined, but there nothing is damaged.
        First = _hasLostStart && begin <= (long)MostLostSeconds * SampleRate ? 0 : begin;
    }

    private static bool IsFlacFrame(ReadOnlySpan<byte> packet) => !packet.IsEmpty && packet[0] == 0xFF;

    private int SamplesOf(ReadOnlySpan<byte> packet) =>
        codec switch
        {
            MediaCodecs.Opus => OpusConfig.SamplesOf(packet),
            MediaCodecs.Vorbis => _vorbis!.SamplesOf(packet),
            _ => FlacConfig.SamplesOf(packet),
        };

    private void Finish()
    {
        const int FlacStart = 9;
        if (_headers.Count == 0)
            throw new MalformedFileException("The media file is damaged: a stream of the Ogg file begins without its header.");
        switch (codec)
        {
            case MediaCodecs.Opus:
                CodecData = _headers[0];
                (SampleRate, Channels) = (OpusConfig.SampleRate, OpusConfig.ChannelsOf(CodecData.Span));
                _preSkip = OpusConfig.PreSkipOf(CodecData.Span);
                break;
            case MediaCodecs.Vorbis:
                CodecData = PacketLacing.Join(_headers);
                _vorbis =
                    VorbisConfig.Read(CodecData)
                    ?? throw new MalformedFileException("The media file is damaged: the headers of its Vorbis sound are wrong.");
                (SampleRate, Channels) = (_vorbis.SampleRate, _vorbis.Channels);
                break;
            default:
                var data = new ArrayBufferWriter<byte>();
                data.Write(_headers[0].Span[Math.Min(FlacStart, _headers[0].Length)..]);
                foreach (ReadOnlyMemory<byte> header in _headers.Skip(1))
                    data.Write(header.Span);
                CodecData = data.WrittenMemory;
                (SampleRate, Channels, _) = FlacConfig.Describe(CodecData.Span);
                break;
        }

        if (SampleRate == 0)
            throw new MalformedFileException("The media file is damaged: a stream of the Ogg file has no sample rate.");
        _headers.Clear();
        BeginAt(_begin.Time, _begin.Unit);
    }

    private void Append(ReadOnlySpan<byte> data, MediaLimits limits)
    {
        _partial ??= new ArrayBufferWriter<byte>();
        if (_partial.WrittenCount + (long)data.Length > limits.MaxPacketBytes)
            throw new LimitExceededException($"A packet of the media file has more than {limits.MaxPacketBytes} bytes.");
        _partial.Write(data);
    }
}
