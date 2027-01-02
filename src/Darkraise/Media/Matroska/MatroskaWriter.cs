using System.Buffers.Binary;
using Darkraise.Media.Codecs;

namespace Darkraise.Media.Matroska;

/// <summary>Writes Matroska files, and WebM files when the codecs are those of WebM (RFC 9559).</summary>
internal sealed class MatroskaWriter : MediaWriter
{
    private const int UnitNanoseconds = 1_000_000;
    private const int NanosecondsPerSecond = 1_000_000_000;

    // The table at the start tells where the others are. Its room is kept until that is known.
    private const int TableRoom = 80;
    private const int SizeLength = 8;

    private static readonly MediaTimeBase s_unit = MediaTimeBase.PerSecond(1000);
    private static readonly MediaTimeBase s_nanosecond = MediaTimeBase.PerSecond(NanosecondsPerSecond);

    private sealed class Track(MediaTrack track)
    {
        internal PacketSamples Samples { get; } = new(track);

        internal long First { get; set; } = long.MaxValue;

        /// <summary>By how much its times are written later, in nanoseconds.</summary>
        internal long Delay { get; set; }

        /// <summary>How long a picture lasts when its block does not say, in nanoseconds.</summary>
        internal long Frame { get; set; }

        internal bool HasPacket { get; set; }

        internal ReadOnlyMemory<byte> CodecData { get; set; } = track.CodecData;

        /// <summary>The layer of MPEG audio.</summary>
        internal int Layer { get; set; } = 3;

        internal List<long> Starts { get; } = [];
    }

    private readonly List<Track> _tracks = [];
    private readonly List<MediaPacket> _waiting = [];
    private readonly EbmlWriter _cluster = new();
    private readonly List<(long Time, int Track, long Cluster)> _cues = [];
    private readonly long _start;
    private long _position;
    private long _segment;
    private long _info;
    private long _duration;
    private long _tracksAt;
    private long _waitingBytes;
    private long _clusterTime = -1;
    private long _end;
    private bool _hasHead;

    private readonly bool _isWeb;

    internal MatroskaWriter(Stream output, bool isWeb)
        : base(MediaFormat.Matroska, output) => (_start, _isWeb) = (output.CanSeek ? output.Position : 0, isWeb);

    private protected override bool CanAdd(MediaTrack track) => !_isWeb || IsOfWeb(track);

    // What WebM allows of Matroska.
    internal static bool IsOfWeb(MediaTrack track) =>
        track.Codec
            is MediaCodecs.Vp8
                or MediaCodecs.Vp9
                or MediaCodecs.Av1
                or MediaCodecs.Opus
                or MediaCodecs.Vorbis
                or MediaCodecs.WebVtt;

    internal static bool CanHold(MediaTrack track) =>
        track.Codec switch
        {
            MediaCodecs.H264 or MediaCodecs.Hevc or MediaCodecs.Aac or MediaCodecs.Vorbis or MediaCodecs.Ass => !track
                .CodecData
                .IsEmpty,
            MediaCodecs.Opus => OpusConfig.IsHead(track.CodecData.Span),
            MediaCodecs.Flac => !FlacConfig.StreamInfoOf(track.CodecData.Span).IsEmpty,
            MediaCodecs.Alac => track.CodecData.Length >= 24,
            _ => CodecIdOf(track) is not null,
        };

    private protected override void OnTrackAdded(MediaTrack track) => _tracks.Add(new Track(track));

    private protected override void WriteNext(in MediaPacket packet)
    {
        const int MostWaiting = 4096,
            MostWaitingBytes = 1 << 24;
        if (_hasHead)
        {
            Put(packet);
            return;
        }

        // The head tells how much earlier than 0 a track begins, so that the first packets of all have to be seen.
        _waiting.Add(packet);
        _waitingBytes += packet.Data.Length;
        Track track = _tracks[packet.Track];
        track.First = Math.Min(track.First, packet.Time);
        if (!track.HasPacket && Tracks[packet.Track].Codec == MediaCodecs.Mp3)
            track.Layer = MpegAudioHeader.Read(packet.Data.Span)?.Layer ?? track.Layer;
        if (!track.HasPacket && track.CodecData.IsEmpty && Tracks[packet.Track].Codec == MediaCodecs.Av1)
            track.CodecData = Av1Config.Describe(packet.Data.Span)?.Data;
        track.HasPacket = true;
        track.Starts.Add(packet.Time);
        if (
            _waiting.Count >= MostWaiting
            || _waitingBytes >= MostWaitingBytes
            || (_tracks.TrueForAll(one => one.HasPacket) && _tracks.TrueForAll(IsMeasured))
        )
            Begin();
    }

