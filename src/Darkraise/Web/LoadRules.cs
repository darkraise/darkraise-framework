using System.Text;
using Darkraise.Web.Bindings;
using Darkraise.Web.Networking;

namespace Darkraise.Web;

/// <summary>What a page does that a Content-Security-Policy may limit, by the directive that says so first.</summary>
internal enum PolicyDirective
{
    ScriptElement,
    ScriptAttribute,
    StyleElement,
    StyleAttribute,
    Image,
    Font,
    Connect,
    Frame,
    Media,
    Object,
    Base,
    FormAction,
}

/// <summary>What of a page's markup runs or styles by itself (CSP 3 §4.2.3).</summary>
internal enum InlineKind
{
    Script,
    Handler,

    // A javascript: address.
    Address,
    Style,
    StyleAttribute,
}

/// <summary>What the element that names a file says for it.</summary>
/// <param name="Nonce">Its nonce, or "".</param>
/// <param name="Integrity">The hashes that it gives, or null.</param>
/// <param name="IsByParser">Whether the parser put it there, and no script.</param>
internal readonly record struct LoadTerms(string Nonce, string? Integrity, bool IsByParser);

/// <summary>One policy, as far as it limits what a page loads, runs and sends. It does not change.</summary>
internal sealed class LoadPolicy
{
    // The directives that decide for each, the first that the policy has (CSP 3 §6.8.3).
    private static readonly string[][] Deciding =
    [
        ["script-src-elem", "script-src", "default-src"],
        ["script-src-attr", "script-src", "default-src"],
        ["style-src-elem", "style-src", "default-src"],
        ["style-src-attr", "style-src", "default-src"],
        ["img-src", "default-src"],
        ["font-src", "default-src"],
        ["connect-src", "default-src"],
        ["frame-src", "child-src", "default-src"],
        ["media-src", "default-src"],
        ["object-src", "default-src"],
        ["base-uri"],
        ["form-action"],
    ];

    private const int MostPlaces = 8;

    // A policy in the markup does not have them (CSP 3 §3.3).
    private static readonly string[] OfHeadersAlone = ["report-uri", "frame-ancestors", "sandbox"];

    private readonly SourceList?[] _lists = new SourceList?[Deciding.Length];

    private LoadPolicy(int id, string text) => (Id, Text) = (id, text);

    public int Id { get; }

    /// <summary>Gets the policy as it was written, without what does not count where it stands.</summary>
    public string Text { get; }

    /// <summary>Gets whether it refuses nothing, and what goes against it is told alone.</summary>
    public bool IsReport { get; private init; }

    /// <summary>Gets whether requests over http are made over https instead.</summary>
    public bool Upgrades { get; private init; }

    /// <summary>Gets whether it limits what is loaded, run, styled or sent, and not only what texts become.</summary>
    public bool LimitsLoads => Array.Exists(_lists, static list => list is not null);

    /// <summary>Gets whether a text has to be checked by the page before it becomes markup or code.</summary>
    public bool RequiresTrustedTypes { get; private init; }

    /// <summary>Gets the names of the policies for texts that the page may make, with the keywords; null for any.</summary>
    public string[]? TrustedNames { get; private init; }

    /// <summary>Gets the directive that says whether a text may become code, as written; null for none.</summary>
    public string? CodeDirective { get; private init; }

    /// <summary>Gets what that directive names.</summary>
    public SourceList? Code { get; private init; }

    /// <summary>Gets what <c>frame-ancestors</c> names, which <see cref="FramingRules"/> decides by; null for none.</summary>
    public string[]? Framing { get; private init; }

    /// <summary>Gets where the server is told of what goes against it, unless <see cref="ReportTo"/> says so.</summary>
    public IReadOnlyList<WebAddress> ReportUris { get; private init; } = [];

    /// <summary>Gets the name of the endpoint that is told, or null.</summary>
    public string? ReportTo { get; private init; }

    public SourceList? this[PolicyDirective directive] => _lists[(int)directive];

    public static string NameOf(PolicyDirective directive) => Deciding[(int)directive][0];

