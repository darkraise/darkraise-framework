namespace Darkraise.Documents;

/// <summary>What a book says about itself.</summary>
public sealed record BookMetadata
{
    /// <summary>The title; null when the book has none.</summary>
    public string? Title { get; init; }

    /// <summary>What stands under the title.</summary>
    public string? Subtitle { get; init; }

    /// <summary>The authors, then everyone else who is named.</summary>
    public IReadOnlyList<BookContributor> Contributors { get; init; } = [];

    /// <summary>The languages as BCP 47 tags, the main one first.</summary>
    public IReadOnlyList<string> Languages { get; init; } = [];

    /// <summary>The identifiers, the one that tells the book from others first.</summary>
    public IReadOnlyList<BookIdentifier> Identifiers { get; init; } = [];

    /// <summary>What the book is about.</summary>
    public IReadOnlyList<string> Subjects { get; init; } = [];

    /// <summary>A text about the book, which may have markup.</summary>
    public string? Description { get; init; }

    /// <summary>The publisher.</summary>
    public string? Publisher { get; init; }

    /// <summary>When the book was published, as it is written, often only a year.</summary>
    public string? Published { get; init; }

    /// <summary>When the file was changed last.</summary>
    public DateTimeOffset? Modified { get; init; }

    /// <summary>Who has which rights.</summary>
    public string? Rights { get; init; }

    /// <summary>The series the book belongs to.</summary>
    public BookSeries? Series { get; init; }
}

/// <summary>Someone who made a book.</summary>
/// <param name="Name">The name as it is shown.</param>
/// <param name="Role">What they did, as a MARC relator code such as <c>aut</c>, <c>trl</c> or <c>ill</c>.</param>
/// <param name="SortName">The name as it is sorted; null when it is not told.</param>
public sealed record BookContributor(string Name, string Role = BookContributor.Author, string? SortName = null)
{
    /// <summary>The role of an author.</summary>
    public const string Author = "aut";
}

/// <summary>What tells a book from others.</summary>
/// <param name="Value">The identifier as it is written.</param>
/// <param name="Scheme">What kind it is, such as <c>ISBN</c>; null when it is not told.</param>
public sealed record BookIdentifier(string Value, string? Scheme = null);

/// <summary>A series of books.</summary>
/// <param name="Name">Its name.</param>
/// <param name="Position">The place of the book in it; null when it is not told.</param>
public sealed record BookSeries(string Name, double? Position = null);
