using System.Buffers.Binary;
using System.Globalization;
using System.Text;
using Darkraise.Audio.Metadata.Id3;

namespace Darkraise.Audio.Metadata.Mp4;

/// <summary>The list of tags that iTunes made up, and that all programs follow.</summary>
internal sealed class Mp4Items(List<Mp4Box> items)
{
    private const string Free = "----";
    private const string Apple = "com.apple.iTunes";
    private const int TextType = 1;
    private const int WideTextType = 2;
    private const int NumberType = 21;

    // The numbers, with how many bytes they have.
    private static readonly Dictionary<string, int> s_numbers = new(StringComparer.Ordinal)
    {
        ["tmpo"] = 2,
        ["cpil"] = 1,
        ["pgap"] = 1,
        ["pcst"] = 1,
        ["hdvd"] = 1,
        ["stik"] = 1,
        ["rtng"] = 1,
        ["shwm"] = 1,
        ["akID"] = 1,
        ["tvsn"] = 4,
        ["tves"] = 4,
        ["cnID"] = 4,
        ["atID"] = 4,
        ["geID"] = 4,
        ["sfID"] = 4,
        ["cmID"] = 4,
        ["plID"] = 8,
        ["\u00A9mvi"] = 2,
        ["\u00A9mvc"] = 2,
    };

    // The texts whose type does not begin with ©.
    private static readonly HashSet<string> s_texts =
    [
        "desc",
        "ldes",
        "sdes",
        "tvsh",
        "tven",
        "tvnn",
        "soal",
        "soar",
        "soaa",
        "sonm",
        "soco",
        "sosn",
        "catg",
        "keyw",
        "purd",
        "purl",
        "egid",
        "apID",
        "xid ",
        "ownr",
    ];

    private static readonly HashSet<string> s_known =
    [
        "\u00A9nam",
        "\u00A9alb",
        "\u00A9ART",
        "aART",
        "\u00A9wrt",
        "\u00A9gen",
        "gnre",
        "trkn",
        "disk",
        "\u00A9day",
        "\u00A9cmt",
        "\u00A9lyr",
        "cprt",
        "\u00A9pub",
        "covr",
    ];

    internal AudioTags Read(IReadOnlyList<AudioChapter> chapters)
    {
        (int? track, int? trackCount) = Pair("trkn");
        (int? disc, int? discCount) = Pair("disk");
        var others = new List<(string, string)>();
        foreach (Mp4Box item in items)
        {
            if (s_known.Contains(item.Type))
                continue;
            if (NameOf(item) is { } name)
                others.AddRange(Values(item).Select(text => (name, text)));
        }

        string[] genres = All("\u00A9gen");
        return new()
        {
            Title = First("\u00A9nam"),
            Album = First("\u00A9alb"),
            Artists = All("\u00A9ART"),
            AlbumArtists = All("aART"),
            Composers = All("\u00A9wrt"),
            Genres = genres.Length > 0 ? genres : OldGenre(),
            TrackNumber = track,
            TrackCount = trackCount,
            DiscNumber = disc,
            DiscCount = discCount,
            Date = First("\u00A9day"),
            Comment = First("\u00A9cmt"),
            Lyrics = First("\u00A9lyr"),
            Copyright = First("cprt"),
            Publisher = First("\u00A9pub"),
            Pictures =
            [
                .. items.Where(item => item.Type == "covr").SelectMany(DataOf).Select(ReadPicture).OfType<AudioPicture>(),
            ],
            Chapters = chapters,
            Other = TagFields.Others(others),
        };
    }

    // The name of a free field, or the type of another one. No name has the character 0, so a damaged type is not shown.
    private static string? NameOf(Mp4Box item)
    {
        if (item.Type != Free)
            return item.Type.Contains('\0') ? null : item.Type;
        if (TextIn("name") is not { Length: > 0 } name)
            return null;
        return TextIn("mean") is { } space && space != Apple ? $"{space}:{name}" : name;

        string? TextIn(string type) =>
            item.Find(type)?.Data is { Length: > 4 } data ? TagFields.Decode(Encoding.UTF8, data.AsSpan(4)) : null;
    }

    private static IEnumerable<(int Type, ReadOnlyMemory<byte> Value)> DataOf(Mp4Box item) =>
        (item.Children ?? [])
            .Where(one => one.Type == "data" && one.Data.Length >= 8)
            .Select(one =>
                (BinaryPrimitives.ReadInt32BigEndian(one.Data) & 0xFFFFFF, (ReadOnlyMemory<byte>)one.Data.AsMemory(8))
            );

