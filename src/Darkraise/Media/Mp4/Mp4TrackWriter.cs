using System.Security.Cryptography;
using Darkraise.Media.Codecs;

namespace Darkraise.Media.Mp4;

/// <summary>The samples of a track that is written to an MP4 file, and the boxes that tell about them.</summary>
internal sealed class Mp4TrackWriter
{
    /// <summary>A sample, whose times are counted from the track's first.</summary>
    internal readonly record struct Sample(int Size, long DecodeTime, long Shift, bool IsKey);

    private const uint Identity = 0x10000;

    private readonly SampleClock? _clock;
    private readonly List<Sample> _samples = [];
    private readonly List<(long Offset, int Samples, int Entry)> _chunks = [];
    private readonly int _plainSize;
    private readonly bool _isFragmented;
    private readonly List<ReadOnlyMemory<byte>> _codecData;
    private readonly Dictionary<string, int> _known = [];
    private bool _isTold;
    private int _entry;
    private long _entryBytes;
    private long _comparedBytes;
    private long _plainCount;
    private long _lastTime;
    private long _earliest = long.MaxValue;
    private long _end;
    private bool _isBegun;

    internal Mp4TrackWriter(MediaTrack track, bool isFragmented)
    {
        (Track, _codecData, _isFragmented) = (track, [track.CodecData], isFragmented);
        bool isSound = track.Kind == MediaKind.Audio && track.SampleRate > 0;
        _clock = isSound ? new SampleClock(track) : null;
        // A unit that is no whole part of a second is told by the number of them in more seconds.
        Scale = isSound ? track.SampleRate : track.TimeBase.Denominator;
        if (track.Codec.StartsWith("pcm", StringComparison.Ordinal))
            _plainSize = track.BitsPerSample / 8 * track.Channels;
    }

    internal MediaTrack Track { get; }

    /// <summary>How many units of the track's times a second has.</summary>
    internal int Scale { get; }

    /// <summary>When the first sample is decoded.</summary>
    internal long First { get; private set; }

    /// <summary>What the end of the last sample is decoded at, counted from the first.</summary>
    internal long DecodeEnd => _lastTime + LastDuration;

    /// <summary>When the track ends to be shown, in its own unit.</summary>
    internal long End => Math.Max(_end, 0);

    /// <summary>The samples that no fragment has yet.</summary>
    internal List<Sample> Samples => _samples;

    internal bool IsBegun => _isBegun;

    /// <summary>What a decoder of the first samples needs.</summary>
    internal ReadOnlyMemory<byte> CodecData => _codecData[0];

    /// <summary>How long the last sample is shown or heard, which is not until the next one is decoded when pictures are reordered.</summary>
    internal long LastDuration { get; private set; }

    internal bool IsPlain => _plainSize > 0;

    /// <summary>Adds a packet.</summary>
    /// <returns>False when nothing of it is heard: a duration of 0 would not tell that, so the file goes without it.</returns>
    internal bool TryAdd(in MediaPacket packet, int size)
    {
        long time,
            decoded,
            duration;
        if (_clock is not null)
        {
            (time, duration) = _clock.Next(packet);
            if (_clock.IsUnheard)
                return false;
            decoded = time;
        }
        else
        {
            int over = Track.TimeBase.Numerator;
            (time, decoded, duration) = (packet.Time * over, packet.DecodeTime * over, packet.Duration * over);
        }

        if (!_isBegun)
        {
            // A fragment tells itself when it begins, but not a time before 0. The head tells that, when it is known by then.
            (First, _isBegun) = (
                !_isFragmented ? decoded
                : _isTold ? 0
                : Math.Min(decoded, 0),
                true
            );
            if (_isTold)
                (decoded, time) = (Math.Max(decoded, 0), Math.Max(time, 0));
            _lastTime = decoded - First;
        }

        decoded -= First;
        long shift = time - First - decoded;
        if (shift is < 0 or > int.MaxValue)
            throw new ArgumentException("A packet is decoded after it is shown.", nameof(packet));
        if (decoded < _lastTime)
        {
            // Sound can begin a little before the last packet ended when its file tells times only nearly.
            if (_clock is null || _lastTime - decoded > Scale)
                throw new ArgumentException("A packet is decoded before the one that was written last.", nameof(packet));
            decoded = _lastTime;
        }

        if (_codecData is [{ IsEmpty: true }])
            _codecData[0] = Describe(packet.Data.Span, duration > 0 ? (double)Scale / duration : 0);
        long lasts = duration > 0 ? duration : Math.Max(decoded - _lastTime, 0);
        if (decoded - _lastTime > uint.MaxValue || lasts > uint.MaxValue)
            throw new ArgumentException("A packet lasts longer than an MP4 file can tell.", nameof(packet));
        LastDuration = lasts;
        _earliest = Math.Min(_earliest, time);
        _end = Math.Max(_end, time + LastDuration);
        _samples.Add(new Sample(size, decoded, shift, packet.IsKey || Track.Kind != MediaKind.Video));
        _lastTime = decoded;
        return true;
    }

