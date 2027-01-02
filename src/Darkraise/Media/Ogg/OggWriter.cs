using System.Buffers.Binary;
using Darkraise.Media.Codecs;

namespace Darkraise.Media.Ogg;

/// <summary>Writes Ogg files with Opus, Vorbis or FLAC (RFC 3533, RFC 7845).</summary>
internal sealed class OggWriter(Stream output) : MediaWriter(MediaFormat.Ogg, output)
{
    private const int MostParts = 255;

    private sealed class Track(MediaTrack track, int serial, bool isNext)
    {
        internal MediaTrack Description => track;

        internal int Serial => serial;

        /// <summary>When the first packet begins; null while it is not known.</summary>
        internal long? Start { get; set; } =
            isNext ? null
            : track.Codec == MediaCodecs.Opus ? -OpusConfig.PreSkipOf(track.CodecData.Span)
            : 0;

        internal SampleClock Clock { get; } = new(track);

        internal List<byte> Lacing { get; } = [];

        internal List<ReadOnlyMemory<byte>> Data { get; } = [];

        internal int Bytes { get; set; }

        /// <summary>How far the stream is behind the last packet that ends on the page, also what is not heard of it.</summary>
        internal long Granule { get; set; } = -1;

        /// <summary>How far it is when the last of it has been heard, which only its last page can tell.</summary>
        internal long HeardEnd { get; set; }

        /// <summary>How far it was at the start of the page.</summary>
        internal long PageStart { get; set; }

        internal bool IsContinued { get; set; }

        internal int Sequence { get; set; }
    }

    private readonly List<Track> _tracks = [];
    private bool _hasHeads;

    internal static bool CanHold(MediaTrack track) =>
        track.Codec switch
        {
            MediaCodecs.Opus => OpusConfig.IsHead(track.CodecData.Span),
            MediaCodecs.Vorbis => VorbisConfig.Read(track.CodecData) is not null,
            MediaCodecs.Flac => !FlacConfig.StreamInfoOf(track.CodecData.Span).IsEmpty,
            _ => false,
        }
        && track.SampleRate > 0;

    private protected override void OnTrackAdded(MediaTrack track) => _tracks.Add(new Track(track, track.Index + 1, false));

    // Another file is begun behind the first, which only works when all tracks do so.
    private protected override bool TryChange(int track, ReadOnlyMemory<byte> codecData)
    {
        MediaTrack changed = Tracks[track] with { CodecData = codecData };
        if (Tracks.Count > 1 || !CanHold(changed))
            return false;
        int rate = changed.Codec switch
        {
            MediaCodecs.Vorbis => VorbisConfig.Read(codecData)!.SampleRate,
            MediaCodecs.Flac => FlacConfig.Describe(codecData.Span).SampleRate,
            _ => OpusConfig.SampleRate,
        };
        if (_hasHeads)
            FinishAll();
        _tracks[track] = new Track(changed with { SampleRate = rate }, _tracks[track].Serial + 1, _hasHeads);
        _hasHeads = false;
        return true;
    }

    private protected override void WriteNext(in MediaPacket packet)
    {
        const int MostPageBytes = 1 << 12;
        if (!_hasHeads)
            WriteHeads();
        Track own = _tracks[packet.Track];
        (long time, long duration) = own.Clock.Next(packet);
        // A page ends before a packet, never after one, so that the last page is known when the file ends.
        // The last page can only cut off packets that it has.
        if (
            !own.Clock.IsUnheard
            && (own.Bytes >= MostPageBytes || (own.Granule >= 0 && own.Granule - own.PageStart >= own.Description.SampleRate))
        )
            EndPage(packet.Track, 0);
        Add(packet.Track, packet.Data);
        own.Start ??= time;
        own.Granule = Math.Max(Math.Max(time + duration, own.Clock.PlayedEnd) - own.Start.Value, 0);
        if (!own.Clock.IsUnheard)
            own.HeardEnd = Math.Max(time + duration - own.Start.Value, 0);
    }

    private protected override void FinishAll()
    {
        if (!_hasHeads)
            WriteHeads();
        for (int i = 0; i < _tracks.Count; i++)
        {
            _tracks[i].Granule = _tracks[i].Lacing.Count == 0 ? 0 : Math.Max(_tracks[i].HeardEnd, _tracks[i].PageStart);
            EndPage(i, OggPage.Last);
        }
    }

