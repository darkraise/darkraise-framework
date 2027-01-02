using System.Buffers.Binary;
using System.Globalization;
using System.Text;
using Darkraise.Imaging;
using Darkraise.IO;

namespace Darkraise.Audio.Metadata;

/// <summary>The names and texts that FLAC and Ogg files have, in the order of the file.</summary>
internal sealed class VorbisComment
{
    private const string PictureName = "METADATA_BLOCK_PICTURE";

    private static readonly string[] s_title = ["TITLE"];
    private static readonly string[] s_album = ["ALBUM"];
    private static readonly string[] s_artists = ["ARTIST"];
    private static readonly string[] s_albumArtists = ["ALBUMARTIST", "ALBUM ARTIST"];
    private static readonly string[] s_composers = ["COMPOSER"];
    private static readonly string[] s_genres = ["GENRE"];
    private static readonly string[] s_track = ["TRACKNUMBER", "TRACK"];
    private static readonly string[] s_trackCount = ["TRACKTOTAL", "TOTALTRACKS"];
    private static readonly string[] s_disc = ["DISCNUMBER", "DISC"];
    private static readonly string[] s_discCount = ["DISCTOTAL", "TOTALDISCS"];
    private static readonly string[] s_date = ["DATE", "YEAR"];
    private static readonly string[] s_comment = ["COMMENT", "DESCRIPTION"];
    private static readonly string[] s_lyrics = ["LYRICS", "UNSYNCEDLYRICS"];
    private static readonly string[] s_copyright = ["COPYRIGHT"];
    private static readonly string[] s_publisher = ["PUBLISHER", "ORGANIZATION", "LABEL"];
    private static readonly string[] s_pictures = [PictureName, "COVERART", "COVERARTMIME"];

    private static readonly string[][] s_groups =
    [
        s_title,
        s_album,
        s_artists,
        s_albumArtists,
        s_composers,
        s_genres,
        s_track,
        s_trackCount,
        s_disc,
        s_discCount,
        s_date,
        s_comment,
        s_lyrics,
        s_copyright,
        s_publisher,
    ];

    private static readonly HashSet<string> s_known = new(
        [.. s_groups.SelectMany(names => names), .. s_pictures],
        StringComparer.OrdinalIgnoreCase
    );

    // The pictures of the file as they are written there.
    private readonly Dictionary<AudioPicture, ReadOnlyMemory<byte>> _pictures = new(TagChanges.PictureComparer.Instance);

    private byte[] _vendor = [.. "Darkraise"u8];

    // A comment without a name stays as it is and is found by nobody.
    private List<(string? Name, byte[] Text)> _comments = [];

    /// <summary>What stands behind the comments: a bit that ends them, or what an encoder keeps there.</summary>
    internal byte[] Rest { get; set; } = [];

    internal static VorbisComment Parse(ReadOnlySpan<byte> data, TagSource source)
    {
        var comment = new VorbisComment { _vendor = Take(ref data).ToArray() };
        uint count = TakeNumber(ref data);
        for (uint i = 0; i < count; i++)
        {
            source.CountItem();
            byte[] text = Take(ref data).ToArray();
            int end = text.AsSpan().IndexOf((byte)'=');
            comment._comments.Add(
                (end > 0 && TagFields.Decode(Encoding.UTF8, text.AsSpan(0, end)) is { Length: > 0 } name ? name : null, text)
            );
        }

        comment.Rest = data.ToArray();
        return comment;
    }

    internal byte[] Write()
    {
        using var stream = new MemoryStream();
        Put(stream, _vendor);
        PutNumber(stream, (uint)_comments.Count);
        foreach ((_, byte[] text) in _comments)
            Put(stream, text);
        stream.Write(Rest);
        return stream.ToArray();
    }

    internal AudioTags Read(IReadOnlyList<AudioPicture> pictures, TagSource source)
    {
        (int? track, int? trackCount) = TagFields.ReadPair(First(s_track));
        (int? disc, int? discCount) = TagFields.ReadPair(First(s_disc));
        // Of several names for one thing only one counts; the texts of the others are shown as they are.
        HashSet<string> read = new(s_pictures, StringComparer.OrdinalIgnoreCase);
        read.UnionWith(s_groups.Select(NameIn).OfType<string>());
        return new()
        {
            Title = First(s_title),
            Album = First(s_album),
            Artists = All(s_artists),
            AlbumArtists = All(s_albumArtists),
            Composers = All(s_composers),
            Genres = All(s_genres),
            TrackNumber = track,
            TrackCount = trackCount ?? TagFields.ReadNumber(First(s_trackCount)),
            DiscNumber = disc,
            DiscCount = discCount ?? TagFields.ReadNumber(First(s_discCount)),
            Date = First(s_date),
            Comment = First(s_comment),
            Lyrics = First(s_lyrics),
            Copyright = First(s_copyright),
            Publisher = First(s_publisher),
            Pictures = [.. pictures, .. ReadPictures(source)],
            Chapters = ReadChapters(),
            Other = TagFields.Others(
                _comments
                    .Where(one => one.Name is not null && !read.Contains(one.Name) && ChapterOf(one.Name) is null)
                    .Select(one => (one.Name!.ToUpperInvariant(), TextOf(one)))
            ),
        };
    }