    private bool IsMeasured(Track track) =>
        track.Starts.Count > DecodeTimes.MostDepth || Tracks[_tracks.IndexOf(track)].Kind != MediaKind.Video;

    private protected override void FinishAll()
    {
        if (!_hasHead)
            Begin();
        EndCluster();
        if (!Output.CanSeek)
            return;
        long cuesAt = _position;
        if (_cues.Count > 0)
        {
            var cues = new EbmlWriter();
            cues.Group(MatroskaIds.Cues, WriteCues);
            Put(cues.Written);
        }

        var table = new EbmlWriter();
        table.Group(
            MatroskaIds.SeekHead,
            all =>
            {
                Tell(all, MatroskaIds.Info, _info);
                Tell(all, MatroskaIds.Tracks, _tracksAt);
                if (_cues.Count > 0)
                    Tell(all, MatroskaIds.Cues, cuesAt);
            }
        );
        const uint Void = 0xEC;
        int left = TableRoom - table.Length - 2;
        table.Bytes(Void, new byte[left]);
        Rewrite(_segment, table.Written);
        var size = new EbmlWriter();
        size.Size(_position - _segment, SizeLength);
        Rewrite(_segment - SizeLength, size.Written);
        Span<byte> length = stackalloc byte[8];
        BinaryPrimitives.WriteDoubleBigEndian(length, _end);
        Rewrite(_duration, length);
        Output.Position = _start + _position;

        void Tell(EbmlWriter all, uint id, long at) =>
            all.Group(
                MatroskaIds.Seek,
                one =>
                {
                    Span<byte> name = stackalloc byte[4];
                    BinaryPrimitives.WriteUInt32BigEndian(name, id);
                    one.Bytes(MatroskaIds.SeekId, name);
                    one.Number(MatroskaIds.SeekPosition, at - _segment);
                }
            );
    }

    private void Rewrite(long at, ReadOnlySpan<byte> data)
    {
        Output.Position = _start + at;
        Output.Write(data);
    }

    private void Put(ReadOnlySpan<byte> data)
    {
        Output.Write(data);
        _position += data.Length;
    }

    private void WriteCues(EbmlWriter all)
    {
        foreach ((long time, int track, long cluster) in _cues)
        {
            all.Group(
                MatroskaIds.CuePoint,
                point =>
                {
                    point.Number(MatroskaIds.CueTime, time);
                    point.Group(
                        MatroskaIds.CueTrackPositions,
                        place =>
                        {
                            place.Number(MatroskaIds.CueTrack, track + 1);
                            place.Number(MatroskaIds.CueClusterPosition, cluster - _segment);
                        }
                    );
                }
            );
        }
    }

