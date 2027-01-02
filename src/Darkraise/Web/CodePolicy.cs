using Darkraise.Scripting.Runtime;
using Darkraise.Text.Html.Core;
using Darkraise.Web.Bindings;
using Darkraise.Web.Networking;

namespace Darkraise.Web;

/// <summary>
/// The policies of a page of the web, those of its server and those of its markup in their order, each from its place on: what it
/// loads, runs and sends, and whether its scripts may make code from text, which every policy has to allow (CSP 3 §4.4.1, Trusted
/// Types §4.4).
/// </summary>
/// <param name="self">The address of the page, which <c>'self'</c> stands for.</param>
internal sealed class CodePolicy(WebAddress self)
{
    // What has no room lets nothing through. One that only reports is then left out.
    private const int MostPolicies = 64;
    private const int MostReporting = 16;
    private const int MostText = 64 * 1024;
    private const int MostEndpoints = 64;
    private const int OfServer = -1;

    private readonly List<(int Order, LoadPolicy Policy)> _policies = [];
    private readonly Dictionary<int, LoadRules> _rules = [];
    private readonly Dictionary<string, WebAddress> _endpoints = new(StringComparer.Ordinal);
    private readonly HashSet<(string Host, int? Port)> _upgradedHosts = [];
    private LoadPolicy[]? _holding;
    private bool _isUpgraded;
    private int _text;
    private int _reporting;
    private int _reportingText;

    private const string Header = "Content-Security-Policy";
    private const string Refused = "Evaluating a string as JavaScript violates ";

    /// <summary>Gets whether the page has to check each text before it becomes code or markup.</summary>
    public bool RequiresTrustedTypes =>
        Array.Exists(Holding(), static policy => policy is { RequiresTrustedTypes: true, IsReport: false });

    /// <summary>Gets whether a policy wants to know of each text that the page did not check, if only to report it.</summary>
    public bool WatchesTrustedTypes => Array.Exists(Holding(), static policy => policy.RequiresTrustedTypes);

    /// <summary>Gets why text becomes no code, as the message of the error that Chrome throws; null when it may.</summary>
    public string? Refusal =>
        RequiresTrustedTypes ? Refused + "this document's Trusted Type assignment requirements." : TrustedRefusal;

    /// <summary>Gets why not even a text that the page checked becomes code; null when it may.</summary>
    public string? TrustedRefusal =>
        ViolatedByCode()?.Find(static policy => !policy.IsReport) is { CodeDirective: { } directive }
            ? Refused
                + "the following Content Security Policy directive because 'unsafe-eval' is not an allowed source of script: "
                + RuntimeIssues.Cut(directive)
                + "\".\n"
            : null;

    /// <summary>Gets the policies that a text goes against by becoming code, those that only report too; null for none.</summary>
    public List<LoadPolicy>? ViolatedByCode()
    {
        List<LoadPolicy>? violated = null;
        foreach (LoadPolicy policy in Holding())
            if (policy.Code is { AllowsCode: false } code && !(code.AllowsTrustedCode && RequiresTrustedTypes))
                (violated ??= []).Add(policy);
        return violated;
    }

    /// <summary>Gets the policies that a text goes against which the page did not check; null for none.</summary>
    public List<LoadPolicy>? ViolatedByText()
    {
        List<LoadPolicy>? violated = null;
        foreach (LoadPolicy policy in Holding())
            if (policy.RequiresTrustedTypes)
                (violated ??= []).Add(policy);
        return violated;
    }

    /// <summary>Tells whether the page may make a policy of a name for its texts (Trusted Types §4.2.5).</summary>
    /// <param name="name">The name.</param>
    /// <param name="isTaken">Whether it has one of that name.</param>
    /// <param name="violated">Takes the policies that it goes against, those that only report too.</param>
    public PolicyNameRefusal RefusalOfName(string name, bool isTaken, List<LoadPolicy>? violated = null)
    {
        PolicyNameRefusal refusal = PolicyNameRefusal.None;
        foreach (LoadPolicy policy in Holding())
        {
            if (policy.TrustedNames is not { } names)
                continue;
            PolicyNameRefusal found =
                isTaken && !names.Contains("'allow-duplicates'", StringComparer.OrdinalIgnoreCase) ? PolicyNameRefusal.Taken
                : Array.Exists(names, word => word == "*" || word == name && !word.StartsWith('\'')) ? PolicyNameRefusal.None
                : PolicyNameRefusal.Disallowed;
            if (found == PolicyNameRefusal.None)
                continue;
            violated?.Add(policy);
            if (!policy.IsReport && refusal == PolicyNameRefusal.None)
                refusal = found;
        }
        return refusal == PolicyNameRefusal.None && isTaken && name == "default" ? PolicyNameRefusal.Taken : refusal;
    }

