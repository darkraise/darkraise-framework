using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace Darkraise.Documents.Epub.Validation;

internal enum UrlKind
{
    /// <summary>A file of the book.</summary>
    Local,

    /// <summary>A resource of the network.</summary>
    Remote,

    Data,
    File,

    /// <summary>A scheme that opens nothing here, such as <c>mailto</c>.</summary>
    Other,
    Invalid,
}

/// <summary>A link of a book, resolved against the file it is in.</summary>
/// <param name="Kind">Where it leads.</param>
/// <param name="Path">The path in the book, unescaped; for a remote one the URL without its fragment.</param>
/// <param name="Fragment">What follows the <c>#</c>, unescaped; null when there is none.</param>
internal readonly partial record struct BookUrl(UrlKind Kind, string Path, string? Fragment)
{
    /// <summary>Whether a local link has a query, which a book cannot answer.</summary>
    internal bool HasQuery { get; private init; }

    /// <summary>Whether it climbs out of the book.</summary>
    internal bool Leaks { get; private init; }

    /// <summary>The scheme in lower case; empty for a relative link.</summary>
    internal string Scheme { get; private init; } = "";

    /// <summary>The media type of a <c>data:</c> link.</summary>
    internal string DataType =>
        Kind == UrlKind.Data && Path.IndexOfAny([',', ';'], 5) is int end and > 5
            ? Path[5..end].Trim().ToLowerInvariant()
            : "text/plain";

    internal static BookUrl Resolve(string filePath, string text)
    {
        string url = text.Trim();
        if (url.StartsWith("data:", StringComparison.OrdinalIgnoreCase))
            return new BookUrl(UrlKind.Data, url, null) { Scheme = "data" };
        if (InvalidPattern().IsMatch(url))
            return new BookUrl(UrlKind.Invalid, url, null);
        int hash = url.IndexOf('#', StringComparison.Ordinal);
        string? fragment = hash < 0 ? null : Uri.UnescapeDataString(url[(hash + 1)..]);
        string path = hash < 0 ? url : url[..hash];
        Match scheme = SchemePattern().Match(path);
        if (scheme.Success)
        {
            string name = scheme.Groups[1].Value.ToLowerInvariant();
            UrlKind kind = name switch
            {
                "http" or "https" => HostPattern().IsMatch(path) ? UrlKind.Remote : UrlKind.Invalid,
                "ftp" => UrlKind.Remote,
                "file" => UrlKind.File,
                _ => UrlKind.Other,
            };
            return new BookUrl(kind, path, fragment) { Scheme = name };
        }

        if (path.StartsWith("//", StringComparison.Ordinal))
            return new BookUrl(UrlKind.Remote, "https:" + path, fragment) { Scheme = "https" };
        int query = path.IndexOf('?', StringComparison.Ordinal);
        if (query >= 0)
            path = path[..query];
        if (path.Length == 0)
            return new BookUrl(UrlKind.Local, filePath, fragment) { HasQuery = query >= 0 };
        bool leaks = path[0] == '/';
        List<string> segments = leaks || !filePath.Contains('/', StringComparison.Ordinal) ? [] : [.. filePath.Split('/')[..^1]];
        foreach (string segment in Uri.UnescapeDataString(path).Split('/'))
        {
            if (segment == "..")
            {
                if (segments.Count == 0)
                    leaks = true;
                else
                    segments.RemoveAt(segments.Count - 1);
            }
            else if (segment is not ("" or "."))
            {
                segments.Add(segment);
            }
        }

        return new BookUrl(UrlKind.Local, FileNames.Normalize(string.Join('/', segments)), fragment)
        {
            HasQuery = query >= 0,
            Leaks = leaks,
        };
    }

    /// <summary>Resolves a link and reports what is wrong with how it is written; null when nothing more can be said of it.</summary>
    internal static BookUrl? Check(ValidationContext context, string path, XObject? at, string text, string? baseUrl = null)
    {
        string start = path;
        if (baseUrl is not null && !SchemePattern().IsMatch(text.Trim()))
        {
            BookUrl origin = Resolve(path, baseUrl);
            if (origin.Kind == UrlKind.Remote)
                text =
                    Uri.TryCreate(origin.Path, UriKind.Absolute, out Uri? root)
                    && Uri.TryCreate(root, text.Trim(), out Uri? joined)
                        ? joined.AbsoluteUri
                        : text;
            else if (origin.Kind == UrlKind.Local && !text.StartsWith('#'))
                start = baseUrl.EndsWith('/') ? origin.Path + "/_" : origin.Path;
        }

        BookUrl url = Resolve(start, text);
        switch (url.Kind)
        {
            case UrlKind.Invalid:
                context.Error("RSC-020", path, at, $"'{text}' is not a valid URL.");
                return null;
            case UrlKind.File:
                context.Error("RSC-030", path, at, $"A book may not have links to files of a computer: '{text}'.");
                return null;
            case UrlKind.Local when url.Leaks && !context.IsAlone:
                context.Error("RSC-026", path, at, $"'{text}' leads out of the book.");
                break;
        }

        if (url is { Kind: UrlKind.Local, HasQuery: true })
            context.Error("RSC-033", path, at, $"A link to a file of the book has no query: '{text}'.");
        return url;
    }

    [GeneratedRegex(@"^([a-zA-Z][a-zA-Z0-9+.\-]*):")]
    private static partial Regex SchemePattern();

    [GeneratedRegex(
        @"^https?://(?:[^/?@]*@)?(?:\[[0-9a-fA-F:.]+\]|[^\s/?:,<>^|""\[\]]+)(?::[0-9]*)?(?:[/?]|$)",
        RegexOptions.IgnoreCase
    )]
    private static partial Regex HostPattern();

    // What is not escaped although it has to be; letters of other alphabets need not be.
    [GeneratedRegex(@"[\x00-\x20<>""{}|\\^`]|%(?![0-9a-fA-F]{2})")]
    private static partial Regex InvalidPattern();
}
