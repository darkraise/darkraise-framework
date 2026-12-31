namespace Darkraise.Documents;

/// <summary>A document of a book's reading order.</summary>
/// <param name="Path">Its path, by which <see cref="IBook.ReadResource"/> reads it.</param>
/// <param name="MediaType">Its media type, mostly <c>application/xhtml+xml</c>.</param>
public sealed record BookSection(string Path, string MediaType)
{
    /// <summary>Whether it is read in turn; notes and answers are often reached by a link only.</summary>
    public bool IsLinear { get; init; } = true;

    /// <summary>Whether it is one page of a fixed size, and not text that flows over pages.</summary>
    public bool IsFixedLayout { get; init; }
}

/// <summary>A file of a book.</summary>
/// <param name="Path">Its path, by which <see cref="IBook.ReadResource"/> reads it.</param>
/// <param name="MediaType">Its media type.</param>
public sealed record BookResource(string Path, string MediaType);

/// <summary>An entry of a table of contents.</summary>
/// <param name="Title">What it says.</param>
/// <param name="Path">The file it leads to; null for a heading that leads nowhere.</param>
/// <param name="Fragment">The place in the file; null for its beginning.</param>
/// <param name="Children">The entries under it.</param>
public sealed record BookNavigationItem(string Title, string? Path, string? Fragment, IReadOnlyList<BookNavigationItem> Children);
