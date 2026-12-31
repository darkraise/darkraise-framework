using System.Buffers.Binary;
using System.Text;
using Darkraise.Imaging;

namespace Darkraise.Audio.Metadata.Mp4;

/// <summary>The tags of an MP4 file. They are in the same part as the tables that say where the sound is.</summary>
internal sealed class Mp4Tags
{
    // What is left free behind the tables, so that the next change moves nothing.
    private const int Room = 2048;

    private readonly TagSource _source;
    private readonly List<(string Type, long Offset, int Header, long Length)> _parts = [];
    private readonly int _place;
    private readonly Mp4Box _moov;

    internal Mp4Tags(TagSource source)
    {
        _source = source;
        Span<byte> buffer = stackalloc byte[16];
        for (long offset = 0; offset < source.Length; )
        {
            ReadOnlySpan<byte> header = source.Peek(offset, buffer);
            if (header.Length < 8)
                break;
            source.CountItem();
            long length = BinaryPrimitives.ReadUInt32BigEndian(header);
            int size = 8;
            if (length == 1)
            {
                if (header.Length < 16)
                    break;
                (length, size) = (BinaryPrimitives.ReadInt64BigEndian(header[8..]), 16);
            }

            if (length == 0)
                length = source.Length - offset;
            if (length < size)
                throw new MalformedFileException("A part of the MP4 file has no valid length.");
            // The last part of a file that was cut off.
            length = Math.Min(length, source.Length - offset);
            _parts.Add((Encoding.Latin1.GetString(header.Slice(4, 4)), offset, size, length));
            offset += length;
        }

        _place = _parts.FindIndex(one => one.Type == "moov");
        if (_place < 0)
            throw new UnsupportedFormatException("The MP4 file has no tables of tracks, or it is cut off before them.");
        _moov = ReadPart(_parts[_place]);
        // Lists of another kind name their items by numbers.
        Mp4Box? items = HasOtherItems ? null : _moov.Find("udta", "meta", "ilst");
        Info = new(
            AudioFormat.Mp4,
            ReadDuration(_moov),
            new Mp4Items(items?.Children ?? []).Read(Mp4Chapters.Read(source, _moov))
        );
    }

    internal AudioTagInfo Info { get; }

    private bool HasOtherItems =>
        (_moov.Find("udta", "meta") ?? _moov.Find("meta"))?.Find("hdlr")?.Data is { Length: >= 12 } handler
        && !handler.AsSpan(8, 4).SequenceEqual("mdir"u8);

    private Mp4Box ReadPart((string Type, long Offset, int Header, long Length) part) =>
        Mp4Box.ReadAll(_source, _source.Read(part.Offset, part.Length), 0, "the file", out _)[0];

    private static TimeSpan? ReadDuration(Mp4Box moov)
    {
        if (moov.Find("mvhd")?.Data is not { Length: >= 32 } header)
            return null;
        bool isLong = header[0] == 1;
        uint scale = BinaryPrimitives.ReadUInt32BigEndian(header.AsSpan(isLong ? 20 : 12));
        ulong duration = isLong
            ? BinaryPrimitives.ReadUInt64BigEndian(header.AsSpan(24))
            : BinaryPrimitives.ReadUInt32BigEndian(header.AsSpan(16));
        // All ones: not known.
        if (duration == (isLong ? ulong.MaxValue : uint.MaxValue))
            duration = 0;
        // A file in pieces says how long they are together.
        if (duration == 0 && moov.Find("mvex", "mehd")?.Data is { Length: >= 8 } pieces)
            duration =
                pieces[0] == 1 && pieces.Length >= 12
                    ? BinaryPrimitives.ReadUInt64BigEndian(pieces.AsSpan(4))
                    : BinaryPrimitives.ReadUInt32BigEndian(pieces.AsSpan(4));
        return scale == 0 || duration == 0 ? null : TagFields.ReadSeconds((double)duration / scale);
    }