    /// <summary>Writes what differs into the comments.</summary>
    /// <param name="changes">What differs.</param>
    /// <param name="withPictures">Whether the pictures are comments too. In FLAC they have blocks of their own.</param>
    internal void Apply(TagChanges changes, bool withPictures)
    {
        AudioTags tags = changes.After;
        Set(changes.Title, s_title, tags.Title);
        Set(changes.Album, s_album, tags.Album);
        Set(changes.Artists, s_artists, tags.Artists);
        Set(changes.AlbumArtists, s_albumArtists, tags.AlbumArtists);
        Set(changes.Composers, s_composers, tags.Composers);
        Set(changes.Genres, s_genres, tags.Genres);
        Set(changes.Track, s_track, tags.TrackNumber is { } track ? TagFields.Write(track) : null);
        Set(changes.Track, s_trackCount, tags.TrackCount is { } tracks ? TagFields.Write(tracks) : null);
        Set(changes.Disc, s_disc, tags.DiscNumber is { } disc ? TagFields.Write(disc) : null);
        Set(changes.Disc, s_discCount, tags.DiscCount is { } discs ? TagFields.Write(discs) : null);
        Set(changes.Date, s_date, tags.Date);
        Set(changes.Comment, s_comment, tags.Comment);
        Set(changes.Lyrics, s_lyrics, tags.Lyrics);
        Set(changes.Copyright, s_copyright, tags.Copyright);
        Set(changes.Publisher, s_publisher, tags.Publisher);
        Set(
            changes.Pictures,
            s_pictures,
            withPictures
                ?
                [
                    .. tags.Pictures.Select(one =>
                        Convert.ToBase64String(
                            _pictures.TryGetValue(one, out ReadOnlyMemory<byte> block) ? block.Span : WritePicture(one)
                        )
                    ),
                ]
                : []
        );
        TagFields.Replace(
            _comments,
            one => one.Name,
            [.. changes.Other.Select(name => (name, MakeOther(name, changes.ValuesOf(name))))]
        );

        if (!changes.Chapters)
            return;
        Dictionary<TimeSpan, List<(string Suffix, string Text)>> others = TakeChapters();
        int number = 0;
        foreach (AudioChapter chapter in tags.Chapters)
        {
            string name = string.Create(CultureInfo.InvariantCulture, $"CHAPTER{++number:000}");
            string start = string.Create(
                CultureInfo.InvariantCulture,
                $"{(int)chapter.Start.TotalHours:00}:{chapter.Start.Minutes:00}:{chapter.Start.Seconds:00}.{chapter.Start.Milliseconds:000}"
            );
            Add(name, start);
            Add(name + "NAME", chapter.Title);
            if (!others.Remove(chapter.Start, out List<(string Suffix, string Text)>? kept))
                continue;
            foreach ((string suffix, string text) in kept)
                Add(name + suffix, text);
        }
    }

    private (string? Name, byte[] Text)[] MakeOther(string name, IReadOnlyList<string> texts)
    {
        if (texts.Count == 0)
            return [];
        if (name.AsSpan().IndexOfAnyExceptInRange(' ', '}') >= 0 || name.Contains('=', StringComparison.Ordinal))
            throw new ArgumentException($"A Vorbis comment cannot have the name '{name}'.", nameof(name));
        if (ChapterOf(name) is not null || (s_known.Contains(name) && !IsHidden(name)))
            throw new ArgumentException($"'{name}' has a property of its own.", nameof(name));
        return [.. texts.Select(text => Make(name, text))];
    }

    // Whether the file has a name that counts before this one for the same thing.
    private bool IsHidden(string name) =>
        s_groups.FirstOrDefault(names => names.Contains(name, StringComparer.OrdinalIgnoreCase)) is { } names
        && names.TakeWhile(one => !one.Equals(name, StringComparison.OrdinalIgnoreCase)).Any(Has);

