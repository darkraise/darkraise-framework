using Darkraise.Documents.Epub.Format;

namespace Darkraise.Documents.Epub;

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
