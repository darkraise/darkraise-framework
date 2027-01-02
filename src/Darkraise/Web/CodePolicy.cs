using Darkraise.Scripting.Runtime;
using Darkraise.Text.Html.Core;
using Darkraise.Web.Bindings;
using Darkraise.Web.Networking;

namespace Darkraise.Web;

/// <summary>
/// The policies of a page of the web, those of its server and those of its markup in their order: whether its scripts may make code
/// from text, which every policy has to allow (CSP 3 §4.4.1, Trusted Types §4.4), and which policies limit what it loads.
/// </summary>
/// <param name="self">The address of the page, which <c>'self'</c> stands for.</param>
internal sealed class CodePolicy(WebAddress self)
{
    // Those that limit what is loaded, each from its place on. What has no room lets nothing through.
    private const int MostPolicies = 64;
    private const int MostText = 64 * 1024;
    private const int OfServer = -1;

    private readonly List<(int Order, LoadPolicy Policy)> _loads = [];
    private readonly Dictionary<int, LoadRules> _rules = [];
    private int _loadText;

    private const string Header = "Content-Security-Policy";
    private const string Refused = "Evaluating a string as JavaScript violates ";

    // A policy of the markup counts from its element on, by its place among the document's scripts.
    private readonly Queue<(int Order, string Policies)> _ahead = new();
    private string? _refusing;

    // The `trusted-types` directives, which say what policies for its texts the page may make.
    private readonly List<string> _namesOfPolicies = [];
    private readonly HashSet<string> _knownNames = new(StringComparer.Ordinal);
    private int _sizeOfNames;

    // Scripts can add policies without end: a directive that has no room lets no name through.
    private const int MostNames = 64 * 1024;

    /// <summary>Gets whether a policy lets no text become code without the page's own check of it: a <c>TrustedScript</c>.</summary>
    public bool RequiresTrustedTypes { get; private set; }

    /// <summary>Gets why text becomes no code, as the message of the error that Chrome throws; null when it may.</summary>
    public string? Refusal =>
        RequiresTrustedTypes ? Refused + "this document's Trusted Type assignment requirements." : TrustedRefusal;

    /// <summary>Gets why not even a text that the page checked becomes code; null when it may.</summary>
    public string? TrustedRefusal =>
        _refusing is not null
            ? Refused
                + "the following Content Security Policy directive because 'unsafe-eval' is not an allowed source of script: "
                + _refusing
                + "\".\n"
            : null;

    /// <summary>Tells whether the page may make a policy of a name for its texts (Trusted Types §4.1.3).</summary>
    /// <param name="name">The name.</param>
    /// <param name="isTaken">Whether it has one of that name.</param>
    public PolicyNameRefusal RefusalOfName(string name, bool isTaken)
    {
        foreach (string names in _namesOfPolicies)
        {
            bool mayRepeat = Has(names, "'allow-duplicates'");
            if (isTaken && !mayRepeat)
                return PolicyNameRefusal.Taken;
            if (!ContentPolicies.WordsOf(names).Skip(1).Any(word => word == "*" || word == name && !word.StartsWith('\'')))
                return PolicyNameRefusal.Disallowed;
        }
        return isTaken && name == "default" ? PolicyNameRefusal.Taken : PolicyNameRefusal.None;
    }

    /// <summary>Gets whether a policy limits what the page loads, runs or sends.</summary>
    public bool HasLimits => _loads.Count > 0;

    /// <summary>Gets whether there is no room for more of those, and nothing is let through.</summary>
    public bool IsFull { get; private set; }

    /// <summary>Gets how far the document is read, by the place among its scripts.</summary>
    public int Reached { get; private set; } = OfServer;

    /// <summary>Gets what holds at a place of the document: the policies before it. Null when none limits anything.</summary>
    public LoadRules? RulesAt(int order)
    {
        // Those of one place hold at each later one too, so that their number tells which they are.
        int count = 0;
        foreach ((int place, _) in _loads)
            if (place <= order)
                count++;
        if (count == 0)
            return null;
        if (!_rules.TryGetValue(count, out LoadRules? rules))
            _rules[count] = rules = new LoadRules(
                [.. _loads.Where(load => load.Order <= order).Select(static load => load.Policy)],
                self
            );
        return rules;
    }

