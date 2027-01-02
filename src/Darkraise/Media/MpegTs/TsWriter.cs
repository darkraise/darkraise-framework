using System.Buffers;
using System.Buffers.Binary;
using Darkraise.Media.Codecs;

namespace Darkraise.Media.MpegTs;

/// <summary>Writes MPEG transport streams with one program (ISO/IEC 13818-1).</summary>
internal sealed class TsWriter(Stream output) : MediaWriter(MediaFormat.MpegTs, output)
{
    private const int PacketBytes = TsDemuxer.PacketBytes;
    private const int ProgramPid = 0x1000;
    private const int FirstPid = 0x100;
    private const int StreamHead = 5;

    // Times begin this much later than 0, so that those a little before it have room, and the clock runs before them.
    internal const long Lead = 126_000;
    private const long ClockLead = 63_000;
    private const long Wrap = 1L << 33;

    private static readonly MediaTimeBase s_unit = MediaTimeBase.PerSecond(TsStream.UnitsPerSecond);

    private sealed class Track
    {
        internal SampleClock? Clock { get; init; }

        internal int Counter { get; set; } = -1;

        internal int LengthSize { get; set; }

        internal List<byte[]> Sets { get; set; } = [];

        internal ReadOnlyMemory<byte> CodecData { get; set; }

        // Frames of sound that wait to be written in one piece.
        internal ArrayBufferWriter<byte> Waiting { get; } = new();

        internal long WaitingTime { get; set; }

        internal bool HasTrim { get; set; }

        internal long LastDecodeTime { get; set; } = long.MinValue;
    }

    private readonly List<Track> _tracks = [];
    private readonly byte[] _packet = new byte[PacketBytes];
    private int _tableCounter = -1;
    private int _programCounter = -1;
    private long _tablesTime = long.MinValue;
    private int _clockTrack = -1;
    private long _lastClock = long.MinValue;
    private long _clockBytes;
    private long _bytes;

    internal static bool CanHold(MediaTrack track) =>
        track.Codec switch
        {
            MediaCodecs.H264 or MediaCodecs.Hevc or MediaCodecs.Mpeg4 => !track.CodecData.IsEmpty,
            MediaCodecs.Aac => AdtsHeader.Write(track.CodecData.Span, 1) is not null,
            MediaCodecs.Opus => OpusConfig.IsHead(track.CodecData.Span) && track.Channels is > 0 and <= 8,
            MediaCodecs.Mpeg2 or MediaCodecs.Mp3 or MediaCodecs.Ac3 or MediaCodecs.Eac3 => true,
            _ => false,
        };

    // The table of the program has to fit into one part.
    private protected override bool CanAdd(MediaTrack track)
    {
        const int MostBytes = 1000;
        return Tracks.Append(track).Sum(one => StreamHead + DescriptorsOf(one).Length) <= MostBytes;
    }

    private protected override bool TryChange(int track, ReadOnlyMemory<byte> codecData)
    {
        MediaTrack changed = Tracks[track] with { CodecData = codecData };
        if (!CanHold(changed) || (changed.Codec == MediaCodecs.Opus && OpusConfig.ChannelsOf(codecData.Span) != changed.Channels))
            return false;
        EndSound(track);
        Prepare(_tracks[track], changed);
        return true;
    }

    private static void Prepare(Track own, MediaTrack track)
    {
        ReadOnlySpan<byte> data = track.CodecData.Span;
        own.CodecData = track.CodecData;
        own.LengthSize = track.Codec switch
        {
            MediaCodecs.H264 => H264Config.LengthSizeOf(data),
            MediaCodecs.Hevc => HevcConfig.LengthSizeOf(data),
            _ => 0,
        };
        own.Sets = track.Codec switch
        {
            MediaCodecs.H264 => H264Config.SetsOf(data),
            MediaCodecs.Hevc => HevcConfig.SetsOf(data),
            _ => [],
        };
    }

