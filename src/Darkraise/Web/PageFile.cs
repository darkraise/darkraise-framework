using System.Text;
using Darkraise.IO;
using Darkraise.Web.Networking;

namespace Darkraise.Web;

/// <summary>A file a page refers to, as a web server or this computer gave it, or why there is none.</summary>
internal sealed record PageFile
{
    /// <summary>Gets where it was read from: a path, a <c>data:</c> URI or the web address that answered, without its fragment.</summary>
    public required string Location { get; init; }

    /// <summary>Gets what it holds; empty while that is on the disk.</summary>
    public ReadOnlyMemory<byte> Content { get; init; }

    /// <summary>Gets the file on the disk that holds it, of which whoever keeps this is a user; null for one in memory.</summary>
    public DiskFile? Disk { get; init; }

    /// <summary>Gets what counts its bytes as arriving until the owner thread takes it; null for a picture and where nothing does.</summary>
    public ArrivingFile? Arrived { get; init; }

    public long Length => Disk?.Length ?? Content.Length;

    /// <summary>Gets a sentence saying why it was not read; null when it was.</summary>
    public string? Reason { get; init; }

    /// <summary>Gets why the network has no answer; none also for a local file that was not read.</summary>
    public NetworkFailure Failure { get; init; }

    /// <summary>Gets why a local file was not read.</summary>
    public ResourceFailure LocalFailure { get; init; }

    /// <summary>Gets the media type, in lower case and without parameters; null for a local file and when none was given.</summary>
    public string? MediaType { get; init; }

    public string? Charset { get; init; }

    /// <summary>Gets the server's status code; 0 for a file that is not of the web.</summary>
    public int Status { get; init; }

    /// <summary>Gets the server's words for <see cref="Status"/>.</summary>
    public string StatusText { get; init; } = "";

    /// <summary>Gets whether the server forbids to take the file for another type than it says (<c>nosniff</c>).</summary>
    public bool IsStrict { get; init; }

    /// <summary>Gets what the server says that those who the file leads to may be told of it.</summary>
    public ReferrerPolicy ReferrerPolicy { get; init; }

    /// <summary>Gets whether it is another origin's, whose server was not asked whether the page may know what it holds.</summary>
    public bool IsOpaque { get; init; }

    public bool IsWeb => Status != 0;

    /// <summary>Opens it to be read where it is. What is opened belongs to this.</summary>
    public IByteSource Open() => Disk is { } disk ? new WindowedSource(disk) : ByteSource.FromMemory(Content);

    /// <summary>Gives it with its <see cref="Content"/>, off the owner thread.</summary>
    /// <param name="most">The most bytes that are read from the disk: a larger file stays there.</param>
    public PageFile Whole(int most = int.MaxValue)
    {
        if (Disk is not { } disk || disk.Length > most)
            return this;
        byte[] content = new byte[disk.Length];
        try
        {
            disk.ReadAt(0, content);
        }
        catch (DiskFileException e)
        {
            return new PageFile { Location = Location, Reason = e.Message };
        }
        return this with { Content = content, Disk = null };
    }

    public static PageFile Of(string location, ResourceLoadResult? read) =>
        read is { IsLoaded: true }
            ? new PageFile
            {
                Location = location,
                Content = read.Content,
                MediaType = read.MediaType?.Split(';')[0].Trim().ToLowerInvariant(),
            }
            : new PageFile
            {
                Location = location,
                LocalFailure = read?.Failure ?? ResourceFailure.Unreadable,
                Reason = read?.Reason ?? "The file could not be read.",
            };

    public static PageFile Of(NetworkResponse response, NetworkContent content)
    {
        int hash = response.Address.IndexOf('#');
        return new PageFile
        {
            Location = hash < 0 ? response.Address : response.Address[..hash],
            Content = content.Bytes,
            Failure = content.Failure,
            Reason = content.Reason,
            MediaType = response.MediaType,
            Charset = response.Charset,
            Status = response.Status,
            StatusText = response.StatusText,
            ReferrerPolicy = ReferrerPolicies.OfHeader(response.Header("Referrer-Policy")) ?? default,
            IsStrict = IsStrictAnswer(response),
        };
    }

    /// <summary>Gets whether an answer's server forbids to take it for another type than it says.</summary>
    public static bool IsStrictAnswer(NetworkResponse response) =>
        response.Header("X-Content-Type-Options")?.Split(',')[0].Trim() is { } options
        && options.Equals("nosniff", StringComparison.OrdinalIgnoreCase);

    /// <summary>Gets why a style sheet's file is none for a page, or null.</summary>
    /// <param name="page">The page.</param>
    /// <param name="isQuirky">Whether the page is in quirks mode, which takes a sheet of another type from its own origin.</param>
    public string? RefusalAsSheet(PageIdentity page, bool isQuirky) =>
        Reason
        ?? StatusRefusal
        ?? (
            !IsWeb || MediaType == "text/css" ? null
            : IsStrict || MediaType is not null && !(isQuirky && WebOrigin.Of(Location).Equals(page.Origin))
                ? WrongType("style sheet")
            : null
        );

