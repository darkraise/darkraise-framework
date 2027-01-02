using System.Diagnostics.CodeAnalysis;
using System.Net;
using Darkraise.Text.Html.Core;
using Darkraise.Web.Bindings;
using Darkraise.Web.Networking;

namespace Darkraise.Web;

/// <summary>What relative references start from: a folder of this computer or, with none, an address.</summary>
internal readonly record struct ReferenceBase(string? Folder, WebAddress Address);

/// <summary>
/// Where a document is from: a web server, a local file, or markup given with a folder. Every address and reference of the
/// page is resolved here, and what it asks of the network it asks in this name.
/// </summary>
// Where a page stands: the page around its frame, null in the window itself, and whether a sandbox takes its origin from it.
internal readonly record struct IdentityPlace(NetworkInitiator? Around, bool IsSandboxed);

internal sealed class PageIdentity
{
    private const string Blank = "about:blank";

    private readonly string? _folder;
    private ReferenceBase? _base;
    private string? _baseSource;

    // What a page without an address of its own has from the page around it: where its references start, and in whose name it
    // asks.
    private (ReferenceBase Base, WebAddress Sender)? _inherited;

    private PageIdentity(
        string? folder,
        string address,
        WebOrigin origin,
        bool isLocalNetwork,
        bool hasNetwork,
        IdentityPlace place
    )
    {
        _folder = folder;
        HasNetwork = hasNetwork;
        Own = WebAddress.Parse(address, null) ?? WebAddress.Parse(Blank, null)!;
        Location = address;
        Origin = origin = place.IsSandboxed ? WebOrigin.CreateOpaque() : origin;
        Initiator = new NetworkInitiator(origin, place.Around?.TopLevel ?? origin, isLocalNetwork)
        {
            IsBelowOtherSite =
                place.Around is { } around && (around.IsBelowOtherSite || !WebSite.AreSame(around.Origin, around.TopLevel)),
            IsSecurePage = Own.Scheme == "https" || place.Around?.IsSecurePage == true,
        };
    }

    /// <summary>A local file, by its full path.</summary>
    public static PageIdentity OfFile(string path, string fragment, bool hasNetwork, IdentityPlace place = default) =>
        new(Path.GetDirectoryName(path) ?? path, WebAddress.OfFile(path), WebOrigin.CreateOpaque(), true, hasNetwork, place)
        {
            FilePath = path,
            Name = Path.GetFileName(path),
            Hash = fragment.Length == 0 ? "" : "#" + fragment,
        };

    /// <summary>Markup whose relative references start from a folder.</summary>
    public static PageIdentity OfMarkup(string folder, bool hasNetwork, IdentityPlace place = default) =>
        new(folder, Blank, WebOrigin.CreateOpaque(), true, hasNetwork, place);

    /// <summary>Makes the identity of the markup that a page gives its frame, <c>srcdoc</c>: its origin is the page's (HTML §7.4.1).</summary>
    /// <param name="page">The page around the frame.</param>
    /// <param name="address">The address it is known by.</param>
    /// <param name="place">Where it stands.</param>
    /// <returns>The identity.</returns>
    public static PageIdentity OfInherited(PageIdentity page, string address, IdentityPlace place) =>
        new(page._folder, address, page.Origin, page.Initiator.IsLocalNetwork, page.HasNetwork, place)
        {
            _inherited = (page.Base, page.Sender),
            ReferrerPolicy = page.ReferrerPolicy,
            CodePolicy = page.CodePolicy?.Copy(),
            Referrer = page.IsWeb ? WithoutUser(page.Sender).ToString() : "",
        };

    /// <summary>Makes the identity of a page that a <c>data:</c> address holds: it is of no site, and names nothing beside it.</summary>
    /// <param name="address">The address.</param>
    /// <param name="page">The page around the frame.</param>
    /// <param name="place">Where it stands.</param>
    /// <returns>The identity.</returns>
    public static PageIdentity OfData(string address, PageIdentity page, IdentityPlace place) =>
        new(null, address, WebOrigin.CreateOpaque(), page.Initiator.IsLocalNetwork, page.HasNetwork, place)
        {
            CodePolicy = page.CodePolicy?.Copy(),
        };

    /// <summary>Gets whether the page has its address and its base from the page around it.</summary>
    public bool IsInherited => _inherited is not null;

    // In whose name it asks for what it names.
    private WebAddress Sender => _inherited?.Sender ?? Own;

    /// <summary>Gets the address that the page's cookies are of: its own, or that of the page whose markup it is.</summary>
    public string SenderAddress => (Sender with { Fragment = null }).ToString();