    // Takes the chapters out, and gives back what they have besides their titles, by their starts.
    private Dictionary<TimeSpan, List<(string Suffix, string Text)>> TakeChapters()
    {
        var starts = new Dictionary<int, TimeSpan>();
        var others = new Dictionary<TimeSpan, List<(string, string)>>();
        foreach ((string? Name, byte[] Text) one in _comments)
        {
            if (one.Name is not null && ChapterOf(one.Name) is (var number, "") && ReadTime(TextOf(one)) is { } start)
                starts.TryAdd(number, start);
        }

        foreach ((string? Name, byte[] Text) one in _comments)
        {
            if (
                one.Name is null
                || ChapterOf(one.Name) is not (var number, { Length: > 0 } suffix)
                || suffix.Equals("NAME", StringComparison.OrdinalIgnoreCase)
                || !starts.TryGetValue(number, out TimeSpan start)
            )
                continue;
            if (!others.TryGetValue(start, out List<(string, string)>? all))
                others.Add(start, all = []);
            all.Add((suffix, TextOf(one)));
        }

        _comments.RemoveAll(one => one.Name is not null && ChapterOf(one.Name) is not null);
        return others;
    }

    private static string TextOf((string? Name, byte[] Text) comment) =>
        TagFields.Decode(Encoding.UTF8, comment.Text.AsSpan(comment.Text.AsSpan().IndexOf((byte)'=') + 1));

    private bool Has(string name) => _comments.Any(one => name.Equals(one.Name, StringComparison.OrdinalIgnoreCase));

    // Of several names for one thing, the first that the file has counts.
    private string? NameIn(string[] names) => names.FirstOrDefault(Has);

    private string[] All(string[] names) =>
        NameIn(names) is { } name
            ? [.. _comments.Where(one => name.Equals(one.Name, StringComparison.OrdinalIgnoreCase)).Select(TextOf)]
            : [];

    private string? First(string[] names) => All(names).FirstOrDefault();

    private void Set(bool isChanged, string[] names, string? text) => Set(isChanged, names, text is null ? [] : [text]);

    // Without a new text all names go, or the next one would count.
    private void Set(bool isChanged, string[] names, IReadOnlyList<string> texts)
    {
        if (!isChanged)
            return;
        string name = NameIn(names) ?? names[0];
        string[] old = texts.Count == 0 || names == s_pictures ? names : [name];
        int at = _comments.FindIndex(IsOld);
        _comments.RemoveAll(IsOld);
        _comments.InsertRange(
            at < 0 ? _comments.Count : at,
            texts.Select(text => Make(names == s_pictures ? PictureName : name, text))
        );

        bool IsOld((string? Name, byte[] Text) one) => old.Contains(one.Name, StringComparer.OrdinalIgnoreCase);
    }

    private void Add(string name, string text) => _comments.Add(Make(name, text));

    private static (string? Name, byte[] Text) Make(string name, string text) => (name, Encoding.UTF8.GetBytes($"{name}={text}"));

    private List<AudioPicture> ReadPictures(TagSource source)
    {
        var pictures = new List<AudioPicture>();
        foreach ((string? name, byte[] text) comment in _comments)
        {
            bool isPlain = "COVERART".Equals(comment.name, StringComparison.OrdinalIgnoreCase);
            if (!isPlain && !PictureName.Equals(comment.name, StringComparison.OrdinalIgnoreCase))
                continue;
            source.CountBytes(comment.text.Length);
            var data = new byte[comment.text.Length / 4 * 3 + 3];
            if (!LenientBase64.TryDecode(TextOf(comment), data, out int length))
                continue;
            ReadOnlyMemory<byte> bytes = data.AsMemory(0, length);
            if (!isPlain)
            {
                if (ReadPicture(bytes) is not { } picture)
                    continue;
                pictures.Add(picture);
                _pictures.TryAdd(picture, bytes);
            }
            else if (AudioPicture.FindMediaType(bytes.Span) is { } mediaType)
                pictures.Add(new(AudioPictureKind.FrontCover, mediaType, bytes));
        }

        return pictures;
    }

    /// <summary>Reads a picture as FLAC has it.</summary>
    /// <returns>The picture, or null if it is damaged.</returns>
    internal static AudioPicture? ReadPicture(ReadOnlyMemory<byte> block)
    {
        ReadOnlySpan<byte> data = block.Span;
        if (!TryNumber(ref data, out uint kind) || !TryBytes(ref data, out ReadOnlySpan<byte> mediaType))
            return null;
        if (!TryBytes(ref data, out ReadOnlySpan<byte> description) || data.Length < 16)
            return null;
        data = data[16..];
        if (!TryNumber(ref data, out uint length))
            return null;
        // Some programs count wrongly where the picture is the last thing in its block.
        int size = (int)Math.Min(length, (uint)data.Length);
        return new(
            kind <= (uint)AudioPictureKind.PublisherLogo ? (AudioPictureKind)kind : AudioPictureKind.Other,
            TagFields.Decode(Encoding.Latin1, mediaType),
            block.Slice(block.Length - data.Length, size)
        )
        {
            Description = TagFields.Decode(Encoding.UTF8, description),
        };

        static bool TryNumber(ref ReadOnlySpan<byte> data, out uint number)
        {
            bool isThere = BinaryPrimitives.TryReadUInt32BigEndian(data, out number);
            if (isThere)
                data = data[4..];
            return isThere;
        }

        static bool TryBytes(ref ReadOnlySpan<byte> data, out ReadOnlySpan<byte> bytes)
        {
            bytes = default;
            if (!TryNumber(ref data, out uint length) || length > (uint)data.Length)
                return false;
            bytes = data[..(int)length];
            data = data[(int)length..];
            return true;
        }
    }

