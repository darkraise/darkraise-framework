using Darkraise.Web.Bindings;
using Darkraise.Web.Networking;

namespace Darkraise.Web;

/// <summary>Where a page goes next: an address with what a form sends there. The user's own has the address alone.</summary>
public sealed record WebNavigation
{
    /// <summary>Gets an http or https address, an absolute local path or a <c>file:</c> address; each may end in a <c>#fragment</c>.</summary>
    public required string Address { get; init; }

    /// <summary>Gets the method: GET, or POST for a form that asks for it.</summary>
    public string Method { get; init; } = "GET";

    /// <summary>Gets what a form sends; null for none.</summary>
    public ReadOnlyMemory<byte>? Body { get; init; }

    /// <summary>Gets the media type of <see cref="Body"/>, with its boundary or charset; null without a body.</summary>
    public string? ContentType { get; init; }

    /// <summary>Gets the page that leads there; null for a typed address, a bookmark or a file the user opens.</summary>
    public NetworkInitiator? Initiator { get; init; }

    /// <summary>Gets the address of the page that leads there, which the new page may be told; null for none.</summary>
    public string? Referrer { get; init; }

    /// <summary>Gets how the network's kept answers are used.</summary>
    public NetworkCacheMode CacheMode { get; init; }

    /// <summary>
    /// Gets whether the page takes the place of the one shown in the history (<c>location.replace</c>, a load that a script
    /// starts before the page has loaded) instead of an entry after it.
    /// </summary>
    public bool ReplacesEntry { get; init; }

    /// <summary>
    /// Gets the name that a link with a <c>download</c> attribute gives the file at the address, "" for none: what the address
    /// gives is then a file to save, whatever its type is, and the page shown stays. Null, as for any other link, shows it.
    /// </summary>
    public string? DownloadName { get; init; }

    /// <summary>Gets the entry of the page's own history that is loaded again, which the page then shows; null for none.</summary>
    internal HistoryEntry? Entry { get; init; }

    /// <summary>
    /// Gets an entry of another page's history that is loaded with what was left there, a copy of which the page then shows as
    /// an entry of its own; null for none.
    /// </summary>
    internal HistoryEntry? EntryElsewhere { get; init; }

    /// <summary>Gets what the page that sent a form there says of each redirect; null when it may lead anywhere.</summary>
    internal Func<string, bool>? MayRedirectTo { get; init; }

    /// <summary>Gets what the page that sent a form there holds it to, also where the form is sent again; null for no form.</summary>
    internal LoadGate? FormGate { get; init; }

    /// <summary>
    /// Gets what gives, on any thread, the address to ask for in place of one that a redirect leads to; null for the same.
    /// </summary>
    internal Func<WebAddress, WebAddress>? Upgraded { get; init; }

    /// <summary>Gets whether a click or a key press of the user led there, and not a script or a refresh alone.</summary>
    public bool IsUsers { get; internal init; }

    /// <summary>
    /// Gets the user's last act on the page that leads there; null for a navigation of the host, which is an act itself.
    /// </summary>
    internal UserAct? Act { get; init; }

    /// <summary>Gets what the sandbox that the page is shown in, or was opened from, leaves it.</summary>
    internal SandboxAllows Allows { get; init; } = SandboxAllows.All;
}