    /// <summary>Gets whether a policy limits what the page loads, runs or sends, or tells of it.</summary>
    public bool HasLimits { get; private set; }

    /// <summary>Gets whether one came with an answer, not with the markup.</summary>
    public bool HasHeaderPolicy { get; private set; }

    /// <summary>Gets whether there is no room for more, and nothing is let through.</summary>
    public bool IsFull { get; private set; }

    /// <summary>Gets how far the document is read, by the place among its scripts.</summary>
    public int Reached { get; private set; } = OfServer;

    /// <summary>Gets whether what the page asks for over http is asked for over https now.</summary>
    public bool Upgrades => HasLimits && RulesAt(Reached)?.Upgrades == true;

    /// <summary>Gets what holds at a place of the document: the policies before it. Null when none limits anything.</summary>
    public LoadRules? RulesAt(int order)
    {
        // Those of one place hold at each later one too, so that their number tells which they are.
        int count = 0;
        foreach ((int place, _) in _policies)
            if (place <= order)
                count++;
        if (count == 0 && !_isUpgraded)
            return null;
        if (!_rules.TryGetValue(count, out LoadRules? rules))
            _rules[count] = rules = new LoadRules(
                [.. _policies.Where(held => held.Order <= order).Select(static held => held.Policy)],
                self,
                _isUpgraded
            );
        return rules;
    }

    /// <summary>Takes the policies of an answer, and where its server wants to be told of what goes against them.</summary>
    /// <param name="headers">The answer's headers.</param>
    /// <param name="limitsLoads">Whether they limit what the page loads too: not where the page is our own around a file.</param>
    public void Add(IReadOnlyList<NetworkHeader> headers, bool limitsLoads = true)
    {
        foreach (string policy in ContentPolicies.ValuesOf(headers, Header))
        {
            HasHeaderPolicy = true;
            AddPolicy(policy, OfServer, limitsLoads: limitsLoads);
        }
        foreach (string policy in ContentPolicies.ValuesOf(headers, Header + "-Report-Only"))
        {
            HasHeaderPolicy = true;
            AddPolicy(policy, OfServer, isReport: true, limitsLoads: limitsLoads);
        }
        if (!_policies.Exists(static held => held.Policy.ReportTo is not null))
            return;
        foreach ((string name, string address) in ContentPolicies.EndpointsOf(headers).Take(MostEndpoints))
            if (
                WebAddress.Parse(address, self) is { } endpoint
                && LocalNetwork.IsTrustworthyWeb(endpoint)
                && LocalNetwork.IsTrustworthyWeb(self)
            )
                _endpoints[name] = endpoint;
    }

    /// <summary>Gets the policies that the pages around a frame go against by showing it, those that only report too.</summary>
    public IEnumerable<LoadPolicy> ViolatedByFraming(WebOrigin own, IReadOnlyList<WebOrigin> around) =>
        _policies
            .Select(static held => held.Policy)
            .Where(policy => policy.Framing is { } sources && !FramingRules.Allow(sources, own, around));

    /// <summary>Gets where the server is told of what goes against a policy, with whether that is a reporting endpoint.</summary>
    public (IReadOnlyList<WebAddress> Places, bool IsEndpoint) ReportsOf(LoadPolicy policy) =>
        policy.ReportTo is not { } name ? (policy.ReportUris, false)
        : _endpoints.TryGetValue(name, out WebAddress? endpoint) ? ([endpoint], true)
        : ([], true);

    /// <summary>Whether an element is a <c>meta</c> of the head that gives a policy.</summary>
    public static bool IsPolicy(HtmlElement element) => PoliciesOf(element) is not null;

