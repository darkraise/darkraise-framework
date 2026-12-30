using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;

namespace Darkraise.Audio.Metadata.Id3;

/// <summary>Reads the frames of ID3 2.2, 2.3 and 2.4, and makes all of them such as 2.4 has.</summary>
internal static class Id3Reader
{
    private static readonly Dictionary<string, string> s_old = (
        "TT1 TIT1 TT2 TIT2 TT3 TIT3 TP1 TPE1 TP2 TPE2 TP3 TPE3 TP4 TPE4 TCM TCOM TXT TEXT TLA TLAN TCO TCON TAL TALB TPA TPOS "
        + "TRK TRCK TRC TSRC TYE TYER TDA TDAT TIM TIME TRD TRDA TMT TMED TFT TFLT TBP TBPM TCR TCOP TPB TPUB TEN TENC TSS TSSE "
        + "TOF TOFN TLE TLEN TDY TDLY TKE TKEY TOT TOAL TOA TOPE TOL TOLY TOR TORY TXX TXXX WAF WOAF WAR WOAR WAS WOAS WCM WCOM "
        + "WCP WCOP WPB WPUB WXX WXXX IPL IPLS MCI MCDI ETC ETCO MLL MLLT STC SYTC ULT USLT SLT SYLT COM COMM REV RVRB PIC APIC "
        + "GEO GEOB CNT PCNT POP POPM BUF RBUF CRA AENC LNK LINK UFI UFID TCP TCMP TS2 TSO2 TSA TSOA TSC TSOC TSP TSOP TST TSOT "
        + "TDS TDES TID TGID PCS PCST TCT TCAT TKW TKWD WFD WFED GP1 GRP1 MVN MVNM MVI MVIN TDR TDRL"
    )
        .Split(' ')
        .Chunk(2)
        .ToDictionary(pair => pair[0], pair => pair[1], StringComparer.Ordinal);

    /// <summary>Whether a frame of the standard, or one that iTunes added, holds a text.</summary>
    internal static bool IsText(string id) =>
        id[0] == 'T'
        && id is not ("TYER" or "TDAT" or "TIME" or "TRDA" or "TORY" or "TXXX")
        && (
            s_old.ContainsValue(id)
            || id is "TDEN" or "TDOR" or "TDTG" or "TIPL" or "TMCL" or "TMOO" or "TPRO" or "TRSN" or "TRSO" or "TSST"
        );

    /// <summary>How long the tag at a place of the file is with its header; 0 when there is none.</summary>
    internal static long LengthAt(TagSource source, long offset)
    {
        Span<byte> buffer = stackalloc byte[10];
        ReadOnlySpan<byte> header = source.Peek(offset, buffer);
        if (header.Length < 10 || !header.StartsWith("ID3"u8) || header[3] is < 2 or > 4 || header[4] == 0xFF)
            return 0;
        if (((header[6] | header[7] | header[8] | header[9]) & 0x80) != 0)
            return 0;
        bool hasFooter = header[3] == 4 && (header[5] & 0x10) != 0;
        return 10 + Synchsafe(header[6..]) + (hasFooter ? 10 : 0);
    }

    /// <summary>Reads the frames of the tag at a place; what is behind damage in it is left out.</summary>
    internal static List<Id3Frame> Read(TagSource source, long offset, long length)
    {
        byte[] tag = source.Read(offset, Math.Min(length, source.Length - offset));
        int version = tag[3];
        byte flags = tag[5];
        bool hasFooter = version == 4 && (flags & 0x10) != 0;
        ReadOnlySpan<byte> body = tag.AsSpan(10, Math.Max(tag.Length - 10 - (hasFooter ? 10 : 0), 0));
        bool isUnsynchronised = (flags & 0x80) != 0;
        // 2.2 has a way to pack the whole tag that nobody ever defined.
        if (version == 2 && (flags & 0x40) != 0)
            return [];
        if (isUnsynchronised && version < 4)
            body = Synchronise(body);
        if (version > 2 && (flags & 0x40) != 0 && body.Length >= 4)
        {
            long extended = version == 4 ? Synchsafe(body) : BinaryPrimitives.ReadUInt32BigEndian(body) + 4L;
            body = extended > body.Length ? [] : body[(int)extended..];
        }

        return Join(ReadFrames(source, body, version, version == 4 && isUnsynchronised, 0), version);
    }

