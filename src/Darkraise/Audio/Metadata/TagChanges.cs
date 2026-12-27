namespace Darkraise.Audio.Metadata;

/// <summary>What differs between the tags that a file has and those it shall have.</summary>
internal sealed class TagChanges
{
    // What the caller calls them.
    private const string ArgumentName = "tags";

    private readonly Dictionary<string, IReadOnlyList<string>> _others;

    internal TagChanges(AudioTags before, AudioTags after)
    {
        Before = before;
        After = after;
        _others = ByName(after);
        Dictionary<string, IReadOnlyList<string>> others = ByName(before);
        Title = before.Title != after.Title;
        Album = before.Album != after.Album;
        Artists = !before.Artists.SequenceEqual(after.Artists);
        AlbumArtists = !before.AlbumArtists.SequenceEqual(after.AlbumArtists);
        Composers = !before.Composers.SequenceEqual(after.Composers);
        Genres = !before.Genres.SequenceEqual(after.Genres);
        Track = (before.TrackNumber, before.TrackCount) != (after.TrackNumber, after.TrackCount);
        Disc = (before.DiscNumber, before.DiscCount) != (after.DiscNumber, after.DiscCount);
        Date = before.Date != after.Date;
        Comment = before.Comment != after.Comment;
        Lyrics = before.Lyrics != after.Lyrics;
        Copyright = before.Copyright != after.Copyright;
        Publisher = before.Publisher != after.Publisher;
        Pictures = !before.Pictures.SequenceEqual(after.Pictures, PictureComparer.Instance);
        Chapters = !before.Chapters.SequenceEqual(after.Chapters);
        Other =
        [
            .. others
                .Keys.Union(_others.Keys, StringComparer.OrdinalIgnoreCase)
                .Where(name => !others.GetValueOrDefault(name, []).SequenceEqual(_others.GetValueOrDefault(name, []))),
        ];
        IsEmpty =
            !(Title || Album || Artists || AlbumArtists || Composers || Genres || Track || Disc || Date || Comment || Lyrics)
            && !(Copyright || Publisher || Pictures || Chapters)
            && Other.Count == 0;
    }

    internal AudioTags Before { get; }

    internal AudioTags After { get; }

    internal bool Title { get; }

    internal bool Album { get; }

    internal bool Artists { get; }

    internal bool AlbumArtists { get; }

    internal bool Composers { get; }

    internal bool Genres { get; }

    internal bool Track { get; }

    internal bool Disc { get; }

    internal bool Date { get; }

    internal bool Comment { get; }

    internal bool Lyrics { get; }

    internal bool Copyright { get; }

    internal bool Publisher { get; }

    internal bool Pictures { get; }

    internal bool Chapters { get; }

    /// <summary>The names whose texts differ.</summary>
    internal IReadOnlyList<string> Other { get; }

    internal bool IsEmpty { get; }

    /// <summary>The other texts of a name after the change.</summary>
    internal IReadOnlyList<string> ValuesOf(string name) => _others.GetValueOrDefault(name, []);

    // The caller's dictionary may tell upper from lower case.
    private static Dictionary<string, IReadOnlyList<string>> ByName(AudioTags tags)
    {
        var all = new Dictionary<string, IReadOnlyList<string>>(StringComparer.OrdinalIgnoreCase);
        foreach ((string name, IReadOnlyList<string> texts) in tags.Other)
            all.TryAdd(name, texts);
        return all;
    }

    /// <summary>Refuses what no file can hold.</summary>
    internal void Check()
    {
        AudioTags tags = After;
        foreach (
            string? text in new[] { tags.Title, tags.Album, tags.Date, tags.Comment, tags.Lyrics, tags.Copyright, tags.Publisher }
                .Concat(tags.Artists)
                .Concat(tags.AlbumArtists)
                .Concat(tags.Composers)
                .Concat(tags.Genres)
                .Concat(tags.Chapters.Select(one => one.Title))
                .Concat(tags.Pictures.SelectMany(one => new[] { one.MediaType, one.Description }))
                .Concat(tags.Other.Keys)
                .Concat(tags.Other.Values.SelectMany(one => one))
        )
        {
            if (text?.Contains('\0') is true)
                throw new ArgumentException(
                    "A text of the tags has the character 0, which ends texts in many files.",
                    ArgumentName
                );
        }

        if (tags.Other.Keys.Any(string.IsNullOrEmpty))
            throw new ArgumentException("One of the other texts has no name.", ArgumentName);
        foreach (int? number in new[] { tags.TrackNumber, tags.TrackCount, tags.DiscNumber, tags.DiscCount })
        {
            if (number is < 0 or > ushort.MaxValue)
                throw new ArgumentException("The numbers of tracks and discs go from 0 to 65535.", ArgumentName);
        }

        if (!Chapters)
            return;
        TimeSpan last = TimeSpan.Zero;
        foreach (AudioChapter chapter in tags.Chapters)
        {
            if (chapter.Start < last || chapter.Start.TotalMilliseconds >= uint.MaxValue)
                throw new ArgumentException(
                    "The chapters are not in their order, or one starts after more than 49 days.",
                    ArgumentName
                );
            last = chapter.Start;
        }
    }

    internal sealed class PictureComparer : IEqualityComparer<AudioPicture>
    {
        internal static readonly PictureComparer Instance = new();

        public bool Equals(AudioPicture? x, AudioPicture? y) =>
            x is not null
            && y is not null
            && x.Kind == y.Kind
            && x.MediaType == y.MediaType
            && x.Description == y.Description
            && x.Data.Span.SequenceEqual(y.Data.Span);

        public int GetHashCode(AudioPicture one)
        {
            var hash = new HashCode();
            hash.Add((one.Kind, one.MediaType, one.Description));
            hash.AddBytes(one.Data.Span);
            return hash.ToHashCode();
        }
    }
}