    internal static byte[] WritePicture(AudioPicture picture)
    {
        byte[] mediaType = Encoding.Latin1.GetBytes(picture.MediaType);
        byte[] description = Encoding.UTF8.GetBytes(picture.Description);
        var block = new byte[32 + mediaType.Length + description.Length + picture.Data.Length];
        Span<byte> left = block;
        Put(ref left, (uint)picture.Kind);
        Put(ref left, (uint)mediaType.Length);
        mediaType.CopyTo(left);
        left = left[mediaType.Length..];
        Put(ref left, (uint)description.Length);
        description.CopyTo(left);
        // The size and the colours are 0: unknown.
        left = left[(description.Length + 16)..];
        Put(ref left, (uint)picture.Data.Length);
        picture.Data.Span.CopyTo(left);
        return block;

        static void Put(ref Span<byte> left, uint number)
        {
            BinaryPrimitives.WriteUInt32BigEndian(left, number);
            left = left[4..];
        }
    }

    private List<AudioChapter> ReadChapters()
    {
        var starts = new SortedDictionary<int, TimeSpan>();
        var titles = new Dictionary<int, string>();
        foreach ((string? Name, byte[] Text) comment in _comments)
        {
            if (comment.Name is null || ChapterOf(comment.Name) is not { } chapter)
                continue;
            if (chapter.Suffix.Length == 0)
            {
                if (ReadTime(TextOf(comment)) is { } start)
                    starts.TryAdd(chapter.Number, start);
            }
            else if (chapter.Suffix.Equals("NAME", StringComparison.OrdinalIgnoreCase))
                titles.TryAdd(chapter.Number, TextOf(comment));
        }

        return
        [
            .. starts.Select(one => new AudioChapter(one.Value, titles.GetValueOrDefault(one.Key, ""))).OrderBy(one => one.Start),
        ];
    }

    // CHAPTER001, CHAPTER001NAME, CHAPTER001URL.
    private static (int Number, string Suffix)? ChapterOf(string name)
    {
        if (!name.StartsWith("CHAPTER", StringComparison.OrdinalIgnoreCase))
            return null;
        int end = 7;
        while (end < name.Length && end < 14 && char.IsAsciiDigit(name[end]))
            end++;
        return end is 7 ? null : (int.Parse(name.AsSpan(7, end - 7), CultureInfo.InvariantCulture), name[end..]);
    }

    private static TimeSpan? ReadTime(string text)
    {
        string[] parts = text.Trim().Split(':');
        return
            parts.Length == 3
            && uint.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out uint hours)
            && uint.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out uint minutes)
            && decimal.TryParse(parts[2], NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out decimal seconds)
            && hours < 10_000
            && minutes < 60
            && seconds < 60
            ? TimeSpan.FromHours((int)hours)
                + TimeSpan.FromMinutes(minutes)
                + TimeSpan.FromTicks((long)(seconds * TimeSpan.TicksPerSecond))
            : null;
    }

    private static uint TakeNumber(ref ReadOnlySpan<byte> data)
    {
        if (!BinaryPrimitives.TryReadUInt32LittleEndian(data, out uint number))
            throw new MalformedFileException("The comments of the file are cut off.");
        data = data[4..];
        return number;
    }

    private static ReadOnlySpan<byte> Take(ref ReadOnlySpan<byte> data)
    {
        uint length = TakeNumber(ref data);
        if (length > (uint)data.Length)
            throw new MalformedFileException("The comments of the file are cut off.");
        ReadOnlySpan<byte> taken = data[..(int)length];
        data = data[(int)length..];
        return taken;
    }

    private static void PutNumber(MemoryStream stream, uint number)
    {
        Span<byte> bytes = stackalloc byte[4];
        BinaryPrimitives.WriteUInt32LittleEndian(bytes, number);
        stream.Write(bytes);
    }

    private static void Put(MemoryStream stream, ReadOnlySpan<byte> bytes)
    {
        PutNumber(stream, (uint)bytes.Length);
        stream.Write(bytes);
    }
}