    /// <summary>A page of a web server, by the address that answered.</summary>
    /// <param name="address">The address, perhaps with a fragment.</param>
    /// <param name="isLocalNetwork">Whether this computer or the local network answered.</param>
    /// <param name="referrer">The address of the page that led here, or null.</param>
    /// <param name="place">Where the page stands.</param>
    /// <param name="status">The server's status code.</param>
    public static PageIdentity OfAnswer(
        WebAddress address,
        bool isLocalNetwork,
        string? referrer,
        IdentityPlace place = default,
        int status = 0
    )
    {
        WebAddress own = address with { Fragment = null };
        string whole = own.ToString();
        return new PageIdentity(null, whole, WebOrigin.Of(whole), isLocalNetwork, hasNetwork: true, place)
        {
            Location = own.WithQuery(null).ToString(),
            Search = own.Query is { } query ? "?" + query : "",
            Name = WebReference.Shown(own.Path[(own.Path.LastIndexOf('/') + 1)..] is { Length: > 0 } name ? name : own.Host),
            Hash = address.Fragment is { } fragment ? "#" + fragment : "",
            Referrer = ReferrerFor(referrer, own),
            CodePolicy = new CodePolicy(own),
            Status = status,
        };
    }

    /// <summary>Gets the path of a local file; null for any other page.</summary>
    public string? FilePath { get; private init; }

    /// <summary>Gets whether the page may ask web servers.</summary>
    public bool HasNetwork { get; }

    /// <summary>Gets how the report names the page; null for markup.</summary>
    public string? Name { get; private init; }

    [MemberNotNullWhen(false, nameof(_folder))]
    public bool IsWeb => _folder is null;

    /// <summary>
    /// Gets whether the page's scripts may make code from text; null for one that is not of the web, and that none of the web
    /// gave its markup, whose scripts never do.
    /// </summary>
    public CodePolicy? CodePolicy { get; private init; }

    /// <summary>Gets what holds the page to its policies; null where it can have none.</summary>
    public ContentGuard? Guard => field ??= CodePolicy is { } policy ? new ContentGuard(policy) : null;

    /// <summary>
    /// Gets whether nobody on the way could change the page: it came with https, from this computer or from the page around it.
    /// </summary>
    public bool IsSecure =>
        Own is not { Scheme: "http" }
        || Own.Host is "localhost" or "[::1]"
        || Own.Host.EndsWith(".localhost", StringComparison.Ordinal)
        || IPAddress.TryParse(Own.Host, out IPAddress? address) && IPAddress.IsLoopback(address);

    /// <summary>Gets the page's address without its fragment: a script gives it another query or, on the web, path.</summary>
    public WebAddress Own { get; private set; }

    /// <summary>Gets the page's address without its query and fragment.</summary>
    public string Location { get; private set; }

    /// <summary>Gets the query with its question mark, or "".</summary>
    public string Search { get; private set; } = "";

    /// <summary>Gets the page's address without its fragment, as a script reads it.</summary>
    public string Address => Location + Search;

    /// <summary>Gets or sets the fragment with its mark, or "".</summary>
    public string Hash { get; set; } = "";

    /// <summary>Gets what <c>document.referrer</c> says.</summary>
    public string Referrer { get; private init; } = "";

    /// <summary>Gets the status code that its server answered with; 0 for a page of no server.</summary>
    public int Status { get; private init; }

    public WebOrigin Origin { get; }

    public NetworkInitiator Initiator { get; }

    /// <summary>Gets or sets what the page tells of its address, as its server or its markup says.</summary>
    public ReferrerPolicy ReferrerPolicy { get; set; }

    /// <summary>Gets whether an address is of the page's own origin.</summary>
    public bool IsOwn(string address) => WebOrigin.Of(address).Equals(Origin);

    /// <summary>Gets the address to name as the referrer of what the page asks for; null for none.</summary>
    /// <param name="address">What is asked for.</param>
    /// <param name="policy">The policy of the element that asks, or null for the page's.</param>
    /// <param name="sheet">The style sheet that names it, by where that was read from; null for the document.</param>
    public string? ReferrerTo(string address, ReferrerPolicy? policy = null, string? sheet = null)
    {
        WebAddress own = Sender;
        // A sheet of the web asks in its own name, and the page has no say in it.
        if (sheet is not null && WebReference.IsWebAddress(sheet) && WebAddress.Parse(sheet, null) is { } asking)
            (own, policy) = (asking, SheetPolicies.GetValueOrDefault(sheet));
        else if (!IsWeb)
            return null;
        return Told(own, address, policy ?? ReferrerPolicy);
    }

