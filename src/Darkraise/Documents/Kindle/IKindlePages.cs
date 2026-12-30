namespace Darkraise.Documents.Kindle.Mobi;

/// <summary>The documents of a book, made of its text.</summary>
internal interface IMobiPages
{
    IReadOnlyList<BookSection> Sections { get; }

    /// <summary>The styles and drawings that are part of the text.</summary>
    IReadOnlyList<BookResource> Resources { get; }

    IReadOnlyList<BookNavigationItem> Navigation { get; }

    /// <summary>A document, a style or a drawing; null when there is none of the name.</summary>
    byte[]? Read(string path);
}
