using System.Buffers.Binary;
using System.Text;

namespace Darkraise.Audio.Metadata.Mp4;

/// <summary>
/// The chapters of an MP4 file, which it can have in two ways: as a track of texts that the track of the sound names, as Apple's
/// programs do, and as a list that Nero made up. Both are written, because players know one or the other.
/// </summary>
internal static class Mp4Chapters
{
    private const int MaxList = 255;
    private const int Scale = 1000;

    internal static List<AudioChapter> Read(TagSource source, Mp4Box moov) =>
        ReadList(moov.Find("udta", "chpl")?.Data ?? []) is var list
        && FindTrack(moov) is { } track
        && ReadTrack(source, track, list is [{ Start.Ticks: 0 }, ..]) is { Count: > 0 } chapters
            ? chapters
            : list;

    internal static uint IdOf(Mp4Box track) =>
        track.Find("tkhd")?.Data is { Length: >= 24 } data
            ? BinaryPrimitives.ReadUInt32BigEndian(data.AsSpan(data[0] == 1 ? 20 : 12))
            : 0;

    private static string HandlerOf(Mp4Box track) =>
        track.Find("mdia", "hdlr")?.Data is { Length: >= 12 } data ? Encoding.Latin1.GetString(data, 8, 4) : "";

    /// <summary>The track of texts that another one names as its chapters.</summary>
    internal static Mp4Box? FindTrack(Mp4Box moov)
    {
        var named = new HashSet<uint>();
        foreach (Mp4Box track in moov.Children!.Where(one => one.Type == "trak"))
        {
            byte[] ids = track.Find("tref", "chap")?.Data ?? [];
            for (int i = 0; i + 4 <= ids.Length; i += 4)
                named.Add(BinaryPrimitives.ReadUInt32BigEndian(ids.AsSpan(i)));
        }

        return moov.Children!.Find(one => one.Type == "trak" && named.Contains(IdOf(one)) && HandlerOf(one) is "text" or "sbtl");
    }

    // Behind the version there is a number that nobody knows.
    private static List<AudioChapter> ReadList(ReadOnlySpan<byte> data)
    {
        var chapters = new List<AudioChapter>();
        int start = data.Length > 0 && data[0] > 0 ? 8 : 4;
        if (data.Length <= start)
            return chapters;
        int count = data[start];
        data = data[(start + 1)..];
        while (count-- > 0 && data.Length >= 9 && data.Length >= 9 + data[8])
        {
            long time = BinaryPrimitives.ReadInt64BigEndian(data);
            if (time >= 0)
                chapters.Add(new(TimeSpan.FromTicks(time), TagFields.Decode(Encoding.UTF8, data.Slice(9, data[8]))));
            data = data[(9 + data[8])..];
        }

        return [.. chapters.OrderBy(chapter => chapter.Start)];
    }

    /// <summary>Where the texts of a track are in the file; null when its tables do not fit each other.</summary>
    internal static List<(long Offset, int Length, long Start)>? FindSamples(TagSource source, Mp4Box track)
    {
        Mp4Box? table = track.Find("mdia", "minf", "stbl");
        byte[] sizes = table?.Find("stsz")?.Data ?? [],
            runs = table?.Find("stsc")?.Data ?? [],
            times = table?.Find("stts")?.Data ?? [],
            chunks = (table?.Find("stco") ?? table?.Find("co64"))?.Data ?? [];
        bool isWide = table?.Find("stco") is null;
        if (sizes.Length < 12 || runs.Length < 20 || times.Length < 8 || chunks.Length < 8)
            return null;
        uint same = Number(sizes, 4),
            count = Number(sizes, 8),
            all = Number(chunks, 4);
        int width = isWide ? 8 : 4;
        if ((same == 0 && count > (sizes.Length - 12) / 4) || all > (chunks.Length - 8) / width)
            return null;
        var samples = new List<(long, int, long)>();
        int run = 0,
            runsLeft = (int)Math.Min(Number(runs, 4), (uint)(runs.Length - 8) / 12);
        int time = 8;
        uint timeLeft = 0,
            step = 0;
        long now = 0;
        for (uint chunk = 1; chunk <= all && samples.Count < count; chunk++)
        {
            while (run + 1 < runsLeft && Number(runs, 8 + (run + 1) * 12) <= chunk)
                run++;
            long offset = isWide
                ? BinaryPrimitives.ReadInt64BigEndian(chunks.AsSpan(8 + (int)(chunk - 1) * 8))
                : Number(chunks, 8 + (int)(chunk - 1) * 4);
            for (uint i = Number(runs, 8 + run * 12 + 4); i > 0 && samples.Count < count; i--)
            {
                source.CountItem();
                uint length = same > 0 ? same : Number(sizes, 12 + samples.Count * 4);
                if (length > int.MaxValue || offset < 0 || offset > source.Length - length)
                    return null;
                while (timeLeft == 0 && time + 8 <= times.Length)
                {
                    (timeLeft, step) = (Number(times, time), Number(times, time + 4));
                    time += 8;
                }

                samples.Add((offset, (int)length, now));
                offset += length;
                now += step;
                timeLeft -= Math.Min(timeLeft, 1);
            }
        }

        return samples;
    }

