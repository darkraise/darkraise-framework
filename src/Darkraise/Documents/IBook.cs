namespace Darkraise.Documents;

/// <summary>
/// A book of any format, as what shows or converts books needs it: XHTML documents in reading order, the files they use, and
/// a table of contents. Paths are those inside the book, with <c>/</c>, not escaped, and without one at the start.
/// </summary>
public interface IBook : IDisposable
{
    /// <summary>What the book says about itself.</summary>
    BookMetadata Metadata { get; }

    /// <summary>The documents in reading order.</summary>
    IReadOnlyList<BookSection> Sections { get; }

    /// <summary>All files that the book has, its sections too.</summary>
    IReadOnlyList<BookResource> Resources { get; }

    /// <summary>The table of contents; empty when the book has none.</summary>
    IReadOnlyList<BookNavigationItem> Navigation { get; }

    /// <summary>The path of the cover picture; null when none is named.</summary>
    string? CoverPath { get; }

    /// <summary>Whether its pages follow each other from right to left.</summary>
    bool IsRightToLeft => false;

    /// <summary>A file of the book.</summary>
    /// <exception cref="Darkraise.Imaging.FileFormatException">There is no such file, or it is damaged.</exception>
    byte[] ReadResource(string path);
}