    /// <summary>Reads a policy (CSP 3 §2.2.1); null when it limits nothing of this.</summary>
    /// <param name="policy">The policy.</param>
    /// <param name="id">What tells it from the page's others.</param>
    /// <param name="self">The address of the page that it came with.</param>
    /// <param name="isReport">Whether it refuses nothing.</param>
    /// <param name="isOfMarkup">Whether a <c>meta</c> element gives it.</param>
    /// <param name="limitsLoads">Whether it limits more than what becomes code.</param>
    public static LoadPolicy? Read(
        string policy,
        int id,
        WebAddress self,
        bool isReport = false,
        bool isOfMarkup = false,
        bool limitsLoads = true
    )
    {
        var directives = new Dictionary<string, string>(StringComparer.Ordinal);
        List<string> kept = [];
        foreach (Range part in policy.AsSpan().Split(';'))
        {
            string directive = policy[part];
            if (!Ascii.IsValid(directive) || ContentPolicies.WordsOf(directive) is not [var first, ..])
                continue;
            string name = first.ToLowerInvariant();
            if (isOfMarkup && OfHeadersAlone.Contains(name))
                continue;
            kept.Add(directive);
            directives.TryAdd(name, directive);
        }
        string? code = directives.GetValueOrDefault("script-src") ?? directives.GetValueOrDefault("default-src");
        var read = new LoadPolicy(id, isOfMarkup ? string.Join(';', kept).Trim() : policy.Trim())
        {
            IsReport = isReport,
            Upgrades = !isReport && directives.ContainsKey("upgrade-insecure-requests"),
            RequiresTrustedTypes =
                WordsOf("require-trusted-types-for")?.Contains("'script'", StringComparer.OrdinalIgnoreCase) == true,
            TrustedNames = WordsOf("trusted-types"),
            CodeDirective = code?.Trim(),
            Code = code is null ? null : new SourceList(ContentPolicies.WordsOf(code).AsSpan(1)),
            ReportUris =
            [
                .. (WordsOf("report-uri") ?? [])
                    .Take(MostPlaces)
                    .Select(place => WebAddress.Parse(place, self))
                    .OfType<WebAddress>()
                    .Where(static place => place.Scheme is "http" or "https"),
            ],
            ReportTo = WordsOf("report-to")?.FirstOrDefault(),
            Framing = WordsOf("frame-ancestors"),
        };
        if (limitsLoads)
        {
            var lists = new Dictionary<string, SourceList>(StringComparer.Ordinal);
            for (int i = 0; i < Deciding.Length; i++)
                if (Array.Find(Deciding[i], directives.ContainsKey) is { } name)
                {
                    if (!lists.TryGetValue(name, out SourceList? list))
                        lists[name] = list = new SourceList(WordsOf(name));
                    read._lists[i] = list;
                }
        }
        return
            read.LimitsLoads
            || read.Code is not null
            || read is { Upgrades: true } or { RequiresTrustedTypes: true }
            || read.TrustedNames is not null
            || read.Framing is not null && (read.ReportTo is not null || read.ReportUris.Count > 0)
            ? read
            : null;

        string[]? WordsOf(string name) =>
            directives.TryGetValue(name, out string? directive) ? ContentPolicies.WordsOf(directive)[1..] : null;
    }

    /// <summary>Makes the policy that lets nothing through.</summary>
    public static LoadPolicy Nothing(int id)
    {
        var nothing = new SourceList([]);
        var made = new LoadPolicy(id, "default-src 'none'")
        {
            TrustedNames = [],
            CodeDirective = "default-src 'none'",
            Code = nothing,
        };
        Array.Fill(made._lists, nothing);
        return made;
    }
}

/// <summary>The policies that hold at one time, all of which have to allow what a page does. They do not change.</summary>
/// <param name="policies">The policies, with those that only report.</param>
/// <param name="self">The address of the page.</param>
/// <param name="isUpgraded">Whether a page around this one has its requests made over https, and those of its frames.</param>
internal sealed class LoadRules(LoadPolicy[] policies, WebAddress self, bool isUpgraded)
{
    /// <summary>Gets whether requests over http are made over https instead (Upgrade Insecure Requests §4.1).</summary>
    public bool Upgrades { get; } = isUpgraded || Array.Exists(policies, static policy => policy.Upgrades);