    private protected override void OnTrackAdded(MediaTrack track)
    {
        var own = new Track { Clock = track.Kind == MediaKind.Audio && track.SampleRate > 0 ? new SampleClock(track) : null };
        Prepare(own, track);
        _tracks.Add(own);
        if (_clockTrack < 0 || (Tracks[_clockTrack].Kind != MediaKind.Video && track.Kind == MediaKind.Video))
            _clockTrack = track.Index;
    }

    private protected override void WriteNext(in MediaPacket packet)
    {
        MediaTrack track = Tracks[packet.Track];
        Track own = _tracks[packet.Track];
        long time,
            decoded,
            unheard = 0;
        if (own.Clock is { } clock)
        {
            (long start, long heard) = clock.Next(packet);
            time = MediaTimeBase.Scale(start, MediaTimeBase.PerSecond(track.SampleRate), s_unit);
            decoded = time;
            // Of other sound the stream cannot tell that it is not heard.
            if (clock.IsUnheard && track.Codec != MediaCodecs.Opus)
                return;
            // A duration of 0 is mostly one that is not known.
            if (track.Codec == MediaCodecs.Opus && (heard > 0 || clock.IsUnheard))
                unheard = Math.Max(OpusConfig.SamplesOf(packet.Data.Span) - heard, 0);
        }
        else
        {
            time = MediaTimeBase.Scale(packet.Time, track.TimeBase, s_unit);
            decoded = MediaTimeBase.Scale(packet.DecodeTime, track.TimeBase, s_unit);
        }

        if (decoded > time)
            throw new ArgumentException("A packet is decoded after it is shown.", nameof(packet));
        if (decoded < own.LastDecodeTime)
            throw new ArgumentException("A packet is decoded before the one that was written last.", nameof(packet));
        own.LastDecodeTime = decoded;
        if (track.Kind == MediaKind.Audio)
        {
            AddSound(packet.Track, time, (int)unheard, packet.Data.Span);
            return;
        }

        for (int i = 0; i < _tracks.Count; i++)
            EndSound(i);
        byte[] data = track.Codec switch
        {
            MediaCodecs.H264 or MediaCodecs.Hevc => ToStream(
                packet.Data.Span,
                track.Codec == MediaCodecs.Hevc,
                own,
                packet.IsKey
            ),
            MediaCodecs.Mpeg4 when packet.IsKey && !packet.Data.Span.StartsWith(own.CodecData.Span) =>
            [
                .. own.CodecData.Span,
                .. packet.Data.Span,
            ],
            _ => packet.Data.ToArray(),
        };
        WritePiece(packet.Track, time, decoded, data, packet.IsKey);
    }

    /// <summary>Begins a part that is read without those before it: the tables come first.</summary>
    internal void BeginSegment() => _tablesTime = long.MinValue;

    /// <summary>Writes what waits.</summary>
    internal void EndSegment()
    {
        for (int i = 0; i < _tracks.Count; i++)
            EndSound(i);
    }

    private protected override void FinishAll()
    {
        EndSegment();
        if (_tableCounter < 0)
            WriteTables(0);
    }

    private void AddSound(int index, long time, int unheard, ReadOnlySpan<byte> data)
    {
        const int MostBytes = 2800,
            MostUnits = TsStream.UnitsPerSecond / 10;
        Track own = _tracks[index];
        MediaTrack track = Tracks[index];
        if (own.Waiting.WrittenCount + data.Length > MostBytes || time - own.WaitingTime > MostUnits)
            EndSound(index);
        if (own.Waiting.WrittenCount == 0)
            own.WaitingTime = time;
        if (track.Codec == MediaCodecs.Aac)
        {
            own.Waiting.Write(
                AdtsHeader.Write(own.CodecData.Span, data.Length)
                    ?? throw new ArgumentException("A packet of AAC is too long for a transport stream.", nameof(data))
            );
        }
        else if (track.Codec == MediaCodecs.Opus)
        {
            const int MostTrim = 0x1FFF,
                Early = 0x10,
                Late = 8;
            // What is not heard is told once.
            long early = own.HasTrim ? 0 : Math.Max(-time, 0) * OpusConfig.SampleRate / TsStream.UnitsPerSecond;
            int trim = (int)Math.Min(early, MostTrim);
            own.HasTrim = true;
            own.Waiting.Write<byte>([0x7F, (byte)(0xE0 | (trim > 0 ? Early : 0) | (unheard > 0 ? Late : 0))]);
            int left = data.Length;
            for (; left >= 255; left -= 255)
                own.Waiting.Write<byte>([255]);
            own.Waiting.Write<byte>([(byte)left]);
            if (trim > 0)
                own.Waiting.Write<byte>([(byte)(trim >> 8), (byte)trim]);
            if (unheard > 0)
                own.Waiting.Write<byte>([(byte)(unheard >> 8), (byte)unheard]);
        }

        own.Waiting.Write(data);
    }

