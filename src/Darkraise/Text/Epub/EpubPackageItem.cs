using Darkraise.Text.Epub.Format;

namespace Darkraise.Text.Epub;

public sealed record EpubPackageItem(
    string Id,
    string Href,
    string AbsolutePath,
    string MediaType,
    EpubContentType ContentType,
    IReadOnlyList<string> Properties,
    IReadOnlyList<string> SpineProperties,
    bool Linear
);
