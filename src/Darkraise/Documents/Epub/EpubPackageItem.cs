using Darkraise.Documents.Epub.Format;

namespace Darkraise.Documents.Epub;

/// <summary>A file of a book, as the book's manifest names it.</summary>
/// <param name="Id">Its identifier in the book.</param>
/// <param name="Href">Its address as the manifest has it, from the package document and as it is written in a URL.</param>
/// <param name="AbsolutePath">
/// Its name in the archive, or its whole address when it is on a server. The name is not as it is written in a URL: to read the
/// file, give the item itself to <see cref="EpubPackage.ReadItem(EpubPackageItem)"/>.
/// </param>
/// <param name="MediaType">Its media type.</param>
/// <param name="ContentType">What it holds, by its media type.</param>
/// <param name="Length">Its size unpacked, in bytes; 0 when it is not in the book.</param>
/// <param name="Properties">What the manifest says of it, such as <c>nav</c> or <c>cover-image</c>.</param>
/// <param name="SpineProperties">What the spine says of it.</param>
/// <param name="Linear">Whether it is read in turn.</param>
public sealed record EpubPackageItem(
    string Id,
    string Href,
    string AbsolutePath,
    string MediaType,
    EpubContentType ContentType,
    long Length,
    IReadOnlyList<string> Properties,
    IReadOnlyList<string> SpineProperties,
    bool Linear
)
{
    /// <summary>Whether it is on a server and not in the book; it cannot be read then.</summary>
    public bool IsRemote { get; init; }

    /// <summary>Whether the book names it and does not have it; it cannot be read then.</summary>
    public bool IsMissing { get; init; }

    /// <summary>The identifier of the media overlay that goes with it; null when there is none.</summary>
    public string? MediaOverlayId { get; init; }
}
