using System.Buffers.Binary;
using Darkraise.Media.Codecs;

namespace Darkraise.Media.Mp4;

/// <summary>Writes MP4 files, in one piece or in fragments (ISO/IEC 14496-12).</summary>
internal sealed class Mp4Writer : MediaWriter
{
    private const int MovieScale = 1000;

    // About what is kept of a packet beside its data.
    private const int PacketBytes = 128;

    private readonly bool _isFragmented;
    private readonly TimeSpan _fragmentDuration;
    private readonly List<Mp4TrackWriter> _tracks = [];
    private readonly List<List<ReadOnlyMemory<byte>>> _data = [];
    private readonly long _start;
    private long _position;
    private long _dataStart = -1;

    // The packets of a track that were written since one of another was.
    private int _chunkTrack = -1;
    private long _chunkOffset;
    private int _chunkSamples;

    private int _lead = -1;
    private int _sequence;
    private bool _hasHead;
    private long _waitingBytes;

    internal Mp4Writer(Stream output, MediaWriteOptions options)
        : base(MediaFormat.Mp4, output)
    {
        (_isFragmented, _fragmentDuration) = (options.IsFragmented, options.FragmentDuration);
        _start = output.CanSeek ? output.Position : 0;
    }

    internal static bool CanHold(MediaTrack track) =>
        track.Codec switch
        {
            MediaCodecs.H264 or MediaCodecs.Hevc or MediaCodecs.Mpeg4 or MediaCodecs.Aac or MediaCodecs.Vorbis => !track
                .CodecData
                .IsEmpty,
            MediaCodecs.Opus => OpusConfig.IsHead(track.CodecData.Span),
            MediaCodecs.Flac => !FlacConfig.StreamInfoOf(track.CodecData.Span).IsEmpty,
            MediaCodecs.Alac => track.CodecData.Length >= 24,
            MediaCodecs.PcmLittleEndian or MediaCodecs.PcmBigEndian or MediaCodecs.PcmFloat => track
                is { BitsPerSample: >= 16, Channels: > 0, SampleRate: > 0 },
            MediaCodecs.Av1
            or MediaCodecs.Vp8
            or MediaCodecs.Vp9
            or MediaCodecs.Mpeg2
            or MediaCodecs.MotionJpeg
            or MediaCodecs.Mp3
            or MediaCodecs.Ac3
            or MediaCodecs.Eac3
            or MediaCodecs.TimedText
            or MediaCodecs.WebVtt => true,
            _ => false,
        };

    // Each moment of uncompressed sound would need a place in the table of a fragment.
    private protected override bool CanAdd(MediaTrack track) =>
        !_isFragmented || !track.Codec.StartsWith("pcm", StringComparison.Ordinal);

    private protected override bool TryChange(int track, ReadOnlyMemory<byte> codecData)
    {
        if (_isFragmented)
            return false;
        EndChunk();
        _chunkTrack = -1;
        return _tracks[track].TryChange(codecData);
    }

    private protected override void OnTrackAdded(MediaTrack track)
    {
        _tracks.Add(new Mp4TrackWriter(track, _isFragmented));
        _data.Add([]);
        if (_lead < 0 || (Tracks[_lead].Kind != MediaKind.Video && track.Kind == MediaKind.Video))
            _lead = track.Index;
    }

    private protected override void WriteNext(in MediaPacket packet)
    {
        Mp4TrackWriter track = _tracks[packet.Track];
        if (track.Track.Codec is not (MediaCodecs.WebVtt or MediaCodecs.TimedText))
        {
            Add(track, packet, packet.Data);
            return;
        }

        // A sample lasts until the next, so an empty one stands between two that do not touch.
        long end = track.DecodeEnd + track.First,
            time = packet.Time * track.Track.TimeBase.Numerator;
        if (track.IsBegun && time > end)
        {
            long from = end / track.Track.TimeBase.Numerator;
            byte[] empty = track.Track.Codec == MediaCodecs.WebVtt ? [0, 0, 0, 8, .. "vtte"u8] : [0, 0];
            Add(track, new MediaPacket(packet.Track, from, from, packet.Time - from, true, empty), empty);
        }

        if (track.Track.Codec == MediaCodecs.TimedText)
        {
            Add(track, packet, packet.Data);
            return;
        }

        var cue = new Mp4BoxWriter();
        byte[] text = packet.Data.ToArray();
        cue.Box("vttc", () => cue.Box("payl", () => cue.Bytes(text)));
        Add(track, packet, cue.ToArray());
    }