    internal void Write(TagChanges changes, Stream destination)
    {
        if (HasOtherItems)
            throw new UnsupportedFormatException("The tags of the MP4 file are not in iTunes' form and cannot be written.");
        (string _, long start, int _, long length) = _parts[_place];
        long end = start + length;
        int next = _place + 1;
        bool isOwn = next < _parts.Count && IsOwnText(_parts[next]);
        if (isOwn)
            end += _parts[next++].Length;
        if (next < _parts.Count && _parts[next].Type is "free" or "skip")
            end += _parts[next++].Length;
        bool isLast = end >= _source.Length;

        new Mp4Items(Items()).Apply(changes);
        (byte[] Texts, Mp4Box Place)? text =
            changes.Chapters || isOwn ? Mp4Chapters.Replace(_moov, changes.After.Chapters, Info.Duration, start) : null;
        int extra = text is { } own ? own.Texts.Length + 8 : 0;

        List<(Mp4Box Table, long[] Offsets)> tables = [.. Tables(text?.Place)];
        long room = end - start,
            used,
            added;
        bool isWide = false;
        while (true)
        {
            WriteTables(tables, end, 0, isWide);
            used = _moov.Length + extra;
            bool fits = used == room || used + 8 <= room;
            added = (fits ? room : used + (isLast ? 0 : Room)) - room;
            if (
                isWide
                || !tables.Exists(one => Array.Exists(one.Offsets, offset => offset >= end && offset + added > uint.MaxValue))
            )
                break;
            isWide = true;
        }

        WriteTables(tables, end, added, isWide);
        if (text is { } chapters)
            Mp4Chapters.WritePlace(chapters.Place, start + _moov.Length + 8);
        List<(long Offset, byte[] Bytes)> patches = added == 0 ? [] : FindPatches(next, end, added);

        _source.Copy(0, start, destination);
        _moov.Write(destination);
        if (text is { } written)
        {
            WriteHeader(destination, written.Texts.Length + 8, "mdat"u8);
            destination.Write(written.Texts);
        }

        if (room + added - used is >= 8 and var left)
        {
            WriteHeader(destination, left, "free"u8);
            WriteZeros(destination, left - 8);
        }

        long at = end;
        foreach ((long offset, byte[] bytes) in patches)
        {
            _source.Copy(at, offset - at, destination);
            destination.Write(bytes);
            at = offset + bytes.Length;
        }

        _source.Copy(at, _source.Length - at, destination);
    }

    private static void WriteHeader(Stream destination, long length, ReadOnlySpan<byte> type)
    {
        Span<byte> size = stackalloc byte[4];
        BinaryPrimitives.WriteUInt32BigEndian(size, checked((uint)length));
        destination.Write(size);
        destination.Write(type);
    }

    private static void WriteZeros(Stream destination, long count)
    {
        var zeros = new byte[(int)Math.Min(count, 1 << 16)];
        for (; count > 0; count -= zeros.Length)
            destination.Write(zeros, 0, (int)Math.Min(count, zeros.Length));
    }

    // Whether a part holds the texts of the chapters and nothing else, as this class writes them.
    private bool IsOwnText((string Type, long Offset, int Header, long Length) part)
    {
        if (part.Type != "mdat" || Mp4Chapters.FindTrack(_moov) is not { } track)
            return false;
        long at = part.Offset + part.Header;
        foreach ((long offset, int length, long _) in Mp4Chapters.FindSamples(_source, track) ?? [])
        {
            if (offset != at)
                return false;
            at += length;
        }

        return at == part.Offset + part.Length;
    }

    private List<Mp4Box> Items()
    {
        Mp4Box user = Under(_moov, "udta", () => Mp4Box.With("udta"));
        Mp4Box meta = Under(
            user,
            "meta",
            () =>
            {
                var made = Mp4Box.With(
                    "meta",
                    Mp4Box.Of("hdlr", [0, 0, 0, 0, 0, 0, 0, 0, .. "mdirappl"u8, 0, 0, 0, 0, 0, 0, 0, 0, 0])
                );
                made.Data = new byte[4];
                return made;
            }
        );
        return Under(meta, "ilst", () => Mp4Box.With("ilst")).Children!;

        static Mp4Box Under(Mp4Box box, string type, Func<Mp4Box> make)
        {
            if (box.Find(type) is { } found)
                return found;
            Mp4Box made = make();
            box.Children!.Add(made);
            return made;
        }
    }

