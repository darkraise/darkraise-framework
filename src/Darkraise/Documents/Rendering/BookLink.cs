using Darkraise.Imaging;
using Darkraise.Imaging.Primitives;

namespace Darkraise.Documents.Rendering;

/// <summary>A part of a page that leads somewhere.</summary>
/// <param name="Area">The part, in CSS pixels from the page's top left corner. A link over two lines has two parts.</param>
public sealed record BookLink(RectD Area)
{
    /// <summary>An address outside of the book; null for a place in it.</summary>
    public string? Address { get; init; }

    /// <summary>The path of the book's file it leads to; null for an address outside.</summary>
    public string? Path { get; init; }

    /// <summary>The name of the place in that file; null for its start.</summary>
    public string? Fragment { get; init; }
}
