using System.Buffers;
using Darkraise.Web.Bindings;

namespace Darkraise.Web.Networking;

/// <summary>How the servers a request has gone to stand to the page that asks, the farthest of them.</summary>
internal enum PageRelation
{
    // Nobody asks but the user.
    None,
    SameOrigin,
    SameSite,
    CrossSite,
}

/// <summary>One address on the way of a request: its own, or that of a redirect, with what is sent there.</summary>
internal sealed record PageStep
{
    private const int MaxAddress = 65_000;

    private static readonly SearchValues<char> Visible = SearchValues.Create([
        .. Enumerable.Range('!', '~' - '!' + 1).Select(c => (char)c),
    ]);

    // The Fetch standard's bad ports: servers of other protocols, which a request can be made to speak to.
    // csharpier-ignore
    private static readonly HashSet<int> BlockedPorts =
    [
        0, 1, 7, 9, 11, 13, 15, 17, 19, 20, 21, 22, 23, 25, 37, 42, 43, 53, 69, 77, 79, 87, 95, 101, 102, 103, 104, 109, 110,
        111, 113, 115, 117, 119, 123, 135, 137, 139, 143, 161, 179, 389, 427, 465, 512, 513, 514, 515, 526, 530, 531, 532,
        540, 548, 554, 556, 563, 587, 601, 636, 989, 990, 993, 995, 1719, 1720, 1723, 2049, 3659, 4045, 4190, 5060, 5061,
        6000, 6566, 6665, 6666, 6667, 6668, 6669, 6679, 6697, 10080,
    ];

    private PageStep(NetworkRequest request, WebAddress address)
    {
        Request = request;
        Method = request.Method;
        Body = Method is "GET" or "HEAD" ? null : request.Body;
        SetAddress(address);
        Relation = RelationTo(request.Initiator, Origin);
        ReferrerPolicy = request.ReferrerPolicy;
        Referrer = request.Referrer;
    }

    public NetworkRequest Request { get; }

    // Without credentials, which are neither sent nor kept.
    public WebAddress Address { get; private set; } = null!;

    public WebOrigin Origin { get; private set; } = null!;

    public string Method { get; private init; }

    public ReadOnlyMemory<byte>? Body { get; private init; }

    public int Redirects { get; private init; }

    // A redirect took the body away, and the headers that describe it go with it.
    public bool HasLostBody { get; private init; }

    // What the page gave for its own server is not passed on to another.
    public bool HasLeftOrigin { get; private init; }

    /// <summary>
    /// Gets the server that the request began at when that one is local, or may be behind a proxy; null when it began on the
    /// internet.
    /// </summary>
    public WebOrigin? LocalStart { get; private init; }

    /// <summary>Gets whether a server of the internet sent the request on to this step or to one before it.</summary>
    public bool IsSentByInternet { get; private init; }

    /// <summary>Gets whether any server sent the request on to another one.</summary>
    public bool HasLeftHost { get; private init; }

    // The Fetch standard's tainted origin: another server sent the request on to a third one, which is not told who asks.
    public bool HasNullOrigin { get; private init; }

    public PageRelation Relation { get; private init; }

    public NetworkReferrerPolicy ReferrerPolicy { get; private init; }

    // What the server before this one was told, so that a redirect only takes away from it.
    public string? Referrer { get; private init; }

    // A page and a frame are opened, whoever leads there.
    public bool IsNavigation => Request.Destination is NetworkDestination.Document or NetworkDestination.Frame;

    /// <summary>Gets what the page may know of an answer to this step (the Fetch standard's response tainting).</summary>
    public NetworkResponseType Type =>
        IsNavigation || Relation is PageRelation.None or PageRelation.SameOrigin ? NetworkResponseType.Basic
        : Request.Mode == NetworkMode.Cors ? NetworkResponseType.Cors
        : NetworkResponseType.Opaque;

    public bool UsesCookies =>
        Request.Credentials == NetworkCredentials.Include
        || Request.Credentials == NetworkCredentials.SameOrigin && Type == NetworkResponseType.Basic;

    /// <summary>Gets the page's origin as the server is told it.</summary>
    public string InitiatorText => HasNullOrigin ? "null" : Request.Initiator?.Origin.ToString() ?? "null";

    /// <summary>Gets the address as it is asked for: absolute and without its fragment.</summary>
    public string Text { get; private set; } = "";

    public string Host => Address.Hostname!;

    public bool IsTrustworthy => LocalNetwork.IsTrustworthy(Address);

    public static PageStep First(NetworkRequest request, WebAddress address) => new(request, address);

