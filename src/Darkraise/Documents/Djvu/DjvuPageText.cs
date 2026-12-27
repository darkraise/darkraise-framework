using Darkraise.Imaging.Primitives;

namespace Darkraise.Documents.Djvu;

/// <summary>What a <see cref="DjvuTextZone"/> is.</summary>
public enum DjvuTextZoneKind
{
    /// <summary>The whole page.</summary>
    Page = 1,

    /// <summary>A column.</summary>
    Column = 2,

    /// <summary>A region of a column.</summary>
    Region = 3,

    /// <summary>A paragraph.</summary>
    Paragraph = 4,

    /// <summary>A line.</summary>
    Line = 5,

    /// <summary>A word.</summary>
    Word = 6,

    /// <summary>A letter.</summary>
    Character = 7,
}

/// <summary>A piece of a page's text and where it stands.</summary>
/// <param name="Kind">What it is.</param>
/// <param name="Bounds">Its place in pixels of the page as it is shown, from the upper left corner.</param>
/// <param name="Start">Where it begins in <see cref="DjvuPageText.Text"/>.</param>
/// <param name="Length">How long it is there.</param>
/// <param name="Children">The smaller pieces it is made of.</param>
public sealed record DjvuTextZone(
    DjvuTextZoneKind Kind,
    RectI Bounds,
    int Start,
    int Length,
    IReadOnlyList<DjvuTextZone> Children
);

/// <summary>The text of a page, as whoever made the file recognised it.</summary>
/// <param name="Text">All of it; columns, regions, paragraphs and lines end with a line feed.</param>
/// <param name="Root">The whole page with the places of its pieces; null when the file has none.</param>
public sealed record DjvuPageText(string Text, DjvuTextZone? Root)
{
    /// <summary>A page without text.</summary>
    public static DjvuPageText Empty { get; } = new("", null);

    /// <summary>The text of a piece.</summary>
    /// <param name="zone">One of the pieces of <see cref="Root"/>.</param>
    /// <exception cref="ArgumentOutOfRangeException">The piece is not of this text.</exception>
    public string GetText(DjvuTextZone zone)
    {
        ArgumentNullException.ThrowIfNull(zone);
        return Text.Substring(zone.Start, zone.Length);
    }
}