    private static uint Number(byte[] data, int at) => BinaryPrimitives.ReadUInt32BigEndian(data.AsSpan(at));

    private static List<AudioChapter>? ReadTrack(TagSource source, Mp4Box track, bool isFirstReal)
    {
        byte[] header = track.Find("mdia", "mdhd")?.Data ?? [];
        if (header.Length < 24)
            return null;
        uint scale = Number(header, header[0] == 1 ? 20 : 12);
        if (scale == 0)
            return null;
        if (FindSamples(source, track) is not { } samples)
            return null;
        var chapters = new List<AudioChapter>();
        foreach ((long offset, int length, long start) in samples)
        {
            byte[] sample = source.Read(offset, length);
            string title = "";
            if (sample.Length >= 2)
            {
                ReadOnlySpan<byte> text = sample.AsSpan(
                    2,
                    Math.Min(sample.Length - 2, BinaryPrimitives.ReadUInt16BigEndian(sample))
                );
                title =
                    text.StartsWith((ReadOnlySpan<byte>)[0xFE, 0xFF]) ? TagFields.Decode(Encoding.BigEndianUnicode, text[2..])
                    : text.StartsWith((ReadOnlySpan<byte>)[0xFF, 0xFE]) ? TagFields.Decode(Encoding.Unicode, text[2..])
                    : TagFields.Decode(Encoding.UTF8, text);
            }

            Int128 ticks = (Int128)start * TimeSpan.TicksPerSecond / scale;
            if (ticks > TimeSpan.MaxValue.Ticks)
                return null;
            chapters.Add(new(TimeSpan.FromTicks((long)ticks), title));
        }

        // What comes before the first chapter is a text without letters, unless the list says that it is a chapter.
        if (!isFirstReal && chapters.Count > 1 && chapters[0].Title.Length == 0)
            chapters.RemoveAt(0);
        return chapters;
    }