    private void WriteHeads()
    {
        _hasHeads = true;
        var others = new List<ReadOnlyMemory<byte>[]>();
        for (int i = 0; i < _tracks.Count; i++)
        {
            ReadOnlyMemory<byte>[] heads = HeadsOf(_tracks[i].Description);
            Add(i, heads[0]);
            _tracks[i].Granule = 0;
            EndPage(i, OggPage.First);
            others.Add(heads[1..]);
        }

        for (int i = 0; i < _tracks.Count; i++)
        {
            foreach (ReadOnlyMemory<byte> head in others[i])
                Add(i, head);
            _tracks[i].Granule = 0;
            EndPage(i, 0);
            _tracks[i].Granule = -1;
        }
    }

    private static ReadOnlyMemory<byte>[] HeadsOf(MediaTrack track)
    {
        const int BlockHead = 4,
            LastBlock = 0x80;
        ReadOnlySpan<byte> maker = "Darkraise"u8;
        byte[] comments = [(byte)maker.Length, 0, 0, 0, .. maker, 0, 0, 0, 0];
        if (track.Codec == MediaCodecs.Opus)
            return [track.CodecData, (byte[])[.. "OpusTags"u8, .. comments]];
        if (track.Codec == MediaCodecs.Vorbis)
            return PacketLacing.Split(track.CodecData)!;
        // The blocks behind the first stand in a packet each, and one with comments has to be the first of them.
        var blocks = new List<ReadOnlyMemory<byte>>();
        ReadOnlyMemory<byte> data = track.CodecData[4..];
        while (data.Length >= BlockHead)
        {
            int length = BlockHead + (data.Span[1] << 16 | data.Span[2] << 8 | data.Span[3]);
            if (length > data.Length)
                break;
            byte[] block = data[..length].ToArray();
            block[0] &= LastBlock - 1;
            blocks.Add(block);
            data = data[length..];
        }

        const int Comments = 4;
        int own = blocks.FindIndex(block => block.Span[0] == Comments);
        ReadOnlyMemory<byte> comment = own < 0 ? (byte[])[Comments, 0, 0, (byte)comments.Length, .. comments] : blocks[own];
        if (own >= 0)
            blocks.RemoveAt(own);
        blocks.Insert(1, comment);
        byte[] last = blocks[^1].ToArray();
        last[0] |= LastBlock;
        blocks[^1] = last;
        int count = blocks.Count - 1;
        blocks[0] = (byte[])[0x7F, .. "FLAC"u8, 1, 0, (byte)(count >> 8), (byte)count, .. "fLaC"u8, .. blocks[0].Span];
        return [.. blocks];
    }

    private void Add(int index, ReadOnlyMemory<byte> data)
    {
        Track own = _tracks[index];
        int left = data.Length;
        while (true)
        {
            if (own.Lacing.Count == MostParts)
            {
                EndPage(index, 0);
                own.IsContinued = left < data.Length;
            }

            int part = Math.Min(left, MostParts);
            own.Lacing.Add((byte)part);
            own.Data.Add(data.Slice(data.Length - left, part));
            own.Bytes += part;
            left -= part;
            if (part < MostParts)
                return;
        }
    }

    private void EndPage(int index, byte flags)
    {
        Track own = _tracks[index];
        byte[] page = new byte[OggPage.HeadLength + own.Lacing.Count + own.Bytes];
        "OggS"u8.CopyTo(page);
        page[5] = (byte)(flags | (own.IsContinued ? OggPage.Continued : 0));
        BinaryPrimitives.WriteInt64LittleEndian(page.AsSpan(6), own.Granule);
        BinaryPrimitives.WriteInt32LittleEndian(page.AsSpan(14), own.Serial);
        BinaryPrimitives.WriteInt32LittleEndian(page.AsSpan(18), own.Sequence++);
        page[26] = (byte)own.Lacing.Count;
        own.Lacing.CopyTo(page, OggPage.HeadLength);
        int at = OggPage.HeadLength + own.Lacing.Count;
        foreach (ReadOnlyMemory<byte> data in own.Data)
        {
            data.Span.CopyTo(page.AsSpan(at));
            at += data.Length;
        }

        OggPage.Seal(page);
        Output.Write(page);
        own.PageStart = Math.Max(own.Granule, own.PageStart);
        own.Lacing.Clear();
        own.Data.Clear();
        (own.Bytes, own.Granule, own.IsContinued) = (0, -1, false);
    }
}