    /// <summary>Whether only its first packet will tell what a decoder needs.</summary>
    internal bool IsUnknown =>
        !_isBegun
        && _codecData[0].IsEmpty
        && Track.Codec is MediaCodecs.Vp8 or MediaCodecs.Vp9 or MediaCodecs.Av1 or MediaCodecs.Ac3 or MediaCodecs.Eac3;

    /// <summary>Takes what a decoder needs for the samples behind the last chunk.</summary>
    /// <returns>False when the track has had too many others.</returns>
    internal bool TryChange(ReadOnlyMemory<byte> codecData)
    {
        const int Most = 1024,
            MostBytes = 1 << 24,
            MostCompared = 1 << 30;
        if (!_isBegun)
        {
            _codecData[0] = codecData;
            return true;
        }

        _comparedBytes += codecData.Length;
        if (_comparedBytes > MostCompared)
            return false;
        if (_known.Count == 0)
            _known.Add(HashOf(_codecData[0]), 0);
        string hash = HashOf(codecData);
        if (_known.TryGetValue(hash, out int known))
        {
            _entry = known;
            return true;
        }

        _entryBytes += codecData.Length;
        if (_codecData.Count == Most || _entryBytes > MostBytes)
            return false;
        _entry = _codecData.Count;
        _codecData.Add(codecData);
        _known.Add(hash, _entry);
        return true;

        static string HashOf(ReadOnlyMemory<byte> data) => Convert.ToHexString(SHA256.HashData(data.Span));
    }

    /// <summary>Forgets the first samples, which a fragment has.</summary>
    internal void Forget(int count) => _samples.RemoveRange(0, count);

    /// <summary>Tells where in the file samples are that follow each other.</summary>
    internal void AddChunk(long offset, int samples, long bytes)
    {
        if (!IsPlain)
        {
            _chunks.Add((offset, samples, _entry + 1));
            return;
        }

        int count = (int)(bytes / _plainSize);
        _plainCount += count;
        _chunks.Add((offset, count, _entry + 1));
    }

    /// <summary>Writes the box <c>trak</c>.</summary>
    internal void Write(Mp4BoxWriter box, int movieScale, bool isFragmented)
    {
        const int EnabledInMovie = 3;
        _isTold = isFragmented;
        long shown = _isBegun && !isFragmented ? Math.Max(_earliest, 0) : 0,
            length = isFragmented ? 0 : ToMovie(Math.Max(_end - shown, 0));
        box.Box(
            "trak",
            () =>
            {
                box.FullBox(
                    "tkhd",
                    1,
                    Track.IsDefault ? EnabledInMovie : EnabledInMovie - 1,
                    () =>
                    {
                        box.Zeros(16);
                        box.U32(Track.Id);
                        box.U32(0);
                        box.I64(isFragmented ? 0 : ToMovie(End));
                        box.Zeros(8);
                        box.U16(0);
                        box.U16(0);
                        box.U16(Track.Kind == MediaKind.Audio ? 0x100 : 0);
                        box.U16(0);
                        WriteMatrix(box, Track.Rotation);
                        box.U32((long)Math.Min(Track.Width, ushort.MaxValue) << 16);
                        box.U32((long)Math.Min(Track.Height, ushort.MaxValue) << 16);
                    }
                );
                if (_isBegun)
                {
                    box.Box(
                        "edts",
                        () =>
                            box.FullBox(
                                "elst",
                                1,
                                0,
                                () =>
                                {
                                    box.U32(shown > 0 ? 2 : 1);
                                    if (shown > 0)
                                    {
                                        box.I64(ToMovie(shown));
                                        box.I64(-1);
                                        box.U32(Identity);
                                    }

                                    box.I64(length);
                                    box.I64(shown - First);
                                    box.U32(Identity);
                                }
                            )
                    );
                }

                box.Box("mdia", () => WriteMedia(box, isFragmented));
                if (Track.Name is { } name)
                    box.Box("udta", () => box.Box("name", () => box.Text(name)));
            }
        );

        long ToMovie(long time) => MediaTimeBase.Scale(time, MediaTimeBase.PerSecond(Scale), MediaTimeBase.PerSecond(movieScale));
    }