    // The tables that say where in the file the sound is.
    private IEnumerable<(Mp4Box Table, long[] Offsets)> Tables(Mp4Box? own)
    {
        foreach (Mp4Box track in _moov.Children!.Where(one => one.Type == "trak"))
        {
            foreach (Mp4Box table in track.Find("mdia", "minf", "stbl")?.Children ?? [])
            {
                if (table == own)
                    continue;
                if (table.Type is "stco" or "co64" && table.Data.Length >= 8)
                {
                    int width = table.Type == "stco" ? 4 : 8;
                    var offsets = new long[
                        Math.Min(BinaryPrimitives.ReadUInt32BigEndian(table.Data.AsSpan(4)), (table.Data.Length - 8) / width)
                    ];
                    for (int i = 0; i < offsets.Length; i++)
                        offsets[i] =
                            width == 4
                                ? BinaryPrimitives.ReadUInt32BigEndian(table.Data.AsSpan(8 + i * 4))
                                : BinaryPrimitives.ReadInt64BigEndian(table.Data.AsSpan(8 + i * 8));
                    yield return (table, offsets);
                }
                else if (table.Type == "saio")
                    throw new UnsupportedFormatException("The tags of an encrypted MP4 file cannot be written.");
            }
        }
    }

    private static void WriteTables(List<(Mp4Box Table, long[] Offsets)> tables, long end, long added, bool isWide)
    {
        foreach ((Mp4Box table, long[] offsets) in tables)
        {
            int width = isWide || table.Type == "co64" ? 8 : 4;
            var data = new byte[8 + (offsets.Length * width)];
            table.Data.AsSpan(0, 4).CopyTo(data);
            BinaryPrimitives.WriteInt32BigEndian(data.AsSpan(4), offsets.Length);
            for (int i = 0; i < offsets.Length; i++)
            {
                long offset = offsets[i] >= end ? offsets[i] + added : offsets[i];
                if (width == 4)
                    BinaryPrimitives.WriteUInt32BigEndian(data.AsSpan(8 + (i * 4)), (uint)offset);
                else
                    BinaryPrimitives.WriteInt64BigEndian(data.AsSpan(8 + (i * 8)), offset);
            }

            table.Data = data;
            if (width == 8)
                table.Type = "co64";
        }
    }

    // The pieces of a file behind the tables can say where they are themselves.
    private List<(long Offset, byte[] Bytes)> FindPatches(int next, long end, long added)
    {
        var patches = new List<(long, byte[])>();
        for (int i = 0; i < _parts.Count; i++)
        {
            (string type, long offset, int _, long length) = _parts[i];
            if (type == "meta" && _source.Read(offset, length).AsSpan().IndexOf("iloc"u8) >= 0)
                throw new UnsupportedFormatException("The tags of an MP4 file with items besides its tracks cannot be written.");
            if (i < next || type is not ("moof" or "mfra"))
                continue;
            foreach (Mp4Box one in ReadPart(_parts[i]).Children!)
            {
                if (one.Type == "traf" && one.Find("tfhd") is { Data.Length: >= 16 } header && (header.Data[3] & 1) != 0)
                    Patch(offset + header.Offset + 8, header.Data.AsSpan(8, 8));
                else if (one.Type == "tfra" && one.Data.Length >= 16)
                    PatchPlaces(offset + one.Offset, one.Data);
            }
        }

        return patches;

        void Patch(long offset, ReadOnlySpan<byte> bytes)
        {
            bool isLong = bytes.Length == 8;
            long place = isLong ? BinaryPrimitives.ReadInt64BigEndian(bytes) : BinaryPrimitives.ReadUInt32BigEndian(bytes);
            if (place < end)
                return;
            var moved = new byte[bytes.Length];
            if (isLong)
                BinaryPrimitives.WriteInt64BigEndian(moved, place + added);
            else if (place + added <= uint.MaxValue)
                BinaryPrimitives.WriteUInt32BigEndian(moved, (uint)(place + added));
            else
                throw new UnsupportedFormatException(
                    "The places of the MP4 file no longer fit its index; its tags cannot be written."
                );
            patches.Add((offset, moved));
        }

        void PatchPlaces(long offset, byte[] data)
        {
            int width = data[0] == 1 ? 8 : 4;
            int sizes = data[11];
            int entry = (width * 2) + ((sizes >> 4) & 3) + ((sizes >> 2) & 3) + (sizes & 3) + 3;
            uint count = BinaryPrimitives.ReadUInt32BigEndian(data.AsSpan(12));
            for (int at = 16; count > 0 && at + entry <= data.Length; at += entry, count--)
                Patch(offset + at + width, data.AsSpan(at + width, width));
        }
    }
}