    /// <summary>Takes the chapters of a file out of it, and puts others in.</summary>
    /// <param name="moov">The tables of the file.</param>
    /// <param name="chapters">The new chapters.</param>
    /// <param name="duration">How long the file plays.</param>
    /// <param name="start">Where the tables are in the file; the texts come behind them.</param>
    /// <returns>The texts of the new track, which the file must have somewhere, and what is told where.</returns>
    internal static (byte[] Texts, Mp4Box Place)? Replace(
        Mp4Box moov,
        IReadOnlyList<AudioChapter> chapters,
        TimeSpan? duration,
        long start
    )
    {
        List<Mp4Box> parts = moov.Children!;
        // Not that of the old chapters, of which more may follow in pieces behind.
        uint number = parts.Where(one => one.Type == "trak").Select(IdOf).DefaultIfEmpty().Max() + 1;
        if (FindTrack(moov) is { } old)
        {
            uint id = IdOf(old);
            parts.Remove(old);
            foreach (Mp4Box track in parts.Where(one => one.Type == "trak"))
                Forget(track, id);
        }

        Mp4Box? user = moov.Find("udta");
        user?.Children!.RemoveAll(one => one.Type == "chpl");
        if (chapters.Count == 0)
            return null;
        if (user is null)
            parts.Add(user = Mp4Box.With("udta"));
        if (chapters.Count <= MaxList)
            user.Children!.Add(Mp4Box.Of("chpl", WriteList(chapters)));

        Mp4Box? sound =
            parts.Find(one => one.Type == "trak" && HandlerOf(one) == "soun") ?? parts.Find(one => one.Type == "trak");
        Mp4Box? movie = moov.Find("mvhd");
        if (sound is null || movie is null || movie.Data.Length < 100)
            return null;
        Name(sound, number);
        BinaryPrimitives.WriteUInt32BigEndian(movie.Data.AsSpan(movie.Data.Length - 4), number + 1);

        var starts = chapters.Select(one => (Start: (long)one.Start.TotalMilliseconds, one.Title)).ToList();
        if (starts[0].Start > 0)
            starts.Insert(0, (0, ""));
        long end = Math.Max(starts[^1].Start + 1, (long)(duration?.TotalMilliseconds ?? 0));
        byte[][] texts = [.. starts.Select(one => WriteText(one.Title))];
        uint movieScale = Number(movie.Data, movie.Data[0] == 1 ? 20 : 12);
        // A file in pieces has the usual values for the pieces of each track.
        moov.Find("mvex")?.Children!.Add(Mp4Box.Of("trex", Bytes(0, number, 1, 0, 0, 0)));
        // The tables have less than 2 GiB.
        Mp4Box place = start > int.MaxValue ? Mp4Box.Of("co64", Table(1, 0, 0)) : Mp4Box.Of("stco", Table(1, 0));
        parts.Insert(
            parts.FindLastIndex(one => one.Type == "trak") + 1,
            Mp4Box.With(
                "trak",
                Mp4Box.Of("tkhd", TrackHeader(number, (uint)Math.Min((double)end * movieScale / Scale, uint.MaxValue))),
                Mp4Box.With(
                    "mdia",
                    Mp4Box.Of("mdhd", Bytes(0, 0, 0, Scale, (uint)Math.Min(end, uint.MaxValue), 0x55C40000)),
                    Mp4Box.Of("hdlr", [.. Bytes(0, 0), .. "text"u8, .. Bytes(0, 0, 0), .. "Chapters\0"u8]),
                    Mp4Box.With(
                        "minf",
                        Mp4Box.Of("gmhd", GeneralHeader()),
                        Mp4Box.Of("dinf", [.. Bytes(28), .. "dref"u8, .. Bytes(0, 1, 12), .. "url "u8, .. Bytes(1)]),
                        Mp4Box.With(
                            "stbl",
                            Mp4Box.Of("stsd", Description()),
                            Mp4Box.Of("stts", Times(starts, end)),
                            Mp4Box.Of("stsc", Table(1, 1, (uint)texts.Length, 1)),
                            Mp4Box.Of("stsz", Bytes([0, 0, (uint)texts.Length, .. texts.Select(text => (uint)text.Length)])),
                            place
                        )
                    )
                )
            )
        );
        return ([.. texts.SelectMany(text => text)], place);
    }

    /// <summary>Writes where the texts of the new track are.</summary>
    internal static void WritePlace(Mp4Box table, long offset)
    {
        if (table.Type == "co64")
            BinaryPrimitives.WriteInt64BigEndian(table.Data.AsSpan(8), offset);
        else
            BinaryPrimitives.WriteUInt32BigEndian(table.Data.AsSpan(8), (uint)offset);
    }

    private static void Forget(Mp4Box track, uint id)
    {
        if (track.Find("tref", "chap") is not { } names)
            return;
        var left = new List<byte>();
        for (int i = 0; i + 4 <= names.Data.Length; i += 4)
        {
            if (Number(names.Data, i) != id)
                left.AddRange(names.Data.AsSpan(i, 4));
        }

        names.Data = [.. left];
        if (left.Count > 0)
            return;
        Mp4Box all = track.Find("tref")!;
        all.Children!.Remove(names);
        if (all.Children.Count == 0)
            track.Children!.Remove(all);
    }

