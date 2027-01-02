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

    // An http or https address, for the page's network.
    Web,

    // http, https, ftp, ws, wss or a scheme-relative //host reference of a page without a network: never requested.
    Network,

    // Any other scheme, file://host/, a path that cannot be formed, or a local path that a web page names.
    Refused,
}

/// <summary>
/// A page's reference (an <c>href</c>, a <c>src</c> or a <c>url()</c>) resolved to where it is read. Against a base directory
/// that is done as a browser does it from a <c>file:</c> page: backslashes are slashes, the query and fragment are dropped
/// and escapes are decoded. A web address is written as a browser writes it, without its fragment.
/// </summary>
internal readonly record struct WebReference(WebReferenceKind Kind, string Location, string? Reason)
{
    private const int MaxShown = 256;

    /// <summary>Gets the address that the page named, where another is asked for; null for the same.</summary>
    internal string? Named { get; init; }

    private static readonly HashSet<string> NetworkSchemes = new(StringComparer.OrdinalIgnoreCase)
    {
        "http",
        "https",
        "ftp",
        "ws",
        "wss",
    };

    private const string NetworkOff = "network access is off";
    private const string OtherComputer = "A file on another computer (file://host/) is not read.";

    internal bool IsLoadable =>
        Kind is WebReferenceKind.Local or WebReferenceKind.Data or WebReferenceKind.Object or WebReferenceKind.Web;

    /// <summary>Resolves a reference of a page.</summary>
    /// <param name="reference">The reference as written.</param>
    /// <param name="from">What a relative one starts from.</param>
    /// <param name="isWebPage">Whether the page is of a web server, and so reads no local file.</param>
    /// <param name="hasNetwork">Whether the page may ask web servers.</param>
    internal static WebReference Resolve(string reference, ReferenceBase from, bool isWebPage, bool hasNetwork)
    {
        string trimmed = WebAddress.Unbroken(reference);
        if (trimmed.Length == 0)
            return Refuse("The reference is empty.");
        string? scheme = SchemeOf(trimmed);
        if (scheme is not null && scheme.Equals("data", StringComparison.OrdinalIgnoreCase))
            return new(WebReferenceKind.Data, trimmed, null);
        if (!isWebPage && (from.Folder is not null || scheme is not null))
        {
            WebReference local = Resolve(trimmed, from.Folder ?? "/");
            if (local.Kind != WebReferenceKind.Network || !hasNetwork)
                return local;
            // From a file: page the scheme that //host/ goes without is file.
            return scheme is null ? Refuse(OtherComputer) : Of(WebAddress.Parse(trimmed, null), isWebPage, hasNetwork);
        }
        return Of(WebAddress.Parse(trimmed, from.Address), isWebPage, hasNetwork);
    }

    private static WebReference Of(WebAddress? address, bool isWebPage, bool hasNetwork) =>
        address switch
        {
            null => Refuse("The address is not valid."),
            { Scheme: "http" or "https" } => hasNetwork
                ? new(WebReferenceKind.Web, (address with { Fragment = null }).ToString(), null)
                : new(WebReferenceKind.Network, address.ToString(), NetworkOff),
            { Scheme: "file" } when isWebPage => Refuse("A page of a web server reads no file of this computer."),
            _ => Refuse($"The {address.Scheme}: scheme is not supported."),
        };

    internal static bool IsWebAddress(string location) =>
        location.StartsWith("https://", StringComparison.OrdinalIgnoreCase)
        || location.StartsWith("http://", StringComparison.OrdinalIgnoreCase);

    internal static WebReference Resolve(string reference, string baseDirectory)
    {
        string trimmed = WebAddress.Unbroken(reference);
        if (trimmed.Length == 0)
            return Refuse("The reference is empty.");
        if (SchemeOf(trimmed) is { } scheme)
        {
            if (scheme.Equals("data", StringComparison.OrdinalIgnoreCase))
                return new(WebReferenceKind.Data, trimmed, null);
            if (NetworkSchemes.Contains(scheme))
                return new(WebReferenceKind.Network, trimmed, NetworkOff);
            if (!scheme.Equals("file", StringComparison.OrdinalIgnoreCase))
                return Refuse($"The {scheme.ToLowerInvariant()}: scheme is not supported.");
            return FileUrl(trimmed[(scheme.Length + 1)..].Replace('\\', '/'), baseDirectory);
        }
        // Decoded before the network test, so %2F%2Fhost/ is a network reference too.
        string path = FromDrive(Decode(StripQuery(trimmed.Replace('\\', '/'))).Replace('\\', '/'));
        if (path.StartsWith("//", StringComparison.Ordinal))
            return new(WebReferenceKind.Network, trimmed, NetworkOff);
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
                return Refuse(OtherComputer);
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

    private const string ScriptScheme = "javascript:";

    private static string StripQuery(string path)
    {
        int end = path.IndexOfAny(['?', '#']);
        return end < 0 ? path : path[..end];
    }

    private static string Decode(string path) => path.Contains('%') ? Uri.UnescapeDataString(path) : path;

    // A javascript: address, or null for any other. As a browser reads it (URL §4.4), the spaces and controls
    // around it and the tabs and line breaks in it do not count.
    internal static string? ScriptOf(string reference)
    {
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
        return address.StartsWith(ScriptScheme, StringComparison.OrdinalIgnoreCase) ? address : null;
    }

    // The code of an address that ScriptOf gave.
    internal static string CodeOf(string address) => Decode(address[ScriptScheme.Length..]);

    // The blob: address a reference is, as createObjectURL writes it and without its fragment unless that is asked for;
    // null for any other reference.
    internal static string? ObjectOf(string reference, bool withFragment = false)
    {
        const string Scheme = "blob:";
        // A page may have large data: addresses, which are not copied to look at their scheme.
        if (reference.AsSpan().TrimStart(WebAddress.Blanks) is not ['b' or 'B', ..])
            return null;
        string address = WebAddress.Unbroken(reference);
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