    private void Begin()
    {
        const uint Version = 0x4286,
            ReadVersion = 0x42F7,
            MostIdLength = 0x42F2,
            MostSizeLength = 0x42F3,
            TypeVersion = 0x4287,
            TypeReadVersion = 0x4285;
        for (int i = 0; i < _tracks.Count; i++)
        {
            Track track = _tracks[i];
            MediaTimeBase unit = Tracks[i].TimeBase;
            if (Tracks[i].Codec == MediaCodecs.Opus)
                track.Delay = MediaTimeBase.Scale(
                    OpusConfig.PreSkipOf(Tracks[i].CodecData.Span),
                    MediaTimeBase.PerSecond(OpusConfig.SampleRate),
                    s_nanosecond
                );
            if (track is { HasPacket: true, First: < 0 } && -MediaTimeBase.Scale(track.First, unit, s_nanosecond) is var delay)
            {
                // What Opus tells itself is the same time, but not rounded.
                if (delay - track.Delay > UnitNanoseconds)
                    track.Delay = delay;
            }

            track.Frame = FrameOf(track, Tracks[i]);
        }

        bool isWeb = Tracks.All(IsOfWeb);
        var head = new EbmlWriter();
        head.Group(
            MatroskaIds.Header,
            all =>
            {
                all.Number(Version, 1);
                all.Number(ReadVersion, 1);
                all.Number(MostIdLength, 4);
                all.Number(MostSizeLength, 8);
                all.Text(MatroskaIds.DocType, isWeb ? "webm" : "matroska");
                all.Number(TypeVersion, 4);
                all.Number(TypeReadVersion, 2);
            }
        );
        head.Head(MatroskaIds.Segment, 0);
        // The size that is not known, in the length of one that is written over it.
        Put(head.Written[..^1]);
        Put([1, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF]);
        _segment = _position;
        head.Clear();
        const uint Void = 0xEC;
        if (Output.CanSeek)
            head.Bytes(Void, new byte[TableRoom - 2]);
        _info = _position + head.Length;
        head.Group(
            MatroskaIds.Info,
            all =>
            {
                all.Number(MatroskaIds.TimestampScale, UnitNanoseconds);
                all.Text(MatroskaIds.MuxingApp, "Darkraise");
                all.Text(MatroskaIds.WritingApp, "Darkraise");
                if (Output.CanSeek)
                    all.Double(MatroskaIds.Duration, 0);
            }
        );
        _duration = _position + head.Length - 8;
        _tracksAt = _position + head.Length;
        head.Group(MatroskaIds.Tracks, WriteTracks);
        Put(head.Written);
        _hasHead = true;
        foreach (MediaPacket packet in _waiting)
            Put(packet);
        _waiting.Clear();
    }

    // How long most pictures last, by the times of the first ones, when all are as far apart.
    private static long FrameOf(Track track, MediaTrack own)
    {
        if (own.Kind != MediaKind.Video || track.Starts.Count < 2)
            return 0;
        // Those that are still to come are shown before the last ones.
        long[] starts = [.. track.Starts.Order()];
        int count = Math.Max(starts.Length - DecodeTimes.MostDepth, 2);
        long frame = MediaTimeBase.Scale(starts[count - 1] - starts[0], own.TimeBase, s_nanosecond) / (count - 1);
        for (int i = 1; i < count; i++)
        {
            long real = MediaTimeBase.Scale(starts[i] - starts[0], own.TimeBase, s_nanosecond);
            if (real - i * frame is < -UnitNanoseconds or > UnitNanoseconds)
                return 0;
        }

        return frame;
    }

    private void WriteTracks(EbmlWriter all)
    {
        const int Roll = 80_000_000;
        for (int i = 0; i < Tracks.Count; i++)
        {
            MediaTrack track = Tracks[i];
            Track own = _tracks[i];
            all.Group(
                MatroskaIds.TrackEntry,
                entry =>
                {
                    entry.Number(MatroskaIds.TrackNumber, track.Id);
                    entry.Number(MatroskaIds.TrackUid, track.Id);
                    entry.Number(
                        MatroskaIds.TrackType,
                        track.Kind switch
                        {
                            MediaKind.Video => 1,
                            MediaKind.Audio => 2,
                            _ => 17,
                        }
                    );
                    entry.Number(MatroskaIds.FlagDefault, track.IsDefault ? 1 : 0);
                    entry.Number(MatroskaIds.FlagLacing, 0);
                    if (own.Frame > 0)
                        entry.Number(MatroskaIds.DefaultDuration, own.Frame);
                    if (track.Name is { } name)
                        entry.Text(MatroskaIds.Name, name);
                    string language = track.Language ?? "und";
                    entry.Text(MatroskaIds.Language, language.Length == 3 ? language : "und");
                    if (language.Length != 3)
                        entry.Text(MatroskaIds.LanguageTag, language);
                    entry.Text(MatroskaIds.CodecId, track.Codec == MediaCodecs.Mp3 ? $"A_MPEG/L{own.Layer}" : CodecIdOf(track)!);
                    if (!own.CodecData.IsEmpty && track.Codec != MediaCodecs.Vp9)
                        entry.Bytes(MatroskaIds.CodecPrivate, own.CodecData.Span);
                    if (own.Delay > 0)
                        entry.Number(MatroskaIds.CodecDelay, own.Delay);
                    if (track.Codec == MediaCodecs.Opus)
                        entry.Number(MatroskaIds.SeekPreRoll, Roll);
                    if (track.Kind == MediaKind.Video)
                        entry.Group(MatroskaIds.Video, video => WriteVideo(video, track));
                    else if (track.Kind == MediaKind.Audio)
                        entry.Group(MatroskaIds.Audio, audio => WriteAudio(audio, track));
                }
            );
        }
    }