    /// <summary>The step a redirect leads to (Fetch, HTTP-redirect fetch).</summary>
    /// <param name="status">The status of the answer that leads there.</param>
    /// <param name="location">Where to.</param>
    /// <param name="policy">The referrer policy that the answer sets; null for none.</param>
    /// <param name="side">Whether the answer is known to come from this computer or the local network, and whether it may.</param>
    public PageStep Redirected(
        int status,
        WebAddress location,
        NetworkReferrerPolicy? policy,
        (bool IsLocal, bool MayBeLocal) side
    )
    {
        bool becomesGet = status is 301 or 302 && Method == "POST" || status == 303 && Method is not ("GET" or "HEAD");
        var next = this with
        {
            Method = becomesGet ? "GET" : Method,
            Body = becomesGet ? null : Body,
            HasLostBody = HasLostBody || becomesGet,
            Redirects = Redirects + 1,
            LocalStart = Redirects == 0 && side.MayBeLocal ? Origin : LocalStart,
            IsSentByInternet = IsSentByInternet || !side.IsLocal,
        };
        next.SetAddress(location.Fragment is null ? location with { Fragment = Address.Fragment } : location);
        bool leaves = !next.Origin.Equals(Origin);
        PageRelation relation = RelationTo(Request.Initiator, next.Origin);
        return next with
        {
            HasLeftOrigin = HasLeftOrigin || leaves,
            HasLeftHost = HasLeftHost || next.Host != Host,
            HasNullOrigin = HasNullOrigin || leaves && Request.Initiator is { } asks && !asks.Origin.Equals(Origin),
            Relation = relation > Relation ? relation : Relation,
            ReferrerPolicy = policy ?? ReferrerPolicy,
            Referrer = PageRequestHeaders.ReferrerFor(this),
        };
    }

    /// <summary>The question whether the server takes this step (Fetch, CORS-preflight fetch).</summary>
    public PageStep Question() => this with { Method = "OPTIONS", Body = null, IsQuestion = true };

    public bool IsQuestion { get; private init; }

    /// <summary>Says why the step is not taken, whatever its server is; null when it may be.</summary>
    public PageNetworkException? Refusal()
    {
        if (Address.Scheme is not ("http" or "https"))
            return Refused($"Addresses of the kind {PageFault.Named(Address.Scheme)}: are not opened here.");
        if (Address.Port is { } port && BlockedPorts.Contains(port))
            return Refused($"The port {port} of {PageFault.Named(Host)} is not one for web pages.");
        if (Text.Length > MaxAddress)
            return Refused("The address is too long.");
        if (Text.AsSpan().ContainsAnyExcept(Visible))
            return Refused("The address is not a valid one.");
        if (Request.Destination != NetworkDestination.Document && IsSecurePage(Request.Initiator) && !IsTrustworthy)
            return new(
                NetworkFailure.RefusedInsecure,
                $"A secure page asked for a part of itself over an insecure connection, from {PageFault.Named(Host)}."
            );
        if (Type == NetworkResponseType.Basic || Request.Mode == NetworkMode.Cors)
            return null;
        if (Request.Mode == NetworkMode.SameOrigin)
            return new(
                NetworkFailure.RefusedCrossOrigin,
                $"The page asked its own server alone, and the request led to {PageFault.Named(Host)}."
            );
        if (
            !CrossOriginRules.IsSafe(Method)
            || Request.Redirect != NetworkRedirect.Follow && Request.Destination != NetworkDestination.Report
        )
            return new(
                NetworkFailure.RefusedCrossOrigin,
                $"The page asked {PageFault.Named(Host)} without its word, which this request needs."
            );
        return null;
    }

    public static bool IsSecurePage(NetworkInitiator? initiator) =>
        initiator is { } page && (page.IsSecurePage || page.Origin.Scheme == "https" || page.TopLevel.Scheme == "https");

    private static PageNetworkException Refused(string sentence) => new(NetworkFailure.RefusedAddress, sentence);

    private static PageRelation RelationTo(NetworkInitiator? page, WebOrigin origin) =>
        page is null ? PageRelation.None
        : page.Origin.Equals(origin) ? PageRelation.SameOrigin
        : WebSite.AreSame(page.Origin, origin) ? PageRelation.SameSite
        : PageRelation.CrossSite;

    public static WebAddress WithoutUser(WebAddress address)
    {
        address = address.With("username", "") ?? address;
        return address.With("password", "") ?? address;
    }

    private void SetAddress(WebAddress address)
    {
        Address = WithoutUser(address);
        Text = (Address with { Fragment = null }).ToString();
        Origin = WebOrigin.Of(Text);
    }
}