    /// <summary>The same where a file asks in its own name, as a module does for those it imports.</summary>
    public string? ReferrerOf(string asker, string address, ReferrerPolicy? policy) =>
        WebReference.IsWebAddress(asker) && WebAddress.Parse(asker, null) is { } own
            ? Told(own, address, policy ?? ReferrerPolicy)
            : null;

    private static string? Told(WebAddress own, string address, ReferrerPolicy policy)
    {
        string origin = own.Origin + "/";
        bool isOwn = WebAddress.Parse(address, null)?.Origin == own.Origin;
        return policy switch
        {
            ReferrerPolicy.None => null,
            ReferrerPolicy.Origin => origin,
            ReferrerPolicy.SameOrigin when !isOwn => null,
            ReferrerPolicy.OriginWhenCrossOrigin when !isOwn => origin,
            _ => WithoutUser(own).ToString(),
        };
    }

    /// <summary>Gets what the action of a form starts from: a file has no address for its folder, nor has markup.</summary>
    public WebAddress? ActionBase =>
        HasOwnBase && FilePath is not null || Base.Folder is not { } folder
            ? BaseAddress
            : WebAddress.Parse(WebAddress.OfFile(Path.Combine(folder, "page")), null);

    /// <summary>Gets or sets the document, whose first <c>base</c> element with an address moves the base.</summary>
    public HtmlDocument? Document
    {
        get;
        set
        {
            field = value;
            BaseChanged();
        }
    }

    /// <summary>Gets the address that addresses of the document start from.</summary>
    public WebAddress BaseAddress => Base.Address;

    private ReferenceBase Base => _base ??= FindBase();

    /// <summary>Gets whether addresses start from the page itself.</summary>
    public bool HasOwnBase => Base == new ReferenceBase(_folder, Own);

    /// <summary>A base element came, went or names another address.</summary>
    public void BaseChanged() => (_base, _baseSource) = (null, null);

    /// <summary>
    /// Gets what stands for the base now where a reference is resolved later (<see cref="Resolve"/>): a script may move the
    /// page meanwhile. Null without a network, where no script does.
    /// </summary>
    public string? BaseSource =>
        !HasNetwork
            ? null
            : _baseSource ??= Base.Folder is { } folder
                ? Path.Combine(folder, "page")
                : (BaseAddress with { Fragment = null }).WithQuery(null).ToString();

    /// <summary>Gets what style sheets of web servers say that their parts may be told of them, by where they were read from.</summary>
    public Dictionary<string, ReferrerPolicy> SheetPolicies { get; } = new(StringComparer.Ordinal);

    /// <summary>A script gave the page another address, without a load.</summary>
    public void MoveTo(string location, string search)
    {
        if (location == Location && search == Search)
            return;
        (Location, Search) = (location, search);
        Own = WebAddress.Parse(Address, null) ?? Own;
        BaseChanged();
    }

    /// <summary>Resolves what the page refers to.</summary>
    /// <param name="reference">The reference as written.</param>
    /// <param name="source">
    /// The style sheet it stands in, by where that was read from, or a <see cref="BaseSource"/>; null for the document.
    /// </param>
    public WebReference Resolve(string reference, string? source = null) =>
        Upgraded(WebReference.Resolve(reference, BaseOf(source), IsWeb, HasNetwork));

    // Upgrade Insecure Requests §4.1.
    private WebReference Upgraded(WebReference file) =>
        file.Kind == WebReferenceKind.Web
        && Guard is { IsActive: true } guard
        && WebAddress.Parse(file.Location, null) is { } address
        && guard.Upgraded(address) is var asked
        && asked != address
            ? file with
            {
                Location = asked.ToString(),
                Named = file.Location,
            }
            : file;

    /// <summary>Gets the whole address of a reference of the document, fragment and all; null when it is none.</summary>
    public string? AddressOf(string reference) =>
        reference.AsSpan().Trim(WebAddress.Blanks).IsEmpty ? null : WebAddress.Parse(reference, BaseAddress)?.ToString();

    /// <summary>Resolves where a link or a script leads: without a path that is the page itself.</summary>
    public WebReference ResolveLink(string href)
    {
        if (href.Length > 0 && href[0] is not ('?' or '#') || Base.Folder is null)
            return WebReference.Resolve(href.Length == 0 ? BaseAddress.ToString() : href, Base, IsWeb, HasNetwork);
        return FilePath is { } file && Base.Folder == _folder
            ? new WebReference(WebReferenceKind.Local, file, null)
            : new WebReference(WebReferenceKind.Refused, Blank, null);
    }

