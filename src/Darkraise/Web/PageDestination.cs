using Darkraise.Web.Bindings;

namespace Darkraise.Web;

internal enum PageDestinationKind : byte
{
    // An http or https address.
    Web,

    // A local file.
    File,

    // An address of another program (mailto:), which the host asks the user about.
    Program,

    // about:blank: nowhere.
    Blank,

    // The text is no address.
    NoAddress,

    // A local file, for a page of a web server.
    ForeignFile,

    // A local file that no page opens.
    BadFile,

    // An address that only the page itself can read, or nobody.
    BadScheme,
}

/// <summary>
/// Where a link, a form or a script leads. This is the one rule for what may leave a page as an address: what was read as
/// one and is of a kind named here, written anew. The text of the page never leaves, since a host may give the address to
/// the system, to which a path or a server's name is something to open.
/// </summary>
internal readonly record struct PageDestination
{
    private PageDestination(PageDestinationKind kind, string location, string? reason = null) =>
        (Kind, Location, Address, Reason) = (kind, location, location, reason);

    private PageDestination(string path, string fragment)
        : this(PageDestinationKind.File, path + fragment)
    {
        if (path.Contains('#'))
            Address = WebAddress.OfFile(path) + fragment;
    }

    internal PageDestinationKind Kind { get; }

    /// <summary>Gets the address or, for a local file, its path with the fragment; "" for what is refused.</summary>
    internal string Location { get; }

    /// <summary>Gets what loads it: <see cref="Location"/>, but for a file whose name has a mark that would begin the fragment.</summary>
    internal string Address { get; }

    /// <summary>Gets why nothing leads there; null for what is not refused.</summary>
    internal string? Reason { get; }

    /// <summary>Gets where an address leads.</summary>
    /// <param name="address">The address, or null for a text that is none.</param>
    /// <param name="isWebPage">Whether the page is of a web server, which opens no local file.</param>
    /// <param name="folder">For a page that is not, the folder a drive counts from where the system has none.</param>
    internal static PageDestination Of(WebAddress? address, bool isWebPage, string? folder) =>
        address switch
        {
            null => new(PageDestinationKind.NoAddress, "", "It is not an address."),
            { Scheme: "http" or "https" } => new(PageDestinationKind.Web, address.ToString()),
            // The system's shell reads a scheme of one letter as a drive.
            { Scheme: "file" or { Length: 1 } } => isWebPage
                ? new(PageDestinationKind.ForeignFile, "", ReportClassification.FileNotOpened)
                : OfFile(WebReference.Resolve(WithoutQuery(address), folder ?? "/"), address.Fragment),
            { Scheme: "about", Path: "blank" } => new(PageDestinationKind.Blank, address.ToString()),
            { Scheme: "about" or "blob" or "data" or "javascript" } => new(
                PageDestinationKind.BadScheme,
                "",
                $"A page does not lead to a {address.Scheme}: address."
            ),
            _ => new(PageDestinationKind.Program, address.ToProgramString()),
        };

    /// <summary>Gets where a file that the page names leads.</summary>
    internal static PageDestination OfFile(WebReference file, string? fragment) =>
        file.Kind == WebReferenceKind.Local
            ? new(file.Location, fragment is null ? "" : "#" + fragment)
            : new(PageDestinationKind.BadFile, "", file.Reason ?? "The address names no file.");

    /// <summary>Gets where an address of a page without a network leads: its host is given each one.</summary>
    internal static PageDestination OfOffline(WebAddress? address) =>
        new(
            PageDestinationKind.Program,
            address switch
            {
                null => "about:blank",
                { Scheme: "http" or "https" } => address.ToString(),
                _ => address.ToProgramString(),
            }
        );

    private static string WithoutQuery(WebAddress address) => (address with { Fragment = null }).WithQuery(null).ToString();
}