    private static void WriteVideo(EbmlWriter video, MediaTrack track)
    {
        video.Number(MatroskaIds.PixelWidth, Math.Max(track.Width, 1));
        video.Number(MatroskaIds.PixelHeight, Math.Max(track.Height, 1));
        if (track.Color is { } color)
        {
            video.Group(
                MatroskaIds.Color,
                colors =>
                {
                    colors.Number(MatroskaIds.ColorMatrix, color.Matrix);
                    colors.Number(MatroskaIds.ColorRange, color.IsFullRange ? 2 : 1);
                    colors.Number(MatroskaIds.ColorTransfer, color.Transfer);
                    colors.Number(MatroskaIds.ColorPrimaries, color.Primaries);
                }
            );
        }

        if (track.Rotation == 0)
            return;
        video.Group(
            MatroskaIds.Projection,
            projection =>
            {
                projection.Number(MatroskaIds.ProjectionType, 0);
                projection.Double(MatroskaIds.ProjectionRoll, track.Rotation > 180 ? 360 - track.Rotation : -track.Rotation);
            }
        );
    }

    private static void WriteAudio(EbmlWriter audio, MediaTrack track)
    {
        audio.Double(MatroskaIds.SamplingFrequency, Math.Max(track.SampleRate, 1));
        audio.Number(MatroskaIds.Channels, Math.Max(track.Channels, 1));
        if (track.BitsPerSample > 0)
            audio.Number(MatroskaIds.BitDepth, track.BitsPerSample);
    }