    /// <summary>Gets where a link or a script leads.</summary>
    public PageDestination DestinationOf(string href)
    {
        WebReference resolved = ResolveLink(href);
        if (resolved.Kind == WebReferenceKind.Local)
        {
            int hash = href.IndexOf('#');
            return PageDestination.OfFile(resolved, hash < 0 ? null : (Own.With("hash", href[hash..])?.Fragment ?? ""));
        }
        WebAddress? address = WebAddress.Parse(resolved.Location == Blank ? Blank : href, BaseAddress);
        return !HasNetwork ? PageDestination.OfOffline(address)
            : !IsWeb && address is { Scheme: "file" } ? PageDestination.OfFile(resolved, null)
            : PageDestination.Of(address, IsWeb, _folder);
    }

    /// <summary>Whether two addresses differ in nothing but their fragment, the second being the page's.</summary>
    public bool IsOwn(WebAddress address) => address with { Fragment = null } == Own;

    /// <summary>A style sheet's location as the report shows it: relative to the page's folder when it is inside it.</summary>
    public string Shown(string source)
    {
        if (Path.IsPathFullyQualified(source))
        {
            if (_folder is null)
                return WebReference.Shown(source);
            string relative = Path.GetRelativePath(_folder, source);
            return relative.StartsWith("..", StringComparison.Ordinal) ? source : relative;
        }
        if (WebReference.IsWebAddress(source) && WebAddress.Parse(source, null) is { } address)
        {
            source = (address with { Fragment = null }).WithQuery(null).ToString();
            string folder = Location[..(Location.LastIndexOf('/') + 1)];
            if (IsWeb && source.Length > folder.Length && source.StartsWith(folder, StringComparison.Ordinal))
                source = source[folder.Length..];
        }
        return WebReference.Shown(source);
    }

    // Relative references in a sheet start from where it was read; any other, and those of a data: sheet, from the page's.
    private ReferenceBase BaseOf(string? source)
    {
        if (source is null)
            return Base;
        if (Path.IsPathFullyQualified(source))
            return new ReferenceBase(Path.GetDirectoryName(source) ?? source, Own);
        return WebReference.IsWebAddress(source) && WebAddress.Parse(source, null) is { } address
            ? new ReferenceBase(null, address)
            : Base;
    }

    // HTML §4.2.3: the first base element with an address counts, unless that is a javascript: one or one that
    // nothing can be relative to, such as data: and mailto: ones. A browser takes the latter, and no link leads anywhere.
    private ReferenceBase FindBase()
    {
        ReferenceBase own = _inherited?.Base ?? new ReferenceBase(_folder, Own);
        if (Document?.DescendantElements().FirstOrDefault(IsBase) is not { } element)
            return own;
        string href = element.GetAttributeValue("href")!;
        WebReference to = WebReference.Resolve(href, own, IsWeb, HasNetwork);
        if (to.Kind == WebReferenceKind.Local)
            return new ReferenceBase(
                Path.GetDirectoryName(to.Location) ?? to.Location,
                WebAddress.Parse(href, own.Address) ?? own.Address
            );
        // A page saved from the web may name its base there, while its files are here: without a network they are read as if
        // it did not.
        if (!HasNetwork)
            return own;
        return
            WebAddress.Parse(href, own.Address) is { IsOpaque: false, Scheme: not ("data" or "javascript" or "file") } address
            && Guard?.AllowsBase(element, href, address) != false
            ? new ReferenceBase(null, address)
            : own;
    }

    private static bool IsBase(HtmlElement element) =>
        element is { LocalName: "base", IsSvg: false } && element.HasAttribute("href");

    // As the network cuts it (Referrer Policy §8.4, strict-origin-when-cross-origin) for the page that is shown at last.
    private static string ReferrerFor(string? referrer, WebAddress to)
    {
        if (referrer is null || WebAddress.Parse(referrer, null) is not { Scheme: "http" or "https" } from)
            return "";
        if (from.Origin == to.Origin)
            return WithoutUser(from).ToString();
        return from.Scheme == "https" && to.Scheme != "https" ? "" : from.Origin + "/";
    }

    /// <summary>Gets an address without its user, its password and its fragment.</summary>
    public static WebAddress WithoutUser(WebAddress address) =>
        (address.With("username", "")?.With("password", "") ?? address) with
        {
            Fragment = null,
        };
}