    private void Add(Mp4TrackWriter track, in MediaPacket packet, ReadOnlyMemory<byte> data)
    {
        if (_isFragmented)
        {
            if (!track.TryAdd(packet, data.Length))
                return;
            bool isFull = IsFull(packet) && !IsWaiting();
            _data[packet.Track].Add(data);
            _waitingBytes += PacketBytes + data.Length;
            if (isFull)
                WriteFragment(false);
            return;
        }

        if (_dataStart < 0)
            BeginData();
        if (!track.TryAdd(packet, data.Length))
            return;
        if (_chunkTrack != packet.Track)
        {
            EndChunk();
            (_chunkTrack, _chunkOffset, _chunkSamples) = (packet.Track, _position, 0);
        }

        _chunkSamples++;
        Put(data.Span);
    }

    private protected override void FinishAll()
    {
        if (_isFragmented)
        {
            WriteFragment(true);
            return;
        }

        if (_dataStart < 0)
            BeginData();
        EndChunk();
        long end = _position;
        Put(MakeMovie());
        Span<byte> size = stackalloc byte[8];
        BinaryPrimitives.WriteInt64BigEndian(size, end - _dataStart);
        Output.Position = _start + _dataStart + 8;
        Output.Write(size);
        Output.Position = _start + _position;
    }

    private void Put(ReadOnlySpan<byte> data)
    {
        Output.Write(data);
        _position += data.Length;
    }

    private void BeginData()
    {
        WriteType();
        _dataStart = _position;
        // The size stands in 8 bytes, and is known at the end.
        Put([0, 0, 0, 1, (byte)'m', (byte)'d', (byte)'a', (byte)'t', 0, 0, 0, 0, 0, 0, 0, 0]);
    }

    private void WriteType()
    {
        const int Minor = 0x200;
        var box = new Mp4BoxWriter();
        box.Box(
            "ftyp",
            () =>
            {
                box.Text(_isFragmented ? "iso6" : "isom");
                box.U32(Minor);
                box.Text("isomiso6mp41");
            }
        );
        Put(box.ToArray());
    }

    private void EndChunk()
    {
        if (_chunkTrack >= 0)
            _tracks[_chunkTrack].AddChunk(_chunkOffset, _chunkSamples, _position - _chunkOffset);
    }

    private byte[] MakeMovie()
    {
        var box = new Mp4BoxWriter();
        // Sound alone tells its length to the sample.
        int scale = _tracks.All(track => track.Track.HasExactTimes && track.Scale == _tracks[0].Scale)
            ? (int)_tracks[0].Scale
            : MovieScale;
        long length = _isFragmented
            ? 0
            : _tracks.Max(track =>
                MediaTimeBase.Scale(track.End, MediaTimeBase.PerSecond(track.Scale), MediaTimeBase.PerSecond(scale))
            );
        box.Box(
            "moov",
            () =>
            {
                box.FullBox(
                    "mvhd",
                    1,
                    0,
                    () =>
                    {
                        const int Speed = 0x10000,
                            Volume = 0x100;
                        box.Zeros(16);
                        box.U32(scale);
                        box.I64(length);
                        box.U32(Speed);
                        box.U16(Volume);
                        box.Zeros(10);
                        Mp4TrackWriter.WriteMatrix(box, 0);
                        box.Zeros(24);
                        box.U32(_tracks.Count + 1);
                    }
                );
                foreach (Mp4TrackWriter track in _tracks)
                    track.Write(box, scale, _isFragmented);
                if (_isFragmented)
                    box.Box("mvex", () => WriteDefaults(box));
            }
        );
        return box.ToArray();
    }