    private static IEnumerable<string> Values(Mp4Box item)
    {
        foreach ((int type, ReadOnlyMemory<byte> value) in DataOf(item))
        {
            if (type is TextType || (type == 0 && s_texts.Contains(item.Type)))
                yield return TagFields.Decode(Encoding.UTF8, value.Span);
            else if (type == WideTextType)
                yield return TagFields.Decode(Encoding.BigEndianUnicode, value.Span);
            else if ((type == NumberType || s_numbers.ContainsKey(item.Type)) && value.Length is > 0 and <= 8)
            {
                long number = (sbyte)value.Span[0];
                foreach (byte digit in value.Span[1..])
                    number = (number << 8) | digit;
                yield return number.ToString(CultureInfo.InvariantCulture);
            }
        }
    }

    private string[] All(string type) =>
        [.. items.Where(item => item.Type == type).SelectMany(DataOf).Where(one => one.Value.Length > 0).Select(ReadText)];

    private static string ReadText((int Type, ReadOnlyMemory<byte> Value) data) =>
        TagFields.Decode(data.Type == WideTextType ? Encoding.BigEndianUnicode : Encoding.UTF8, data.Value.Span);

    private string? First(string type) => All(type).FirstOrDefault();

    private ReadOnlyMemory<byte> FirstData(string type) =>
        items.Where(item => item.Type == type).SelectMany(DataOf).FirstOrDefault().Value;

    private (int?, int?) Pair(string type)
    {
        ReadOnlySpan<byte> data = FirstData(type).Span;
        return (Number(data, 2), Number(data, 4));

        static int? Number(ReadOnlySpan<byte> data, int at) =>
            data.Length >= at + 2 && BinaryPrimitives.ReadUInt16BigEndian(data[at..]) is > 0 and var number ? number : null;
    }

    // One more than the number that ID3 has.
    private string[] OldGenre() =>
        FirstData("gnre").Span is [var high, var low, ..] && Id3Genres.NameOf((high << 8) + low - 1) is { } name ? [name] : [];

    private static AudioPicture? ReadPicture((int Type, ReadOnlyMemory<byte> Value) data) =>
        data.Value.Length == 0
            ? null
            : new(
                AudioPictureKind.FrontCover,
                AudioPicture.FindMediaType(data.Value.Span)
                    ?? data.Type switch
                    {
                        13 => "image/jpeg",
                        14 => "image/png",
                        _ => "application/octet-stream",
                    },
                data.Value
            );

    internal void Apply(TagChanges changes)
    {
        AudioTags tags = changes.After;
        SetText(changes.Title, "\u00A9nam", tags.Title);
        SetText(changes.Album, "\u00A9alb", tags.Album);
        SetTexts(changes.Artists, "\u00A9ART", tags.Artists);
        SetTexts(changes.AlbumArtists, "aART", tags.AlbumArtists);
        SetTexts(changes.Composers, "\u00A9wrt", tags.Composers);
        if (changes.Genres)
            items.RemoveAll(item => item.Type == "gnre");
        SetTexts(changes.Genres, "\u00A9gen", tags.Genres);
        SetPair(changes.Track, "trkn", tags.TrackNumber, tags.TrackCount, 8);
        SetPair(changes.Disc, "disk", tags.DiscNumber, tags.DiscCount, 6);
        SetText(changes.Date, "\u00A9day", tags.Date);
        SetText(changes.Comment, "\u00A9cmt", tags.Comment);
        SetText(changes.Lyrics, "\u00A9lyr", tags.Lyrics);
        SetText(changes.Copyright, "cprt", tags.Copyright);
        SetText(changes.Publisher, "\u00A9pub", tags.Publisher);
        if (changes.Pictures)
            Replace(
                item => item.Type == "covr",
                tags.Pictures.Count == 0
                    ? null
                    : Mp4Box.With("covr", [.. tags.Pictures.Select(one => Data(TypeOf(one), one.Data.Span))])
            );
        if (changes.Other.Count == 0)
            return;
        var old = new Dictionary<string, Mp4Box>(StringComparer.OrdinalIgnoreCase);
        foreach (Mp4Box item in items)
        {
            if (NameOf(item) is { } name)
                old.TryAdd(name, item);
        }

        TagFields.Replace(
            items,
            item => s_known.Contains(item.Type) ? null : NameOf(item),
            [.. changes.Other.Select(name => (name, MakeOther(name, changes.ValuesOf(name), old.GetValueOrDefault(name))))]
        );
    }