    private void Put(in MediaPacket packet)
    {
        const int MostClusterUnits = 5000,
            MostClusterBytes = 5_000_000,
            FarthestFromCluster = 30_000;
        MediaTrack track = Tracks[packet.Track];
        // WebM has the name and the place of a cue in two lines before its text.
        ReadOnlyMemory<byte> data =
            track.Codec == MediaCodecs.WebVtt ? (byte[])[(byte)'\n', (byte)'\n', .. packet.Data.Span] : packet.Data;
        Track own = _tracks[packet.Track];
        long time = Math.Max(ToUnits(MediaTimeBase.Scale(packet.Time, track.TimeBase, s_nanosecond) + own.Delay), 0),
            duration = MediaTimeBase.Scale(packet.Duration, track.TimeBase, s_unit);
        bool isVideoKey = track.Kind == MediaKind.Video && packet.IsKey,
            isLead = isVideoKey || Tracks.All(one => one.Kind != MediaKind.Video);
        if (
            _clusterTime < 0
            || (isVideoKey && _cluster.Length > 0)
            || (isLead && time - _clusterTime >= MostClusterUnits)
            || _cluster.Length >= MostClusterBytes
            || time - _clusterTime is < -FarthestFromCluster or > FarthestFromCluster
        )
        {
            EndCluster();
            _clusterTime = time;
            _cluster.Number(MatroskaIds.Timestamp, time);
            if (isLead)
                _cues.Add((time, packet.Track, _position));
        }

        int samples = own.Samples.Of(packet.Data.Span);
        long usual = own.Frame > 0 ? ToUnits(own.Frame)
            : track.SampleRate > 0 ? MediaTimeBase.Scale(samples, MediaTimeBase.PerSecond(track.SampleRate), s_unit)
            : 0,
            cut = packet.Cut > 0 ? packet.Cut
            : track.Codec == MediaCodecs.Opus && packet.Duration > 0
                ? MediaTimeBase.Scale(samples, MediaTimeBase.PerSecond(track.SampleRate), s_nanosecond)
                    - MediaTimeBase.Scale(packet.Duration, track.TimeBase, s_nanosecond)
            : 0;
        // The file does not last until a packet of which nothing is heard.
        if (packet is not { Cut: > 0, Duration: 0 })
            _end = Math.Max(_end, time + (duration > 0 || packet.Cut > 0 ? duration : usual) - ToUnits(own.Delay));
        var block = new EbmlWriter();
        block.Size(track.Id, track.Id < 127 ? 1 : 2);
        Span<byte> relative = stackalloc byte[2];
        BinaryPrimitives.WriteInt16BigEndian(relative, (short)(time - _clusterTime));
        block.Raw(relative);
        bool isLong = track.Kind == MediaKind.Text || (duration > 0 && duration - usual is < -1 or > 1);
        // Rounded times seem to cut a little off where nothing is.
        bool isExact = packet.Cut > 0 || track.HasExactTimes || track.TimeBase == MediaTimeBase.PerSecond(track.SampleRate),
            isCut = cut > (isExact ? 0 : UnitNanoseconds);
        if (!isLong && !isCut)
        {
            const int Key = 0x80;
            block.Raw([(byte)(packet.IsKey ? Key : 0)]);
            _cluster.Head(MatroskaIds.SimpleBlock, block.Length + data.Length);
            _cluster.Raw(block.Written);
            _cluster.Raw(data.Span);
            return;
        }

        block.Raw([0]);
        block.Raw(data.Span);
        bool isKey = packet.IsKey;
        _cluster.Group(
            MatroskaIds.BlockGroup,
            group =>
            {
                group.Bytes(MatroskaIds.Block, block.Written);
                if (isLong)
                    group.Number(MatroskaIds.BlockDuration, duration);
                if (!isKey)
                    group.SignedNumber(MatroskaIds.ReferenceBlock, -Math.Max(usual, 1));
                if (isCut)
                    group.SignedNumber(MatroskaIds.DiscardPadding, cut);
            }
        );
    }

    private void EndCluster()
    {
        if (_cluster.Length == 0)
            return;
        var head = new EbmlWriter();
        head.Head(MatroskaIds.Cluster, _cluster.Length);
        Put(head.Written);
        Put(_cluster.Written);
        _cluster.Clear();
        _clusterTime = -1;
    }

    private static long ToUnits(long nanoseconds) => MediaTimeBase.Scale(nanoseconds, s_nanosecond, s_unit);

    private static string? CodecIdOf(MediaTrack track) =>
        track.Codec switch
        {
            MediaCodecs.H264 => "V_MPEG4/ISO/AVC",
            MediaCodecs.Hevc => "V_MPEGH/ISO/HEVC",
            MediaCodecs.Av1 => "V_AV1",
            MediaCodecs.Vp8 => "V_VP8",
            MediaCodecs.Vp9 => "V_VP9",
            MediaCodecs.Mpeg4 => "V_MPEG4/ISO/ASP",
            MediaCodecs.Mpeg2 => "V_MPEG2",
            MediaCodecs.MotionJpeg => "V_MJPEG",
            MediaCodecs.Aac => "A_AAC",
            MediaCodecs.Mp3 => "A_MPEG/L3",
            MediaCodecs.Opus => "A_OPUS",
            MediaCodecs.Vorbis => "A_VORBIS",
            MediaCodecs.Flac => "A_FLAC",
            MediaCodecs.Alac => "A_ALAC",
            MediaCodecs.Ac3 => "A_AC3",
            MediaCodecs.Eac3 => "A_EAC3",
            MediaCodecs.PcmLittleEndian => "A_PCM/INT/LIT",
            MediaCodecs.PcmBigEndian => "A_PCM/INT/BIG",
            MediaCodecs.PcmFloat => "A_PCM/FLOAT/IEEE",
            MediaCodecs.SubRip => "S_TEXT/UTF8",
            MediaCodecs.Ass => "S_TEXT/ASS",
            MediaCodecs.WebVtt => "D_WEBVTT/SUBTITLES",
            _ => null,
        };
}