    internal static void WriteMatrix(Mp4BoxWriter box, int rotation)
    {
        const int Whole = 0x40000000;
        (int across, int down) = rotation switch
        {
            90 => (0, 1),
            180 => (-1, 0),
            270 => (0, -1),
            _ => (1, 0),
        };
        ReadOnlySpan<int> matrix =
        [
            across * (int)Identity,
            down * (int)Identity,
            0,
            -down * (int)Identity,
            across * (int)Identity,
            0,
            0,
            0,
            Whole,
        ];
        foreach (int value in matrix)
            box.I32(value);
    }

    private ReadOnlyMemory<byte> Describe(ReadOnlySpan<byte> first, double rate) =>
        Track.Codec switch
        {
            MediaCodecs.Vp8 or MediaCodecs.Vp9 => VpxConfig.WithColor(
                VpxConfig.Create(first, Track.Codec == MediaCodecs.Vp9, (long)Track.Width * Track.Height, rate),
                Track.Color
            ),
            MediaCodecs.Av1 => Av1Config.Describe(first)?.Data,
            MediaCodecs.Ac3 or MediaCodecs.Eac3 => Ac3Header.Describe(first, Track.Codec == MediaCodecs.Eac3),
            _ => default,
        };

    private void WriteMedia(Mp4BoxWriter box, bool isFragmented)
    {
        string handler = Track.Kind switch
        {
            MediaKind.Video => "vide",
            MediaKind.Audio => "soun",
            _ => Track.Codec == MediaCodecs.TimedText ? "sbtl" : "text",
        };
        string language = Track.Language ?? "und";
        bool isShort = language.Length == 3 && language.All(char.IsAsciiLetterLower);
        box.FullBox(
            "mdhd",
            1,
            0,
            () =>
            {
                box.Zeros(16);
                box.U32(Scale);
                box.I64(isFragmented ? 0 : DecodeEnd);
                string packed = isShort ? language : "und";
                box.U16((packed[0] - 0x60) << 10 | (packed[1] - 0x60) << 5 | packed[2] - 0x60);
                box.U16(0);
            }
        );
        if (!isShort)
        {
            box.FullBox(
                "elng",
                0,
                0,
                () =>
                {
                    box.Text(language);
                    box.U8(0);
                }
            );
        }

        box.FullBox(
            "hdlr",
            0,
            0,
            () =>
            {
                box.U32(0);
                box.Text(handler);
                box.Zeros(12);
                box.Text(Track.Kind + "Handler");
                box.U8(0);
            }
        );
        box.Box(
            "minf",
            () =>
            {
                if (Track.Kind == MediaKind.Video)
                    box.FullBox("vmhd", 0, 1, () => box.Zeros(8));
                else if (Track.Kind == MediaKind.Audio)
                    box.FullBox("smhd", 0, 0, () => box.Zeros(4));
                else
                    box.FullBox("nmhd", 0, 0, () => { });
                box.Box(
                    "dinf",
                    () =>
                        box.FullBox(
                            "dref",
                            0,
                            0,
                            () =>
                            {
                                box.U32(1);
                                box.FullBox("url ", 0, 1, () => { });
                            }
                        )
                );
                box.Box("stbl", () => WriteTables(box, isFragmented));
            }
        );
    }