    private static List<Id3Frame> ReadFrames(
        TagSource source,
        ReadOnlySpan<byte> body,
        int version,
        bool isUnsynchronised,
        int depth
    )
    {
        var frames = new List<Id3Frame>();
        int idLength = version == 2 ? 3 : 4,
            headerLength = version == 2 ? 6 : 10;
        while (body.Length > headerLength && IsId(body[..idLength]))
        {
            source.CountItem();
            string id = Encoding.ASCII.GetString(body[..idLength]).TrimEnd('\0', ' ');
            uint size = version switch
            {
                2 => (uint)((body[3] << 16) | (body[4] << 8) | body[5]),
                3 => BinaryPrimitives.ReadUInt32BigEndian(body[4..]),
                _ => FindSize(body),
            };
            if (size > (uint)(body.Length - headerLength))
                break;
            ushort flags = version == 2 ? (ushort)0 : BinaryPrimitives.ReadUInt16BigEndian(body[8..]);
            ReadOnlySpan<byte> packed = body.Slice(headerLength, (int)size);
            body = body[(headerLength + (int)size)..];
            if (id.Length == 3)
            {
                if (!s_old.TryGetValue(id, out string? name))
                    continue;
                id = name;
            }

            if (Unpack(source, packed, flags, version, isUnsynchronised) is not { Length: > 0 } data)
                continue;
            if (version == 2 && id == "APIC")
                data = FromOldPicture(data);
            else if (id is "CHAP" or "CTOC" && version < 4 && depth < 2)
                data = FromOldChapter(source, id, data, version, depth);
            frames.Add(new(id, data));
        }

        return frames;
    }

    // Capitals and digits; some programs write the three letters of 2.2 into later versions.
    private static bool IsId(ReadOnlySpan<byte> id)
    {
        for (int i = 0; i < id.Length; i++)
        {
            if (
                !(id[i] is >= (byte)'A' and <= (byte)'Z' || (i > 0 && id[i] is >= (byte)'0' and <= (byte)'9'))
                && !(i == 3 && id[i] is 0 or 32)
            )
                return false;
        }

        return true;
    }

    // Old versions of iTunes wrote sizes into 2.4 as 2.3 has them.
    private static uint FindSize(ReadOnlySpan<byte> body)
    {
        uint plain = BinaryPrimitives.ReadUInt32BigEndian(body[4..]);
        if ((plain & 0x80808080) != 0)
            return plain;
        uint size = Synchsafe(body[4..]);
        return size == plain || IsEnd(body, size) || !IsEnd(body, plain) ? size : plain;

        static bool IsEnd(ReadOnlySpan<byte> body, uint size)
        {
            long next = 10L + size;
            if (next >= body.Length)
                return next == body.Length;
            ReadOnlySpan<byte> left = body[(int)next..];
            return left[0] == 0 || (left.Length > 10 && IsId(left[..4]));
        }
    }

    private static byte[]? Unpack(TagSource source, ReadOnlySpan<byte> data, ushort flags, int version, bool isUnsynchronised)
    {
        bool isLater = version == 4;
        bool isPacked = (flags & (isLater ? 0x08 : 0x80)) != 0,
            isSecret = (flags & (isLater ? 0x04 : 0x40)) != 0,
            isGrouped = (flags & (isLater ? 0x40 : 0x20)) != 0,
            hasLength = isLater ? (flags & 0x01) != 0 : isPacked;
        // Nobody can read or move what is encrypted.
        if (isSecret)
            return null;
        int extra = (isGrouped ? 1 : 0) + (hasLength ? 4 : 0);
        if (data.Length < extra)
            return null;
        data = data[extra..];
        if (isLater && (isUnsynchronised || (flags & 0x02) != 0))
            data = Synchronise(data);
        if (!isPacked)
        {
            source.CountBytes(data.Length);
            return data.ToArray();
        }

        try
        {
            using var stream = new ZLibStream(new MemoryStream(data.ToArray()), CompressionMode.Decompress);
            using var plain = new MemoryStream();
            var buffer = new byte[1 << 14];
            for (int read; (read = stream.Read(buffer)) > 0; )
            {
                source.CountBytes(read);
                plain.Write(buffer, 0, read);
            }

            return plain.ToArray();
        }
        // The second is what .NET throws for data that needs a dictionary.
        catch (Exception error) when (error is InvalidDataException or IOException)
        {
            return null;
        }
    }