    private static void Name(Mp4Box track, uint id)
    {
        if (track.Find("tref") is not { } all)
        {
            int media = track.Children!.FindIndex(one => one.Type == "mdia");
            track.Children.Insert(Math.Max(media, 0), all = Mp4Box.With("tref"));
        }

        if (all.Find("chap") is { } names)
            names.Data = [.. Bytes(id), .. names.Data];
        else
            all.Children!.Add(Mp4Box.Of("chap", Bytes(id)));
    }

    private static byte[] WriteList(IReadOnlyList<AudioChapter> chapters)
    {
        using var list = new MemoryStream();
        list.Write([1, 0, 0, 0, 0, 0, 0, 0, (byte)chapters.Count]);
        Span<byte> start = stackalloc byte[8];
        foreach (AudioChapter chapter in chapters)
        {
            BinaryPrimitives.WriteInt64BigEndian(start, chapter.Start.Ticks);
            list.Write(start);
            byte[] title = Cut(chapter.Title, 255);
            list.WriteByte((byte)title.Length);
            list.Write(title);
        }

        return list.ToArray();
    }

    private static byte[] WriteText(string title)
    {
        byte[] text = Cut(title, ushort.MaxValue);
        // The last part says that the letters are UTF-8.
        return [(byte)(text.Length >> 8), (byte)text.Length, .. text, 0, 0, 0, 12, .. "encd"u8, 0, 0, 1, 0];
    }

    // Not within a letter.
    private static byte[] Cut(string text, int length)
    {
        byte[] bytes = Encoding.UTF8.GetBytes(text);
        if (bytes.Length <= length)
            return bytes;
        while ((bytes[length] & 0xC0) == 0x80)
            length--;
        return bytes[..length];
    }

    private static byte[] Times(List<(long Start, string Title)> starts, long end)
    {
        var table = new List<uint>();
        for (int i = 0; i < starts.Count; i++)
            table.AddRange([
                1,
                (uint)Math.Min((i + 1 < starts.Count ? starts[i + 1].Start : end) - starts[i].Start, uint.MaxValue),
            ]);
        return Table((uint)starts.Count, [.. table]);
    }

    private static byte[] Table(uint count, params ReadOnlySpan<uint> numbers) => Bytes([0, count, .. numbers]);

    private static byte[] Bytes(params ReadOnlySpan<uint> numbers)
    {
        var bytes = new byte[numbers.Length * 4];
        for (int i = 0; i < numbers.Length; i++)
            BinaryPrimitives.WriteUInt32BigEndian(bytes.AsSpan(i * 4), numbers[i]);
        return bytes;
    }

    // Not enabled, so that no player shows the track as subtitles.
    private static byte[] TrackHeader(uint id, uint duration) =>
        Bytes(0, 0, 0, id, 0, duration, 0, 0, 0, 0, 0x10000, 0, 0, 0, 0x10000, 0, 0, 0, 0x40000000, 0, 0);

    private static byte[] GeneralHeader() =>
        [
            .. Bytes(24),
            .. "gmin"u8,
            .. Bytes(0, 0x00408000, 0x80008000, 0),
            .. Bytes(44),
            .. "text"u8,
            0,
            1,
            .. Bytes(0, 0, 0, 1, 0, 0, 0, 0x4000),
            0,
            0,
        ];

    private static byte[] Description() =>
        [
            .. Bytes(0, 1, 59),
            .. "text"u8,
            0,
            0,
            0,
            0,
            0,
            0,
            0,
            1,
            .. Bytes(1),
            0,
            0,
            .. Bytes(0, 0, 0, 0),
            0,
            1,
            0,
            0,
            .. Bytes(0, 13),
            .. "ftab"u8,
            0,
            1,
            0,
            1,
            0,
        ];
}
