namespace Darkraise.Imaging.Codecs;

/// <summary>Describes an image format.</summary>
/// <param name="Id">The lower-case format id, such as <c>png</c>, compared ordinally.</param>
/// <param name="DisplayName">The name shown to people.</param>
/// <param name="MimeTypes">The format's MIME types.</param>
/// <param name="Extensions">The format's file extensions, lower case with their dot.</param>
public sealed record ImageFormatInfo(
    string Id,
    string DisplayName,
    IReadOnlyList<string> MimeTypes,
    IReadOnlyList<string> Extensions
);