    /// <summary>Takes the policies of an answer.</summary>
    /// <param name="headers">The answer's headers.</param>
    /// <param name="limitsLoads">Whether they limit what the page loads too: not where the page is our own around a file.</param>
    public void Add(IReadOnlyList<NetworkHeader> headers, bool limitsLoads = true)
    {
        foreach (string policy in ContentPolicies.ValuesOf(headers, Header))
        {
            AddPolicy(policy);
            if (limitsLoads)
                AddLoads(policy, OfServer);
        }
    }

    /// <summary>Whether an element is a <c>meta</c> of the head that gives a policy.</summary>
    public static bool IsPolicy(HtmlElement element) => PoliciesOf(element) is not null;

    /// <summary>Takes the policies of a <c>meta</c> element that a script put into the head.</summary>
    public void Add(HtmlElement meta)
    {
        if (PoliciesOf(meta) is not { } policies)
            return;
        AddPolicies(policies);
        AddLoads(policies, Reached);
    }

    /// <summary>Takes the policies of a <c>meta</c> element of the markup, which count from there on.</summary>
    /// <param name="meta">The element.</param>
    /// <param name="order">Its place among the document's scripts.</param>
    public void AddAhead(HtmlElement meta, int order)
    {
        if (PoliciesOf(meta) is not { } policies)
            return;
        _ahead.Enqueue((order, policies));
        AddLoads(policies, order);
    }

    /// <summary>The document is read up to a place.</summary>
    public void Reach(int order)
    {
        Reached = Math.Max(Reached, order);
        while (_ahead.TryPeek(out (int Order, string Policies) next) && next.Order <= order)
        {
            AddPolicies(next.Policies);
            _ahead.Dequeue();
        }
    }

    /// <summary>Makes the policies of a page whose markup this page gives.</summary>
    public CodePolicy Copy()
    {
        var copy = new CodePolicy(self)
        {
            _loadText = _loadText,
            IsFull = IsFull,
            _refusing = _refusing,
            RequiresTrustedTypes = RequiresTrustedTypes,
            _sizeOfNames = _sizeOfNames,
        };
        copy._namesOfPolicies.AddRange(_namesOfPolicies);
        copy._knownNames.UnionWith(_knownNames);
        foreach ((_, string policies) in _ahead)
            copy.AddPolicies(policies);
        copy._loads.AddRange(_loads.Select(static load => (OfServer, load.Policy)));
        return copy;
    }

    private static string? PoliciesOf(HtmlElement element) =>
        element is { LocalName: "meta", IsSvg: false, ParentElement: { LocalName: "head", IsSvg: false } }
        && Header.Equals(element.GetAttributeValue("http-equiv"), StringComparison.OrdinalIgnoreCase)
            ? element.GetAttributeValue("content")
            : null;

    private void AddLoads(string policies, int order)
    {
        foreach (Range part in policies.AsSpan().Split(','))
        {
            if (IsFull)
                return;
            string policy = policies[part];
            IsFull = _loads.Count == MostPolicies - 1 || policy.Length > MostText - _loadText;
            LoadPolicy? read = IsFull ? LoadPolicy.Nothing(_loads.Count) : LoadPolicy.Read(policy, _loads.Count);
            if (read is null)
                continue;
            _loadText += policy.Length;
            _loads.Add((order, read));
            _rules.Clear();
        }
    }

    private void AddPolicies(string policies)
    {
        foreach (string policy in policies.Split(','))
            AddPolicy(policy);
    }

    private void AddPolicy(string policy)
    {
        if (ContentPolicies.DirectiveOf(policy, "require-trusted-types-for") is { } groups && Has(groups, "'script'"))
            RequiresTrustedTypes = true;
        if (ContentPolicies.DirectiveOf(policy, "trusted-types") is { } names)
        {
            if (_sizeOfNames + names.Length > MostNames)
                names = "trusted-types";
            if (_knownNames.Add(names))
            {
                _namesOfPolicies.Add(names);
                _sizeOfNames += names.Length + 16;
            }
        }
        if (
            (ContentPolicies.DirectiveOf(policy, "script-src") ?? ContentPolicies.DirectiveOf(policy, "default-src"))
                is { } sources
            && !Has(sources, "'unsafe-eval'")
        )
            _refusing ??= RuntimeIssues.Cut(sources);
    }

    private static bool Has(string directive, string word) =>
        ContentPolicies.WordsOf(directive).Skip(1).Contains(word, StringComparer.OrdinalIgnoreCase);
}