    /// <summary>Takes the policies of a <c>meta</c> element that a script put into the head.</summary>
    public void Add(HtmlElement meta) => AddAhead(meta, Reached);

    /// <summary>Takes the policies of a <c>meta</c> element of the markup, which count from there on.</summary>
    /// <param name="meta">The element.</param>
    /// <param name="order">Its place among the document's scripts.</param>
    public void AddAhead(HtmlElement meta, int order)
    {
        foreach (string policy in PoliciesOf(meta)?.Split(',') ?? [])
            AddPolicy(policy, order, isOfMarkup: true);
    }

    /// <summary>The document is read up to a place.</summary>
    public void Reach(int order)
    {
        if (order <= Reached)
            return;
        Reached = order;
        _holding = null;
    }

    /// <summary>Makes the policies of a page whose markup this page gives.</summary>
    public CodePolicy Copy()
    {
        var copy = new CodePolicy(self)
        {
            _text = _text,
            _reporting = _reporting,
            _reportingText = _reportingText,
            IsFull = IsFull,
            HasLimits = HasLimits,
            HasHeaderPolicy = HasHeaderPolicy,
        };
        copy._policies.AddRange(_policies.Select(static held => (OfServer, held.Policy)));
        copy.InheritUpgrades(this);
        return copy;
    }

    /// <summary>A page in a frame has its requests made over https where the page around it has (Upgrade Insecure Requests §3.2).</summary>
    /// <param name="around">The policies of the page around it.</param>
    public void InheritUpgrades(CodePolicy? around)
    {
        if (around is null)
            return;
        bool isUpgraded = around._isUpgraded || around._policies.Exists(static held => held.Policy.Upgrades);
        if (!isUpgraded)
            return;
        _isUpgraded = HasLimits = true;
        _upgradedHosts.UnionWith(around._upgradedHosts);
        _rules.Clear();
    }

    /// <summary>
    /// Gets what gives the address to ask for in place of one that the page leads the window to: a server that has one of the pages
    /// with such a policy is led to over https (Upgrade Insecure Requests §4.1). Null for the same; any thread may use it.
    /// </summary>
    public Func<WebAddress, WebAddress>? UpgradedPlaces
    {
        get
        {
            if (!Upgrades)
                return null;
            HashSet<(string Host, int? Port)> hosts = [.. _upgradedHosts];
            return address =>
                hosts.Contains((address.Hostname ?? "", address.Port)) ? InsecureRequests.Upgraded(address) : address;
        }
    }

    private static string? PoliciesOf(HtmlElement element) =>
        element is { LocalName: "meta", IsSvg: false, ParentElement: { LocalName: "head", IsSvg: false } }
        && Header.Equals(element.GetAttributeValue("http-equiv"), StringComparison.OrdinalIgnoreCase)
            ? element.GetAttributeValue("content")
            : null;

    // Those that count for the script that runs.
    private LoadPolicy[] Holding() =>
        _holding ??= [.. _policies.Where(held => held.Order <= Reached).Select(static held => held.Policy)];

    private void AddPolicy(string policy, int order, bool isReport = false, bool isOfMarkup = false, bool limitsLoads = true)
    {
        if (isReport)
        {
            if (_reporting == MostReporting || policy.Length > MostText - _reportingText)
                return;
        }
        else if (IsFull)
            return;
        else
            IsFull = _policies.Count - _reporting == MostPolicies - 1 || policy.Length > MostText - _text;
        LoadPolicy? read =
            IsFull && !isReport
                ? LoadPolicy.Nothing(_policies.Count)
                : LoadPolicy.Read(policy, _policies.Count, self, isReport, isOfMarkup, limitsLoads);
        if (read is null)
            return;
        if (isReport)
        {
            _reporting++;
            _reportingText += policy.Length;
        }
        else
            _text += policy.Length;
        _policies.Add((order, read));
        _holding = null;
        _rules.Clear();
        HasLimits |= read.LimitsLoads || read.Upgrades;
        if (read.Upgrades)
            _upgradedHosts.Add((self.Hostname ?? "", self.Port));
    }
}