    private void EndSound(int index)
    {
        Track own = _tracks[index];
        if (own.Waiting.WrittenCount == 0)
            return;
        WritePiece(index, own.WaitingTime, own.WaitingTime, own.Waiting.WrittenSpan, true);
        own.Waiting.ResetWrittenCount();
    }

    // Units behind start codes, with a mark before each picture and the sets before those that decoding can begin with.
    private static byte[] ToStream(ReadOnlySpan<byte> packet, bool isHevc, Track track, bool isKey)
    {
        List<Range> units =
            NalUnits.Split(packet, track.LengthSize)
            ?? throw new ArgumentException("The data of a packet of video is not that of its codec.", nameof(packet));
        var stream = new ArrayBufferWriter<byte>(packet.Length + 64);
        stream.Write<byte>(isHevc ? [0, 0, 0, 1, HevcConfig.Delimiter << 1, 1, 0x50] : [0, 0, 0, 1, H264Config.Delimiter, 0xF0]);
        bool hasSets = false;
        foreach (Range unit in units)
        {
            if (packet[unit].IsEmpty)
                continue;
            byte first = packet[unit][0];
            hasSets |= isHevc
                ? HevcConfig.KindOf(first) == HevcConfig.SequenceSet
                : H264Config.KindOf(first) == H264Config.SequenceSet;
        }

        if (isKey && !hasSets)
        {
            foreach (byte[] set in track.Sets)
                Add(stream, set);
        }

        foreach (Range unit in units)
        {
            ReadOnlySpan<byte> one = packet[unit];
            bool isMark =
                one.IsEmpty
                || (
                    isHevc ? HevcConfig.KindOf(one[0]) == HevcConfig.Delimiter : H264Config.KindOf(one[0]) == H264Config.Delimiter
                );
            if (!isMark)
                Add(stream, one);
        }

        return stream.WrittenSpan.ToArray();

        static void Add(ArrayBufferWriter<byte> stream, ReadOnlySpan<byte> unit)
        {
            stream.Write<byte>([0, 0, 0, 1]);
            stream.Write(unit);
        }
    }

    private void WritePiece(int index, long time, long decoded, ReadOnlySpan<byte> data, bool isKey)
    {
        const int TablesEvery = TsStream.UnitsPerSecond / 10,
            HeadLength = 9,
            TimeLength = 5;
        const byte PrivateStream = 0xBD,
            VideoStream = 0xE0,
            AudioStream = 0xC0;
        MediaTrack track = Tracks[index];
        Track own = _tracks[index];
        if (decoded - _tablesTime >= TablesEvery || _tablesTime == long.MinValue || (isKey && track.Kind == MediaKind.Video))
            WriteTables(decoded);
        bool hasBoth = decoded != time;
        int times = hasBoth ? 2 * TimeLength : TimeLength;
        var piece = new ArrayBufferWriter<byte>(HeadLength + times + data.Length);
        byte kind = track.Codec switch
        {
            MediaCodecs.Opus or MediaCodecs.Ac3 or MediaCodecs.Eac3 => PrivateStream,
            _ => track.Kind == MediaKind.Video ? VideoStream : AudioStream,
        };
        int length = 3 + times + data.Length;
        if (length > ushort.MaxValue)
            length = 0;
        piece.Write<byte>([0, 0, 1, kind, (byte)(length >> 8), (byte)length, 0x84, (byte)(hasBoth ? 0xC0 : 0x80), (byte)times]);
        WriteTime(piece, hasBoth ? 3 : 2, time);
        if (hasBoth)
            WriteTime(piece, 1, decoded);
        piece.Write(data);
        _bytes += data.Length;
        WriteClocks(decoded + Lead - ClockLead, index == _clockTrack);
        long? clock = index == _clockTrack ? _lastClock : null;
        ReadOnlySpan<byte> rest = piece.WrittenSpan;
        for (bool isFirst = true; !rest.IsEmpty; isFirst = false)
        {
            own.Counter = (own.Counter + 1) & 15;
            rest = rest[WritePacket(FirstPid + index, own.Counter, rest, isFirst, isFirst ? clock : null, isFirst && isKey)..];
        }
    }