    /// <summary>Gets what an address of one kind has to be held to.</summary>
    /// <param name="directive">The kind.</param>
    /// <param name="terms">What the element that names it says.</param>
    public LoadGate GateOf(PolicyDirective directive, LoadTerms terms = default)
    {
        List<(LoadPolicy Policy, SourceList List)>? holding = null;
        foreach (LoadPolicy policy in policies)
            if (policy[directive] is { } list && !IsGivenFreely(list, directive, terms))
                (holding ??= []).Add((policy, list));
        // The address of a base is not asked for.
        bool upgrades = Upgrades && directive != PolicyDirective.Base;
        return holding is null && !upgrades ? LoadGate.Open : new LoadGate(directive, holding ?? [], self, upgrades);
    }

    /// <summary>Gets the policies that a text of the markup goes against, those that only report too; null for none.</summary>
    public List<LoadPolicy>? ViolatedBy(InlineKind kind, string text, string nonce, bool isByParser)
    {
        List<LoadPolicy>? violated = null;
        PolicyDirective directive = DirectiveOf(kind);
        foreach (LoadPolicy policy in policies)
            if (
                policy[directive] is { } list
                && !list.AllowsInline(
                    text,
                    kind is InlineKind.Script or InlineKind.Style,
                    kind is InlineKind.Script or InlineKind.Handler or InlineKind.Address,
                    nonce,
                    isByParser
                )
            )
                (violated ??= []).Add(policy);
        return violated;
    }

    public static PolicyDirective DirectiveOf(InlineKind kind) =>
        kind switch
        {
            InlineKind.Handler => PolicyDirective.ScriptAttribute,
            InlineKind.Style => PolicyDirective.StyleElement,
            InlineKind.StyleAttribute => PolicyDirective.StyleAttribute,
            _ => PolicyDirective.ScriptElement,
        };

    // CSP 3 §6.7.1.1 and §6.1.13.1: the address does not count.
    private static bool IsGivenFreely(SourceList list, PolicyDirective directive, LoadTerms terms) =>
        directive switch
        {
            PolicyDirective.StyleElement => list.HasNonce(terms.Nonce ?? ""),
            PolicyDirective.ScriptElement => list.HasNonce(terms.Nonce ?? "")
                || list.HasHashes(terms.Integrity)
                || list.IsStrictDynamic && !terms.IsByParser,
            _ => false,
        };
}

/// <summary>
/// What the address of one file is held to, and each address that a redirect leads to. It does not change, so the network may ask
/// it on any thread. Two are equal that hold an address to the same.
/// </summary>
internal sealed class LoadGate : IEquatable<LoadGate>
{
    private static readonly WebAddress Data = WebAddress.Parse("data:,", null)!;

    private readonly List<(LoadPolicy Policy, SourceList List)> _lists;
    private readonly WebAddress? _self;
    private readonly PolicyDirective _directive;

    internal LoadGate(PolicyDirective directive, List<(LoadPolicy Policy, SourceList List)> lists, WebAddress self, bool upgrades)
    {
        (_directive, _lists, _self, Upgrades) = (directive, lists, self, upgrades);
        Key = $"{DirectiveName}:{string.Join(',', lists.Select(held => held.Policy.Id))}{(upgrades ? "+" : "")}";
        MayRedirectTo = address =>
            WebAddress.Parse(address, null) is { } to
            && ViolatedBy(to, isRedirected: true)?.Exists(static policy => !policy.IsReport) != true;
    }

    private LoadGate()
    {
        _lists = [];
        Key = "";
    }

    /// <summary>Gets the one that lets everything through.</summary>
    public static LoadGate Open { get; } = new();

    /// <summary>Gets what tells it from those that hold an address to something else.</summary>
    public string Key { get; }

    /// <summary>Gets the name of the directive that decides, as the page is told it (CSP 3 §6.8.1).</summary>
    public string DirectiveName => LoadPolicy.NameOf(_directive);

    /// <summary>Gets whether an address over http is asked for over https instead.</summary>
    public bool Upgrades { get; }

    /// <summary>Gets what a network asks before it follows a redirect; null when it may follow any.</summary>
    public Func<string, bool>? MayRedirectTo { get; }

    /// <summary>Gets whether one of the policies from a number on decides, and not by reports alone.</summary>
    public bool HasNewer(int since) => _lists.Exists(held => held.Policy.Id >= since && !held.Policy.IsReport);

