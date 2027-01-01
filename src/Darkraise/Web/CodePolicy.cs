using Darkraise.Scripting.Runtime;
using Darkraise.Text.Html.Core;
using Darkraise.Web.Bindings;
using Darkraise.Web.Networking;

namespace Darkraise.Web;

/// <summary>
/// Whether the scripts of a page of the web may make code from text: every policy of its server and of its markup has to allow it
/// (CSP 3 §4.4.1, Trusted Types §4.4).
/// </summary>
internal sealed class CodePolicy
{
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

    /// <summary>Takes the policies of an answer.</summary>
    public void Add(IReadOnlyList<NetworkHeader> headers)
    {
        foreach (string policy in ContentPolicies.ValuesOf(headers, Header))
            AddPolicy(policy);
    }

    /// <summary>Takes the policies of a <c>meta</c> element that a script put into the head.</summary>
    public void Add(HtmlElement meta)
    {
        if (PoliciesOf(meta) is { } policies)
            AddPolicies(policies);
    }

    /// <summary>Takes the policies of a <c>meta</c> element of the markup, which count from there on.</summary>
    /// <param name="meta">The element.</param>
    /// <param name="order">Its place among the document's scripts.</param>
    public void AddAhead(HtmlElement meta, int order)
    {
        if (PoliciesOf(meta) is { } policies)
            _ahead.Enqueue((order, policies));
    }

    /// <summary>The document is read up to a place.</summary>
    public void Reach(int order)
    {
        while (_ahead.TryPeek(out (int Order, string Policies) next) && next.Order <= order)
        {
            AddPolicies(next.Policies);
            _ahead.Dequeue();
        }
    }

    /// <summary>Makes the policies of a page whose markup this page gives.</summary>
    public CodePolicy Copy()
    {
        var copy = new CodePolicy
        {
            _refusing = _refusing,
            RequiresTrustedTypes = RequiresTrustedTypes,
            _sizeOfNames = _sizeOfNames,
        };
        copy._namesOfPolicies.AddRange(_namesOfPolicies);
        copy._knownNames.UnionWith(_knownNames);
        foreach ((_, string policies) in _ahead)
            copy.AddPolicies(policies);
        return copy;
    }

    private static string? PoliciesOf(HtmlElement element) =>
        element is { LocalName: "meta", IsSvg: false, ParentElement: { LocalName: "head", IsSvg: false } }
        && Header.Equals(element.GetAttributeValue("http-equiv"), StringComparison.OrdinalIgnoreCase)
            ? element.GetAttributeValue("content")
            : null;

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
