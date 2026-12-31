namespace Darkraise.Audio.Metadata;

/// <summary>
/// What an audio file says about itself. It does not change: make another with <c>with</c> and give it to
/// <see cref="AudioTagFile"/>, which writes what differs and leaves the rest of the file's tags as it is.
/// </summary>
public sealed record AudioTags
{
    /// <summary>The name of the piece, or of the book for one that is a single file.</summary>
    public string? Title { get; init; }

    /// <summary>The name of the album, or of the book for one in several files.</summary>
    public string? Album { get; init; }

    /// <summary>Who performs, or wrote the book.</summary>
    public IReadOnlyList<string> Artists { get; init; } = [];

    /// <summary>Whose album it is.</summary>
    public IReadOnlyList<string> AlbumArtists { get; init; } = [];

    /// <summary>Who composed the music; audio books often name their readers here.</summary>
    public IReadOnlyList<string> Composers { get; init; } = [];

    /// <summary>The genres by their names, also where the file holds numbers.</summary>
    public IReadOnlyList<string> Genres { get; init; } = [];

    /// <summary>The place on the disc, from 1.</summary>
    public int? TrackNumber { get; init; }

    /// <summary>How many pieces the disc has.</summary>
    public int? TrackCount { get; init; }

    /// <summary>The disc, from 1.</summary>
    public int? DiscNumber { get; init; }

    /// <summary>How many discs there are.</summary>
    public int? DiscCount { get; init; }

    /// <summary>When it came out: <c>2004</c>, <c>2004-05</c>, <c>2004-05-03</c>, or what else the file says.</summary>
    public string? Date { get; init; }

    /// <summary>The year in <see cref="Date"/>, if it begins with one.</summary>
    public int? Year =>
        Date is { Length: >= 4 } date
        && date.AsSpan(0, 4).IndexOfAnyExceptInRange('0', '9') < 0
        && (date.Length == 4 || !char.IsAsciiDigit(date[4]))
            ? int.Parse(date.AsSpan(0, 4), System.Globalization.CultureInfo.InvariantCulture)
            : null;

    /// <summary>A comment without a name of its own.</summary>
    public string? Comment { get; init; }

    /// <summary>The words, without times.</summary>
    public string? Lyrics { get; init; }

    /// <summary>Who holds the rights.</summary>
    public string? Copyright { get; init; }

    /// <summary>The label or the publisher.</summary>
    public string? Publisher { get; init; }

    /// <summary>The pictures in the order of the file.</summary>
    public IReadOnlyList<AudioPicture> Pictures { get; init; } = [];

    /// <summary>The chapters by their start.</summary>
    public IReadOnlyList<AudioChapter> Chapters { get; init; } = [];

    /// <summary>
    /// The other texts by the names the file has for them: the name of a Vorbis comment, of a user text of ID3 or of a free
    /// field of MP4, or the four letters of a frame or an atom, such as <c>TBPM</c> and <c>©nrt</c>. Upper and lower case are
    /// the same. What is no text or number is not here, and stays in the file.
    /// </summary>
    public IReadOnlyDictionary<string, IReadOnlyList<string>> Other { get; init; } =
        System.Collections.ObjectModel.ReadOnlyDictionary<string, IReadOnlyList<string>>.Empty;

    /// <summary>The front cover, or the first picture if none says it is one.</summary>
    public AudioPicture? Cover =>
        Pictures.FirstOrDefault(one => one.Kind is AudioPictureKind.FrontCover) ?? (Pictures.Count > 0 ? Pictures[0] : null);
}
