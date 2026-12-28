using Darkraise.Media.Codecs;

namespace Darkraise.Media.MpegTs;

/// <summary>A stream that a program of a transport stream has.</summary>
/// <param name="Pid">The number of its packets.</param>
/// <param name="Kind">What it holds.</param>
/// <param name="Codec">The codec.</param>
/// <param name="Language">The language; null when it is not told.</param>
/// <param name="OpusChannels">How the channels of Opus are laid out, as the stream tells it; 0 for other codecs.</param>
internal sealed record TsStreamInfo(int Pid, MediaKind Kind, string Codec, string? Language, int OpusChannels);

/// <summary>Puts the tables together that tell what a transport stream has (ISO/IEC 13818-1, 2.4.4).</summary>
internal sealed class TsSections
{
    private const int MostBytes = 4096;

    private readonly List<byte> _data = [];
    private bool _isBegun;

    /// <summary>Takes the content of a packet and gives the tables that end in it.</summary>
    internal List<byte[]> Add(ReadOnlySpan<byte> payload, bool isStart)
    {
        var tables = new List<byte[]>();
        if (isStart)
        {
            if (payload.IsEmpty || payload[0] >= payload.Length)
                return tables;
            int before = payload[0];
            if (_isBegun)
            {
                _data.AddRange(payload.Slice(1, before));
                Take(tables);
            }

            _data.Clear();
            _isBegun = true;
            payload = payload[(1 + before)..];
        }

        if (!_isBegun)
            return tables;
        _data.AddRange(payload);
        Take(tables);
        return tables;
    }

    private void Take(List<byte[]> tables)
    {
        while (_data.Count >= 3 && _data[0] != 0xFF)
        {
            int length = 3 + ((_data[1] & 15) << 8 | _data[2]);
            if (length > MostBytes)
            {
                _isBegun = false;
                _data.Clear();
                return;
            }

            if (_data.Count < length)
                return;
            byte[] table = [.. _data.Take(length)];
            _data.RemoveRange(0, length);
            if (Checksum(table) == 0)
                tables.Add(table);
        }

        if (_data.Count > 0 && _data[0] == 0xFF)
        {
            _isBegun = false;
            _data.Clear();
        }
    }

    /// <summary>The checksum of a table; 0 for one that ends with its own.</summary>
    internal static uint Checksum(ReadOnlySpan<byte> table)
    {
        const uint Polynomial = 0x04C11DB7;
        uint sum = uint.MaxValue;
        foreach (byte one in table)
        {
            sum ^= (uint)one << 24;
            for (int bit = 0; bit < 8; bit++)
                sum = sum << 1 ^ ((sum & 0x80000000) != 0 ? Polynomial : 0);
        }

        return sum;
    }

    /// <summary>Reads which packets tell about the programs.</summary>
    internal static List<int> ReadPrograms(ReadOnlySpan<byte> table)
    {
        var pids = new List<int>();
        if (table.Length < 12 || table[0] != 0)
            return pids;
        for (ReadOnlySpan<byte> rest = table[8..^4]; rest.Length >= 4; rest = rest[4..])
        {
            // The number 0 is that of the network.
            if ((rest[0] | rest[1]) != 0)
                pids.Add((rest[2] & 31) << 8 | rest[3]);
        }

        return pids;
    }

    /// <summary>Reads the streams of a program; null when the table is none of a program.</summary>
    internal static List<TsStreamInfo>? ReadProgram(ReadOnlySpan<byte> table)
    {
        if (table.Length < 16 || table[0] != 2)
            return null;
        var reader = new MediaBytes(table[10..^4], "the table of a program");
        // Discs use numbers of their own.
        bool isDisc = reader.Take(reader.U16() & 0xFFF).IndexOf("HDMV"u8) >= 0;
        var streams = new List<TsStreamInfo>();
        while (reader.Remaining >= 5)
        {
            int type = reader.U8(),
                pid = reader.U16() & 0x1FFF;
            streams.Add(Describe(type, pid, isDisc, reader.Take(reader.U16() & 0xFFF)));
        }

        return streams;
    }

    private static TsStreamInfo Describe(int type, int pid, bool isDisc, ReadOnlySpan<byte> descriptors)
    {
        string? language = null;
        int opus = 0;
        (MediaKind kind, string codec) = type switch
        {
            1 or 2 => (MediaKind.Video, MediaCodecs.Mpeg2),
            3 or 4 => (MediaKind.Audio, MediaCodecs.Mp3),
            0x0F => (MediaKind.Audio, MediaCodecs.Aac),
            0x10 => (MediaKind.Video, MediaCodecs.Mpeg4),
            0x11 => (MediaKind.Audio, "aac_latm"),
            0x15 => (MediaKind.Other, "timed_id3"),
            0x1B => (MediaKind.Video, MediaCodecs.H264),
            0x24 => (MediaKind.Video, MediaCodecs.Hevc),
            0x81 => (MediaKind.Audio, MediaCodecs.Ac3),
            0x86 when !isDisc => (MediaKind.Other, "scte_35"),
            0x82 or 0x85 or 0x86 => (MediaKind.Audio, "dts"),
            0x83 => (MediaKind.Audio, "truehd"),
            0x84 or 0x87 => (MediaKind.Audio, MediaCodecs.Eac3),
            0x90 => (MediaKind.Text, "hdmv_pgs_subtitle"),
            _ => (MediaKind.Other, $"stream_{type:x2}"),
        };
        var reader = new MediaBytes(descriptors, "the table of a program");
        while (reader.Remaining >= 2)
        {
            int tag = reader.U8();
            ReadOnlySpan<byte> data = reader.Take(reader.U8());
            if (tag == 0x0A && data.Length >= 3)
                language ??= System.Text.Encoding.Latin1.GetString(data[..3]);
            // What is private says by these what it is.
            if (type != 6)
                continue;
            if (tag == 0x6A || (tag == 5 && data.StartsWith("AC-3"u8)))
                (kind, codec) = (MediaKind.Audio, MediaCodecs.Ac3);
            else if (tag == 0x7A || (tag == 5 && data.StartsWith("EAC3"u8)))
                (kind, codec) = (MediaKind.Audio, MediaCodecs.Eac3);
            else if (tag == 5 && data.StartsWith("HEVC"u8))
                (kind, codec) = (MediaKind.Video, MediaCodecs.Hevc);
            else if (tag == 0x7F && data.Length >= 2 && data[0] == 0x80)
                (kind, codec, opus) = (MediaKind.Audio, MediaCodecs.Opus, data[1]);
            else if (tag == 0x59)
                (kind, codec) = (MediaKind.Text, "dvb_subtitle");
            else if (tag == 0x56)
                (kind, codec) = (MediaKind.Text, "dvb_teletext");
        }

        return new TsStreamInfo(pid, kind, codec, language is "und" ? null : language, opus);
    }
}