    // A 0 stands behind each 255, so that no player takes the tag for sound.
    private static byte[] Synchronise(ReadOnlySpan<byte> data)
    {
        var plain = new byte[data.Length];
        int length = 0;
        for (int i = 0; i < data.Length; i++)
        {
            plain[length++] = data[i];
            if (data[i] == 0xFF && i + 1 < data.Length && data[i + 1] == 0)
                i++;
        }

        return plain[..length];
    }

    // The format has three letters instead of a media type that ends with a 0.
    private static byte[] FromOldPicture(byte[] data)
    {
        if (data.Length < 5)
            return data;
        string format = Encoding.ASCII.GetString(data, 1, 3);
        byte[] mediaType = Encoding.ASCII.GetBytes(
            format switch
            {
                "-->" => "-->",
                "JPG" => "image/jpeg",
                _ => "image/" + format.Trim('\0', ' ').ToLowerInvariant(),
            }
        );
        return [data[0], .. mediaType, 0, .. data.AsSpan(4)];
    }

    // The frames within a chapter are as old as those around it.
    private static byte[] FromOldChapter(TagSource source, string id, byte[] data, int version, int depth)
    {
        if (Id3Chapters.HeadLength(id, data) is not { } head)
            return data;
        using var stream = new MemoryStream();
        stream.Write(data, 0, head);
        foreach (Id3Frame frame in Join(ReadFrames(source, data.AsSpan(head), version, false, depth + 1), version))
            Id3Writer.WriteFrame(stream, frame);
        return stream.ToArray();
    }

    /// <summary>Makes one time of the three parts that versions before 2.4 have, and gives other frames their new names.</summary>
    private static List<Id3Frame> Join(List<Id3Frame> frames, int version)
    {
        string? year = TextOf("TYER"),
            day = TextOf("TDAT"),
            time = TextOf("TIME");
        bool hasTime = frames.Exists(frame => frame.Id == "TDRC");
        int place = frames.FindIndex(frame => frame.Id == "TYER");
        if (year is { Length: > 0 } && char.IsAsciiDigit(year[0]) && !hasTime)
        {
            if (year.Length == 4 && day is { Length: 4 } && day.All(char.IsAsciiDigit))
            {
                year += $"-{day[2..]}-{day[..2]}";
                if (time is { Length: 4 } && time.All(char.IsAsciiDigit))
                    year += $"T{time[..2]}:{time[2..]}";
            }

            frames[place] = new("TDRC", Id3Text.Write(year));
        }

        frames.RemoveAll(frame => frame.Id is "TYER" or "TDAT" or "TIME" or "TRDA" or "TSIZ" or "RVAD" or "EQUA");
        for (int i = 0; i < frames.Count && version < 4; i++)
        {
            if (frames[i].Id is "TORY" or "IPLS")
                frames[i] = frames[i] with { Id = frames[i].Id == "TORY" ? "TDOR" : "TIPL" };
        }

        return frames;

        string? TextOf(string id) =>
            frames.Find(frame => frame.Id == id).Data is [var kind, .. var text] ? Id3Text.ReadFirst(kind, text).Trim() : null;
    }

    private static uint Synchsafe(ReadOnlySpan<byte> bytes) =>
        ((uint)bytes[0] << 21) | ((uint)bytes[1] << 14) | ((uint)bytes[2] << 7) | bytes[3];
}