    private void WriteTables(Mp4BoxWriter box, bool isFragmented)
    {
        box.FullBox(
            "stsd",
            0,
            0,
            () =>
            {
                box.U32(_codecData.Count);
                foreach (ReadOnlyMemory<byte> data in _codecData)
                    Mp4SampleEntryWriter.Write(box, Track, data);
            }
        );
        List<Sample> samples = isFragmented ? [] : _samples;
        WriteRuns(box, "stts", isFragmented ? [] : Durations());
        if (samples.Exists(sample => sample.Shift != 0))
            WriteRuns(box, "ctts", samples.Select(sample => (1L, sample.Shift)));
        if (samples.Exists(sample => !sample.IsKey))
        {
            box.FullBox(
                "stss",
                0,
                0,
                () =>
                {
                    box.U32(samples.Count(sample => sample.IsKey));
                    for (int i = 0; i < samples.Count; i++)
                    {
                        if (samples[i].IsKey)
                            box.U32(i + 1);
                    }
                }
            );
        }

        box.FullBox("stsc", 0, 0, () => WriteChunkRuns(box, isFragmented ? [] : _chunks));
        box.FullBox(
            "stsz",
            0,
            0,
            () =>
            {
                box.U32(IsPlain ? _plainSize : 0);
                box.U32(
                    isFragmented ? 0
                    : IsPlain ? _plainCount
                    : samples.Count
                );
                foreach (Sample sample in IsPlain ? [] : samples)
                    box.U32(sample.Size);
            }
        );
        bool isWide = !isFragmented && _chunks.Exists(chunk => chunk.Offset > uint.MaxValue);
        box.FullBox(
            isWide ? "co64" : "stco",
            0,
            0,
            () =>
            {
                box.U32(isFragmented ? 0 : _chunks.Count);
                foreach ((long offset, _, _) in isFragmented ? [] : _chunks)
                {
                    if (isWide)
                        box.I64(offset);
                    else
                        box.U32(offset);
                }
            }
        );
    }

    private IEnumerable<(long Count, long Value)> Durations()
    {
        if (IsPlain)
        {
            yield return (_plainCount, 1);
            yield break;
        }

        for (int i = 1; i < _samples.Count; i++)
            yield return (1, _samples[i].DecodeTime - _samples[i - 1].DecodeTime);
        if (_samples.Count > 0)
            yield return (1, LastDuration);
    }

    // Tells values that repeat with how often they do.
    private static void WriteRuns(Mp4BoxWriter box, string type, IEnumerable<(long Count, long Value)> values) =>
        box.FullBox(
            type,
            0,
            0,
            () =>
            {
                int at = box.Length,
                    runs = 0;
                box.U32(0);
                (long count, long value) = (0, 0);
                foreach ((long more, long next) in values)
                {
                    if (count > 0 && next != value)
                        Add();
                    if (next != value)
                        count = 0;
                    (count, value) = (count + more, next);
                }

                if (count > 0)
                    Add();
                box.Patch(at, runs);

                void Add()
                {
                    box.U32(count);
                    box.U32(value);
                    runs++;
                }
            }
        );

    private static void WriteChunkRuns(Mp4BoxWriter box, List<(long Offset, int Samples, int Entry)> chunks)
    {
        int at = box.Length,
            runs = 0;
        box.U32(0);
        for (int i = 0; i < chunks.Count; i++)
        {
            if (i > 0 && chunks[i].Samples == chunks[i - 1].Samples && chunks[i].Entry == chunks[i - 1].Entry)
                continue;
            box.U32(i + 1);
            box.U32(chunks[i].Samples);
            box.U32(chunks[i].Entry);
            runs++;
        }

        box.Patch(at, runs);
    }

    /// <summary>Writes the box <c>traf</c> of the first samples that no fragment has yet.</summary>
    /// <returns>Where the place of their data has to be written, which is not known yet.</returns>
    internal int WriteFragment(Mp4BoxWriter box, int count)
    {
        const int FromFragment = 0x20000,
            WithOffset = 1,
            WithDuration = 0x100,
            WithSize = 0x200,
            WithFlags = 0x400,
            WithShift = 0x800;
        const long KeyFlags = 0x2000000,
            OtherFlags = 0x1010000;
        int place = 0;
        box.Box(
            "traf",
            () =>
            {
                box.FullBox("tfhd", 0, FromFragment, () => box.U32(Track.Id));
                box.FullBox("tfdt", 1, 0, () => box.I64(_samples[0].DecodeTime));
                box.FullBox(
                    "trun",
                    0,
                    WithOffset | WithDuration | WithSize | WithFlags | WithShift,
                    () =>
                    {
                        box.U32(count);
                        place = box.Length;
                        box.U32(0);
                        for (int i = 0; i < count; i++)
                        {
                            Sample sample = _samples[i];
                            box.U32(i + 1 < _samples.Count ? _samples[i + 1].DecodeTime - sample.DecodeTime : LastDuration);
                            box.U32(sample.Size);
                            box.U32(sample.IsKey ? KeyFlags : OtherFlags);
                            box.U32(sample.Shift);
                        }
                    }
                );
            }
        );
        return place;
    }
}