    // The clock is told at least every tenth of a second (2.7.2), in packets of its own where no other packet of its stream is.
    private void WriteClocks(long now, bool isTold)
    {
        const long Every = TsStream.UnitsPerSecond / 11,
            Longest = 10 * TsStream.UnitsPerSecond,
            MostBytes = 1 << 24;
        if (_lastClock != long.MinValue && now > _lastClock)
        {
            // Over a long time without anything it is told only near the end.
            if (now - _lastClock > Longest)
                _lastClock = now - Longest;
            // Nor when a file would have much more of it than of anything else.
            if (_clockBytes > MostBytes + 8 * _bytes)
                _lastClock = now;
            while (now - _lastClock > Every)
            {
                _lastClock += Every;
                WritePacket(FirstPid + _clockTrack, _tracks[_clockTrack].Counter, [], false, _lastClock, false);
                _clockBytes += PacketBytes;
            }
        }

        if (isTold)
            _lastClock = Math.Max(_lastClock, now);
    }

    private static void WriteTime(ArrayBufferWriter<byte> piece, int mark, long time)
    {
        time = (time + Lead) & (Wrap - 1);
        piece.Write<byte>([
            (byte)(mark << 4 | (int)(time >> 30) << 1 | 1),
            (byte)(time >> 22),
            (byte)(time >> 14 | 1),
            (byte)(time >> 7),
            (byte)(time << 1 | 1),
        ]);
    }

    // Writes a packet and tells how much of the data it holds.
    private int WritePacket(int pid, int counter, ReadOnlySpan<byte> data, bool isStart, long? clock, bool isKey)
    {
        const int Head = 4,
            ClockLength = 6;
        int extra = clock is not null ? 2 + ClockLength
            : isKey ? 2
            : 0,
            count = Math.Min(data.Length, PacketBytes - Head - extra);
        // What is left is filled before the data.
        extra = PacketBytes - Head - count;
        _packet[0] = TsDemuxer.Sync;
        _packet[1] = (byte)((isStart ? 0x40 : 0) | pid >> 8);
        _packet[2] = (byte)pid;
        // Packets without data do not count on.
        _packet[3] = (byte)(
            (
                count == 0 ? 0x20
                : extra > 0 ? 0x30
                : 0x10
            )
            | counter & 15
        );
        if (extra > 0)
        {
            _packet[Head] = (byte)(extra - 1);
            Span<byte> field = _packet.AsSpan(Head + 1, extra - 1);
            field.Fill(0xFF);
            if (!field.IsEmpty)
                field[0] = (byte)((isKey ? 0x40 : 0) | (clock is not null ? 0x10 : 0));
            if (clock is { } now)
            {
                now &= Wrap - 1;
                field[1] = (byte)(now >> 25);
                field[2] = (byte)(now >> 17);
                field[3] = (byte)(now >> 9);
                field[4] = (byte)(now >> 1);
                field[5] = (byte)((now & 1) << 7 | 0x7E);
                field[6] = 0;
            }
        }

        data[..count].CopyTo(_packet.AsSpan(PacketBytes - count));
        Output.Write(_packet);
        return count;
    }

