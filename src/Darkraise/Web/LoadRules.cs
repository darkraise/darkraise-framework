using System.Text;
using Darkraise.Web.Bindings;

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

    private readonly SourceList?[] _lists = new SourceList?[Deciding.Length];

    private LoadPolicy(int id) => Id = id;

    public int Id { get; }

    public SourceList? this[PolicyDirective directive] => _lists[(int)directive];

    public static string NameOf(PolicyDirective directive) => Deciding[(int)directive][0];

    /// <summary>Reads a policy (CSP 3 §2.2.1); null when it limits nothing of this.</summary>
    public static LoadPolicy? Read(string policy, int id)
    {
        var directives = new Dictionary<string, SourceList>(StringComparer.Ordinal);
        foreach (Range part in policy.AsSpan().Split(';'))
        {
            string directive = policy[part];
            if (!Ascii.IsValid(directive) || ContentPolicies.WordsOf(directive) is not [var first, .. var sources])
                continue;
            string name = first.ToLowerInvariant();
            if (Array.Exists(Deciding, names => names.Contains(name)) && !directives.ContainsKey(name))
                directives.Add(name, new SourceList(sources));
        }
        if (directives.Count == 0)
            return null;
        var read = new LoadPolicy(id);
        for (int i = 0; i < Deciding.Length; i++)
            foreach (string name in Deciding[i])
                if (directives.TryGetValue(name, out SourceList? list))
                {
                    read._lists[i] = list;
                    break;
                }
        return read;
    }

    /// <summary>Makes the policy that lets nothing through.</summary>
    public static LoadPolicy Nothing(int id)
    {
        var made = new LoadPolicy(id);
        Array.Fill(made._lists, new SourceList([]));
        return made;
    }
}

/// <summary>The policies that hold at one time, all of which have to allow what a page does. They do not change.</summary>
internal sealed class LoadRules(LoadPolicy[] policies, WebAddress self)
{
    /// <summary>Gets what an address of one kind has to be held to.</summary>
    /// <param name="directive">The kind.</param>
    /// <param name="terms">What the element that names it says.</param>
    public LoadGate GateOf(PolicyDirective directive, LoadTerms terms = default)
    {
        List<(int Id, SourceList List)>? holding = null;
        foreach (LoadPolicy policy in policies)
            if (policy[directive] is { } list && !IsGivenFreely(list, directive, terms))
                (holding ??= []).Add((policy.Id, list));
        return holding is null ? LoadGate.Open : new LoadGate(directive, holding, self);
    }

    /// <summary>Whether a text of the markup may run or style.</summary>
    public bool AllowsInline(InlineKind kind, string text, string nonce, bool isByParser)
    {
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
                return false;
        return true;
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

    private readonly List<(int Id, SourceList List)> _lists;
    private readonly WebAddress? _self;
    private readonly PolicyDirective _directive;

    internal LoadGate(PolicyDirective directive, List<(int Id, SourceList List)> lists, WebAddress self)
    {
        (_directive, _lists, _self) = (directive, lists, self);
        Key = $"{LoadPolicy.NameOf(directive)}:{string.Join(',', lists.Select(held => held.Id))}";
        MayRedirectTo = address => WebAddress.Parse(address, null) is { } to && Allows(to, isRedirected: true);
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

    /// <summary>Gets what a network asks before it follows a redirect; null when it may follow any.</summary>
    public Func<string, bool>? MayRedirectTo { get; }

    /// <summary>Gets why a file is not asked for, or null.</summary>
    public string? RefusalOf(WebReference file) =>
        ReferenceEquals(this, Open) ? null
        : file.Kind == WebReferenceKind.Data ? RefusalOf(Data)
        : WebAddress.Parse(file.Location, null) is { } address ? RefusalOf(address)
        : null;

    /// <summary>Gets why an address is not asked for, or null.</summary>
    public string? RefusalOf(WebAddress address) => Allows(address, isRedirected: false) ? null : Reason(_directive);

    public static string Reason(PolicyDirective directive) =>
        $"The page's Content-Security-Policy does not allow it ({LoadPolicy.NameOf(directive)}).";

    public bool Equals(LoadGate? other) => other?.Key == Key;

    public override bool Equals(object? obj) => Equals(obj as LoadGate);

    public override int GetHashCode() => Key.GetHashCode(StringComparison.Ordinal);

    private bool Allows(WebAddress address, bool isRedirected)
    {
        foreach ((_, SourceList list) in _lists)
            // CSP 3 §6.7.1.1: places do not count beside 'strict-dynamic'.
            if (
                _directive == PolicyDirective.ScriptElement && list.IsStrictDynamic
                || !list.Matches(address, _self!, isRedirected)
            )
                return false;
        return true;
    }
}