    private static int TypeOf(AudioPicture picture) =>
        AudioPicture.FindMediaType(picture.Data.Span) switch
        {
            "image/jpeg" => 13,
            "image/png" => 14,
            "image/gif" => 12,
            "image/bmp" => 27,
            _ => 0,
        };

    private static Mp4Box Data(int type, ReadOnlySpan<byte> value)
    {
        var data = new byte[8 + value.Length];
        BinaryPrimitives.WriteInt32BigEndian(data, type);
        value.CopyTo(data.AsSpan(8));
        return Mp4Box.Of("data", data);
    }

    private void Replace(Predicate<Mp4Box> isOld, Mp4Box? item)
    {
        int at = items.FindIndex(isOld);
        items.RemoveAll(isOld);
        if (item is not null)
            items.Insert(at < 0 ? items.Count : at, item);
    }

    private void SetText(bool isChanged, string type, string? text) => SetTexts(isChanged, type, text is null ? [] : [text]);

    private void SetTexts(bool isChanged, string type, IReadOnlyList<string> texts)
    {
        if (isChanged)
            Replace(item => item.Type == type, texts.Count == 0 ? null : Mp4Box.With(type, [.. texts.Select(Text)]));
    }

    private static Mp4Box Text(string text) => Data(TextType, Encoding.UTF8.GetBytes(text));

    private void SetPair(bool isChanged, string type, int? number, int? count, int length)
    {
        if (!isChanged)
            return;
        Span<byte> pair = stackalloc byte[length];
        pair.Clear();
        BinaryPrimitives.WriteUInt16BigEndian(pair[2..], (ushort)(number ?? 0));
        BinaryPrimitives.WriteUInt16BigEndian(pair[4..], (ushort)(count ?? 0));
        Replace(item => item.Type == type, number is null && count is null ? null : Mp4Box.With(type, Data(0, pair)));
    }

    private static Mp4Box[] MakeOther(string name, IReadOnlyList<string> texts, Mp4Box? old)
    {
        if (texts.Count == 0)
            return [];
        // A name that the file has in another space than its letters tell.
        if (old?.Type == Free)
            return [Mp4Box.With(Free, [.. old.Children!.Where(one => one.Type is "mean" or "name"), .. texts.Select(Text)])];
        // The types tell upper from lower case, but the names of the texts do not.
        string? type =
            old?.Type
            ?? s_texts.Concat(s_numbers.Keys).FirstOrDefault(one => one.Equals(name, StringComparison.OrdinalIgnoreCase))
            ?? (name is ['\u00A9', _, _, _] && name.All(letter => letter <= '\u00FF') ? name : null);
        if (s_known.Contains(type ?? name))
            throw new ArgumentException($"'{name}' has a property of its own.", nameof(name));
        return
        [
            type is null
                ? Mp4Box.With(Free, [.. NamesOf(name), .. texts.Select(Text)])
                : Mp4Box.With(
                    type,
                    [
                        .. texts.Select(text =>
                            s_numbers.TryGetValue(type, out int length) ? Number(name, text, length) : Text(text)
                        ),
                    ]
                ),
        ];
    }

    private static Mp4Box[] NamesOf(string name)
    {
        int colon = name.IndexOf(':', StringComparison.Ordinal);
        // A name with a space of its own, which is one of a domain.
        bool hasSpace = colon > 0 && name.AsSpan(0, colon).Contains('.');
        return
        [
            Mp4Box.Of("mean", [0, 0, 0, 0, .. Encoding.UTF8.GetBytes(hasSpace ? name[..colon] : Apple)]),
            Mp4Box.Of("name", [0, 0, 0, 0, .. Encoding.UTF8.GetBytes(hasSpace ? name[(colon + 1)..] : name)]),
        ];
    }

    private static Mp4Box Number(string name, string text, int length)
    {
        if (
            !long.TryParse(text, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out long number)
            || (length < 8 && (number >> (length * 8 - 1)) is not (0 or -1))
        )
            throw new ArgumentException(
                $"'{name}' is a number of {length} bytes in an MP4 file, and not '{text}'.",
                nameof(text)
            );
        Span<byte> bytes = stackalloc byte[8];
        BinaryPrimitives.WriteInt64BigEndian(bytes, number);
        return Data(NumberType, bytes[(8 - length)..]);
    }
}