    private void WriteTables(long time)
    {
        _tablesTime = time;
        _tableCounter = (_tableCounter + 1) & 15;
        _programCounter = (_programCounter + 1) & 15;
        WriteTable(0, _tableCounter, 0, [0, 1, 0xE0 | ProgramPid >> 8, ProgramPid & 0xFF]);
        int clock = FirstPid + _clockTrack;
        List<byte> program = [(byte)(0xE0 | clock >> 8), (byte)clock, 0xF0, 0];
        for (int i = 0; i < Tracks.Count; i++)
        {
            byte[] descriptors = DescriptorsOf(Tracks[i]);
            int pid = FirstPid + i;
            program.AddRange([
                Tracks[i].Codec switch
                {
                    MediaCodecs.Mpeg2 => 2,
                    // The rates below those of MPEG-1 are of ISO/IEC 13818-3.
                    MediaCodecs.Mp3 => Tracks[i].SampleRate is > 0 and < 32_000 ? (byte)4 : (byte)3,
                    MediaCodecs.Aac => 0x0F,
                    MediaCodecs.Mpeg4 => 0x10,
                    MediaCodecs.H264 => 0x1B,
                    MediaCodecs.Hevc => 0x24,
                    MediaCodecs.Ac3 => 0x81,
                    MediaCodecs.Eac3 => 0x87,
                    _ => 6,
                },
                (byte)(0xE0 | pid >> 8),
                (byte)pid,
                0xF0,
                (byte)descriptors.Length,
                .. descriptors,
            ]);
        }

        WriteTable(ProgramPid, _programCounter, 2, [.. program]);
    }

    private static byte[] DescriptorsOf(MediaTrack track)
    {
        const byte Registration = 5,
            Language = 0x0A,
            Extension = 0x7F,
            OpusExtension = 0x80;
        List<byte> all = [];
        if (track.Language is { Length: 3 } language)
            all.AddRange([Language, 4, (byte)language[0], (byte)language[1], (byte)language[2], 0]);
        ReadOnlySpan<byte> name = track.Codec switch
        {
            MediaCodecs.Hevc => "HEVC"u8,
            MediaCodecs.Ac3 => "AC-3"u8,
            MediaCodecs.Eac3 => "EAC3"u8,
            MediaCodecs.Opus => "Opus"u8,
            _ => [],
        };
        if (!name.IsEmpty)
            all.AddRange([Registration, 4, .. name]);
        if (track.Codec == MediaCodecs.Opus)
            all.AddRange([Extension, 2, OpusExtension, (byte)track.Channels]);
        return [.. all];
    }

    private void WriteTable(int pid, int counter, byte kind, byte[] content)
    {
        const int Head = 8,
            CheckLength = 4;
        int length = content.Length + Head - 3 + CheckLength;
        byte[] table = [0, kind, (byte)(0xB0 | length >> 8), (byte)length, 0, 1, 0xC1, 0, 0, .. content, 0, 0, 0, 0];
        BinaryPrimitives.WriteUInt32BigEndian(
            table.AsSpan(table.Length - CheckLength),
            TsSections.Checksum(table.AsSpan(1..^CheckLength))
        );
        ReadOnlySpan<byte> rest = table;
        byte[] filled = new byte[PacketBytes - 4];
        for (bool isStart = true; !rest.IsEmpty; isStart = false)
        {
            // Tables are filled behind, not before.
            filled.AsSpan().Fill(0xFF);
            int count = Math.Min(rest.Length, filled.Length);
            rest[..count].CopyTo(filled);
            WritePacket(pid, counter, filled, isStart, null, false);
            rest = rest[count..];
            if (rest.IsEmpty)
                break;
            counter = (counter + 1) & 15;
            if (pid == 0)
                _tableCounter = counter;
            else
                _programCounter = counter;
        }
    }
}