    /// <summary>Gets the address to ask for in place of one.</summary>
    public WebAddress Upgraded(WebAddress address) => Upgrades ? InsecureRequests.Upgraded(address) : address;

    /// <summary>Gets why a file is not asked for, or null.</summary>
    public string? RefusalOf(WebReference file) =>
        ReferenceEquals(this, Open) ? null
        : AddressOf(file) is { } address ? RefusalOf(address)
        : null;

    /// <summary>Gets why an address is not asked for, or null.</summary>
    /// <param name="address">The address.</param>
    public string? RefusalOf(WebAddress address)
    {
        address = Upgraded(address);
        foreach ((LoadPolicy policy, SourceList list) in _lists)
            if (!policy.IsReport && !Allows(list, address, isRedirected: false))
                return Refusal;
        return null;
    }

    /// <summary>
    /// Gets the policies that an address goes against, those that only report too; null for none. These see the address before it is
    /// upgraded (Upgrade Insecure Requests §3.4).
    /// </summary>
    /// <param name="address">The address as it was named.</param>
    /// <param name="asked">The address that is asked for, where the network changes it itself; null for the same.</param>
    /// <param name="isRedirected">Whether a redirect led there.</param>
    public List<LoadPolicy>? ViolatedBy(WebAddress address, WebAddress? asked = null, bool isRedirected = false)
    {
        List<LoadPolicy>? violated = null;
        asked = Upgraded(asked ?? address);
        foreach ((LoadPolicy policy, SourceList list) in _lists)
            if (!Allows(list, policy.IsReport ? address : asked, isRedirected))
                (violated ??= []).Add(policy);
        return violated;
    }

    /// <summary>Gets what the sources of a policy are held against for a file; null for one that they do not know.</summary>
    public static WebAddress? AddressOf(WebReference file) =>
        file.Kind == WebReferenceKind.Data ? Data : WebAddress.Parse(file.Location, null);

    /// <summary>Gets what a page is told of a file that is not asked for.</summary>
    public string Refusal => Reason(_directive);

    public static string Reason(PolicyDirective directive) =>
        $"The page's Content-Security-Policy does not allow it ({LoadPolicy.NameOf(directive)}).";

    public bool Equals(LoadGate? other) => other?.Key == Key;

    public override bool Equals(object? obj) => Equals(obj as LoadGate);

    public override int GetHashCode() => Key.GetHashCode(StringComparison.Ordinal);

    // CSP 3 §6.7.1.1: places do not count beside 'strict-dynamic'.
    private bool Allows(SourceList list, WebAddress address, bool isRedirected) =>
        !(_directive == PolicyDirective.ScriptElement && list.IsStrictDynamic) && list.Matches(address, _self!, isRedirected);
}

/// <summary>
/// The redirects of one request, which the policies of its page are held against: each that one goes against is told once. Used on
/// any thread.
/// </summary>
/// <param name="gate">What the request is held to.</param>
/// <param name="tell">Takes each policy that was gone against.</param>
internal sealed class HeldWay(LoadGate gate, Action<LoadPolicy> tell)
{
    private readonly HashSet<int> _told = [];

    /// <summary>Whether the request may be sent on to an address.</summary>
    public bool MayGoTo(string address)
    {
        if (WebAddress.Parse(address, null) is not { } to)
            return false;
        bool isAllowed = true;
        foreach (LoadPolicy policy in gate.ViolatedBy(to, isRedirected: true) ?? [])
        {
            isAllowed &= policy.IsReport;
            bool isNew;
            lock (_told)
                isNew = _told.Add(policy.Id);
            if (isNew)
                tell(policy);
        }
        return isAllowed;
    }
}

/// <summary>Which requests over http are made over https instead (Upgrade Insecure Requests §4.1).</summary>
internal static class InsecureRequests
{
    /// <summary>Whether an address is asked for over a connection that anybody on the way may change.</summary>
    public static bool IsInsecure(WebAddress address) =>
        address is { Scheme: "http", Hostname.Length: > 0 } && !LocalNetwork.IsTrustworthy(address);

    public static WebAddress Upgraded(WebAddress address) =>
        IsInsecure(address) ? address.With("protocol", "https") ?? address : address;
}
