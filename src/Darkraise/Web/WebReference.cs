using Darkraise.Web.Bindings;

namespace Darkraise.Web;

internal enum WebReferenceKind : byte
{
    // An absolute local path, for the loader.
    Local,

    // A data: URI, for the loader.
    Data,

    // A blob: address of the page's own, whose bytes it has.
    Object,

    // http, https, ftp, ws, wss or a scheme-relative //host reference: never requested (network access is off).
    Network,

    // Any other scheme, file://host/, or a path that cannot be formed.
    Refused,
}

/// <summary>
/// A page's reference (an <c>href</c>, a <c>src</c> or a <c>url()</c>) resolved against a base directory, as a browser
/// resolves it from a <c>file:</c> page: backslashes are slashes, the query and fragment are dropped and escapes are
/// decoded.
/// </summary>
internal readonly record struct WebReference(WebReferenceKind Kind, string Location, string? Reason)
{
    private const int MaxShown = 256;

    private static readonly HashSet<string> NetworkSchemes = new(StringComparer.OrdinalIgnoreCase)
    {
        "http",
        "https",
        "ftp",
        "ws",
        "wss",
    };

    internal bool IsLoadable => Kind is WebReferenceKind.Local or WebReferenceKind.Data or WebReferenceKind.Object;

    internal static WebReference Resolve(string reference, string baseDirectory)
    {
        string trimmed = WebAddress.Unbroken(reference.Trim(' ', '\t', '\n', '\f', '\r'));
        if (trimmed.Length == 0)
            return Refuse("The reference is empty.");
        if (SchemeOf(trimmed) is { } scheme)
        {
            if (scheme.Equals("data", StringComparison.OrdinalIgnoreCase))
                return new(WebReferenceKind.Data, trimmed, null);
            if (NetworkSchemes.Contains(scheme))
                return new(WebReferenceKind.Network, trimmed, "network access is off");
            if (!scheme.Equals("file", StringComparison.OrdinalIgnoreCase))
                return Refuse($"The {scheme.ToLowerInvariant()}: scheme is not supported.");
            return FileUrl(trimmed[(scheme.Length + 1)..].Replace('\\', '/'), baseDirectory);
        }
        // Decoded before the network test, so %2F%2Fhost/ is a network reference too.
        string path = FromDrive(Decode(StripQuery(trimmed.Replace('\\', '/'))).Replace('\\', '/'));
        if (path.StartsWith("//", StringComparison.Ordinal))
            return new(WebReferenceKind.Network, trimmed, "network access is off");
        return Local(path, baseDirectory);
    }

    // A reference cut to a length a report row can show.
    internal static string Shown(string reference) =>
        reference.Length <= MaxShown ? reference : string.Concat(reference.AsSpan(0, MaxShown), "…");

    private static WebReference FileUrl(string rest, string baseDirectory)
    {
        rest = FromDrive(StripQuery(rest));
        if (rest.StartsWith("//", StringComparison.Ordinal))
        {
            int slash = rest.IndexOf('/', 2);
            string host = slash < 0 ? rest[2..] : rest[2..slash];
            if (host.Length > 0 && !host.Equals("localhost", StringComparison.OrdinalIgnoreCase))
                return Refuse("A file on another computer (file://host/) is not read.");
            rest = slash < 0 ? "/" : rest[slash..];
        }
        // Again after decoding, which brings escaped backslashes back.
        return Local(FromDrive(Decode(rest).Replace('\\', '/')), baseDirectory);
    }

    // An address has slashes before a Windows file's drive (/C:/x, //C:/x, ///C|/x); the file's path has none.
    private static string FromDrive(string path)
    {
        int drive = path.AsSpan().IndexOfAnyExcept('/');
        return drive > 0 && char.IsAsciiLetter(path[drive]) && path.AsSpan(drive + 1) is [':' or '|'] or [':' or '|', '/', ..]
            ? $"{path[drive]}:{path[(drive + 2)..]}"
            : path;
    }

    // From the base's folder, or from its drive where the path starts with a slash.
    private static WebReference Local(string reference, string baseDirectory)
    {
        try
        {
            // A host's own loader is never given a network or device path, however the reference spelled it. The path
            // is tested as written too: each system's normalization hides a prefix another one honours, and Windows asks
            // the server a path names for the long name of one with a tilde.
            if (LocalResourceLoader.RootRefusalOf(Path.Combine(baseDirectory, reference)) is { } written)
                return Refuse(written);
            string full = Path.GetFullPath(reference, Path.GetFullPath(Path.Combine(".", baseDirectory)));
            return LocalResourceLoader.RootRefusalOf(full) is { } refusal
                ? Refuse(refusal)
                : new(WebReferenceKind.Local, full, null);
        }
        catch (Exception e) when (e is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return Refuse("The path is not valid.");
        }
    }

    private static WebReference Refuse(string reason) => new(WebReferenceKind.Refused, "", reason);

    private static string StripQuery(string path)
    {
        int end = path.IndexOfAny(['?', '#']);
        return end < 0 ? path : path[..end];
    }

    private static string Decode(string path) => path.Contains('%') ? Uri.UnescapeDataString(path) : path;

    // The code of a javascript: address, or null for any other. As a browser reads it (URL §4.4), the spaces and controls
    // around it and the tabs and line breaks in it do not count.
    internal static string? ScriptOf(string reference)
    {
        const string Scheme = "javascript:";
        int start = 0;
        int end = reference.Length;
        while (start < end && reference[start] <= ' ')
            start++;
        while (end > start && reference[end - 1] <= ' ')
            end--;
        // Most references are none: they are not copied to find out.
        if (start == end || (reference[start] | 0x20) != 'j')
            return null;
        string address = WebAddress.Unbroken(reference[start..end]);
        return address.StartsWith(Scheme, StringComparison.OrdinalIgnoreCase) ? Decode(address[Scheme.Length..]) : null;
    }

    // The blob: address a reference is, as createObjectURL writes it and without its fragment unless that is asked for;
    // null for any other reference.
    internal static string? ObjectOf(string reference, bool withFragment = false)
    {
        const string Scheme = "blob:";
        ReadOnlySpan<char> trimmed = reference.AsSpan().Trim(" \t\n\f\r");
        // A page may have large data: addresses, which are not copied to look at their scheme.
        if (trimmed.IsEmpty || trimmed[0] is not ('b' or 'B'))
            return null;
        string address = WebAddress.Unbroken(trimmed.ToString());
        if (!address.StartsWith(Scheme, StringComparison.OrdinalIgnoreCase))
            return null;
        int hash = withFragment ? -1 : address.IndexOf('#');
        return string.Concat(
            Scheme,
            hash < 0 ? address.AsSpan(Scheme.Length) : address.AsSpan(Scheme.Length, hash - Scheme.Length)
        );
    }

    // A URL scheme (RFC 3986 §3.1) of two or more characters: one letter before a colon is a Windows drive.
    private static string? SchemeOf(string reference)
    {
        int colon = reference.IndexOf(':');
        if (colon < 2 || !char.IsAsciiLetter(reference[0]))
            return null;
        for (int i = 1; i < colon; i++)
            if (!char.IsAsciiLetterOrDigit(reference[i]) && reference[i] is not ('+' or '-' or '.'))
                return null;
        return reference[..colon];
    }
}
