using System.Buffers;
using System.Net;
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

    // The Fetch standard's tainted origin: another server sent the request on to a third one, which is not told who asks.
    public bool HasNullOrigin { get; private init; }

    public PageRelation Relation { get; private init; }

    /// <summary>Gets the address as it is asked for: absolute and without its fragment.</summary>
    public string Text { get; private set; } = "";

    public string Host => Address.Hostname!;

    /// <summary>Gets whether the way to the server cannot be read by others (the standard's trustworthy addresses).</summary>
    public bool IsTrustworthy =>
        Address.Scheme == "https"
        || LocalNetwork.IsLocalhost(Host)
        || Host == "[::1]"
        || Host.StartsWith("127.", StringComparison.Ordinal) && IPAddress.TryParse(Host, out _);

    public static PageStep First(NetworkRequest request, WebAddress address) => new(request, address);

    /// <summary>The step a redirect leads to (Fetch, HTTP-redirect fetch).</summary>
    public PageStep Redirected(int status, WebAddress location)
    {
        bool becomesGet = status is 301 or 302 && Method == "POST" || status == 303 && Method is not ("GET" or "HEAD");
        var next = this with
        {
            Method = becomesGet ? "GET" : Method,
            Body = becomesGet ? null : Body,
            HasLostBody = HasLostBody || becomesGet,
            Redirects = Redirects + 1,
        };
        next.SetAddress(location.Fragment is null ? location with { Fragment = Address.Fragment } : location);
        bool leaves = !next.Origin.Equals(Origin);
        PageRelation relation = RelationTo(Request.Initiator, next.Origin);
        return next with
        {
            HasLeftOrigin = HasLeftOrigin || leaves,
            HasNullOrigin = HasNullOrigin || leaves && Request.Initiator is { } asks && !asks.Origin.Equals(Origin),
            Relation = relation > Relation ? relation : Relation,
        };
    }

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
        if (
            Address.Scheme == "http"
            && Request.Destination != NetworkDestination.Document
            && Request.Initiator is { } page
            && (page.Origin.Scheme == "https" || page.TopLevel.Scheme == "https")
        )
            return new(
                NetworkFailure.RefusedInsecure,
                $"A secure page asked for a part of itself over an insecure connection, from {PageFault.Named(Host)}."
            );
        return null;
    }

    private static PageNetworkException Refused(string sentence) => new(NetworkFailure.RefusedAddress, sentence);

    private static PageRelation RelationTo(NetworkInitiator? page, WebOrigin origin) =>
        page is null ? PageRelation.None
        : page.Origin.Equals(origin) ? PageRelation.SameOrigin
        : HttpPageNetwork.AreSameSite(page.Origin, origin) ? PageRelation.SameSite
        : PageRelation.CrossSite;

    private void SetAddress(WebAddress address)
    {
        address = address.With("username", "") ?? address;
        Address = address.With("password", "") ?? address;
        Text = (Address with { Fragment = null }).ToString();
        Origin = WebOrigin.Of(Text);
    }
}