    /// <summary>Gets why a script's file does not run, or null (Fetch §3.6 and §3.8).</summary>
    public string? RefusalAsScript =>
        Reason
        ?? StatusRefusal
        ?? (
            IsWeb
            && (
                MediaType is not null && (MediaTypes.IsMedia(MediaType) || MediaType == "text/csv")
                || IsStrict && (MediaType is null || !MediaTypes.IsScript(MediaType))
            )
                ? WrongType("script")
                : null
        );

    /// <summary>Gets why a file is no module, or null: its type has to say that it is one (HTML §8.1.4.2).</summary>
    public string? RefusalAsModule(bool isJson) =>
        Reason
        ?? StatusRefusal
        ?? (
            MediaType is not null && (isJson ? MediaTypes.IsJson(MediaType) : MediaTypes.IsScript(MediaType))
                ? null
                : WrongType(isJson ? "JSON file" : "script")
        );

    /// <summary>Gets what the server says of a file it did not give, or null. A picture is shown whatever the status is.</summary>
    public string? StatusRefusal =>
        !IsWeb || Status is >= 200 and < 300 ? null
        : StatusText.Length > 0 ? $"The server answered {Status} ({RuntimeIssues.Cut(StatusText)})."
        : $"The server answered {Status}.";

    /// <summary>Gets why a file is not the one that an element's <c>integrity</c> names, or null.</summary>
    public string? RefusalByIntegrity(string? integrity) =>
        Reason is not null || integrity is null || !SubresourceIntegrity.HasHash(integrity) ? null
        : IsOpaque ? "It has an integrity value that another origin's file cannot be compared with: crossorigin is missing."
        : SubresourceIntegrity.Matches(integrity, Content.Span) ? null
        : "It is not the file that the page expects: its integrity value differs.";

    private string WrongType(string what) =>
        MediaType is null
            ? $"The server does not say that it is a {what}."
            : $"The server says that it is {RuntimeIssues.Cut(MediaType)}, not a {what}.";

    /// <summary>Reads the file as text: as its byte order mark says, else its server, else a fallback.</summary>
    public string Text(Encoding fallback) => PageText.Decode(Content.Span, PageText.EncodingOf(Charset) ?? fallback);
}

/// <summary>The media types that decide what becomes of a file.</summary>
internal static class MediaTypes
{
    // MIME Sniffing §4.6.
    private static readonly HashSet<string> Scripts = new(StringComparer.Ordinal)
    {
        "application/ecmascript",
        "application/javascript",
        "application/x-ecmascript",
        "application/x-javascript",
        "text/ecmascript",
        "text/javascript",
        "text/javascript1.0",
        "text/javascript1.1",
        "text/javascript1.2",
        "text/javascript1.3",
        "text/javascript1.4",
        "text/javascript1.5",
        "text/jscript",
        "text/livescript",
        "text/x-ecmascript",
        "text/x-javascript",
    };

    // The images that Chrome shows alone in a window.
    private static readonly HashSet<string> Images = new(StringComparer.Ordinal)
    {
        "image/apng",
        "image/avif",
        "image/bmp",
        "image/gif",
        "image/jpeg",
        "image/jpg",
        "image/pjpeg",
        "image/png",
        "image/svg+xml",
        "image/vnd.microsoft.icon",
        "image/webp",
        "image/x-icon",
        "image/x-ms-bmp",
        "image/x-png",
    };

    // Text that Chrome gives to another program.
    private static readonly HashSet<string> OtherTexts = new(StringComparer.Ordinal)
    {
        "text/calendar",
        "text/comma-separated-values",
        "text/csv",
        "text/directory",
        "text/ldif",
        "text/ofx",
        "text/qif",
        "text/rtf",
        "text/tab-separated-values",
        "text/tsv",
        "text/vcalendar",
        "text/vcard",
        "text/vnd.sun.j2me.app-descriptor",
        "text/x-calendar",
        "text/x-csv",
        "text/x-ms-iqy",
        "text/x-ms-odc",
        "text/x-ms-rqy",
        "text/x-qif",
        "text/x-vcalendar",
        "text/x-vcard",
        "text/x-vcf",
        "text/xsl",
    };

    public static bool IsScript(string type) => Scripts.Contains(type);

    public static bool IsJson(string type) =>
        type is "application/json" or "text/json" || type.EndsWith("+json", StringComparison.Ordinal);

    public static bool IsShownImage(string type) => Images.Contains(type);

    public static bool IsMedia(string type) =>
        type.StartsWith("image/", StringComparison.Ordinal)
        || type.StartsWith("audio/", StringComparison.Ordinal)
        || type.StartsWith("video/", StringComparison.Ordinal);

    public static bool IsMarkup(string type) => type is "text/html" or "application/xhtml+xml";

    /// <summary>Whether a file of a type is shown as plain text: text, JSON, scripts, style sheets and XML.</summary>
    public static bool IsText(string type) =>
        type.StartsWith("text/", StringComparison.Ordinal) && !OtherTexts.Contains(type)
        || type is "application/json" or "application/xml" or "application/manifest+json"
        || type.EndsWith("+json", StringComparison.Ordinal)
        || type.EndsWith("+xml", StringComparison.Ordinal)
        || IsScript(type);
}