    private void WriteDefaults(Mp4BoxWriter box)
    {
        foreach (Mp4TrackWriter track in _tracks)
        {
            box.FullBox(
                "trex",
                0,
                0,
                () =>
                {
                    box.U32(track.Track.Id);
                    box.U32(1);
                    box.Zeros(12);
                }
            );
        }
    }

    private bool IsFull(in MediaPacket packet)
    {
        Mp4TrackWriter lead = _tracks[_lead];
        return packet.Track == _lead
            && packet.IsKey
            && lead.Samples.Count > 1
            && MediaTimeBase.PerSecond(lead.Scale).ToTimeSpan(lead.Samples[^1].DecodeTime - lead.Samples[0].DecodeTime)
                >= _fragmentDuration;
    }

    // The head tells what a decoder of each track needs, which can be known only from its first packet. Only so many others wait.
    private bool IsWaiting()
    {
        const int MostWaiting = 1 << 25;
        return !_hasHead && _waitingBytes < MostWaiting && _tracks.Exists(track => track.IsUnknown);
    }

    /// <summary>What a decoder of a track needs, also when only its first packet told it.</summary>
    internal ReadOnlyMemory<byte> CodecDataOf(int track) => _tracks[track].CodecData;

    /// <summary>Writes what stands before all fragments, if it has not been written.</summary>
    internal void WriteHead()
    {
        if (_hasHead)
            return;
        WriteType();
        Put(MakeMovie());
        _hasHead = true;
    }

    /// <summary>Writes the packets that wait as a fragment.</summary>
    /// <param name="isLast">
    /// Whether no others follow. Otherwise the newest picture of a video and the newest packet of the track that fragments go by wait
    /// on, because only the next one tells how long it is until that is decoded, which has to add up to the start of its fragment.
    /// </param>
    internal void WriteFragment(bool isLast)
    {
        _waitingBytes = 0;
        WriteHead();

        Mp4TrackWriter[] tracks = [.. _tracks.Where(track => CountOf(track) > 0)];
        if (tracks.Length == 0)
            return;
        var box = new Mp4BoxWriter();
        var places = new List<int>();
        box.Box(
            "moof",
            () =>
            {
                box.FullBox("mfhd", 0, 0, () => box.U32(++_sequence));
                foreach (Mp4TrackWriter track in tracks)
                    places.Add(track.WriteFragment(box, CountOf(track)));
            }
        );
        const int BoxHead = 8;
        long at = box.Length + BoxHead;
        for (int i = 0; i < tracks.Length; i++)
        {
            box.Patch(places[i], checked((int)at));
            at += _data[tracks[i].Track.Index].Take(CountOf(tracks[i])).Sum(data => (long)data.Length);
        }

        Put(box.ToArray());
        Span<byte> head = stackalloc byte[BoxHead];
        BinaryPrimitives.WriteUInt32BigEndian(head, checked((uint)(at - box.Length)));
        "mdat"u8.CopyTo(head[4..]);
        Put(head);
        foreach (Mp4TrackWriter track in tracks)
        {
            List<ReadOnlyMemory<byte>> all = _data[track.Track.Index];
            int count = CountOf(track);
            foreach (ReadOnlyMemory<byte> data in all.Take(count))
                Put(data.Span);
            all.RemoveRange(0, count);
            track.Forget(count);
        }

        // Sound and texts last as long as they say, and the next can stand behind a pause, which a fragment may leave out.
        int CountOf(Mp4TrackWriter track) =>
            isLast || track.Track.Kind != MediaKind.Video && track.Track.Index != _lead
                ? track.Samples.Count
                : track.Samples.Count - 1;
    }
}
