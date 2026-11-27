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
);
