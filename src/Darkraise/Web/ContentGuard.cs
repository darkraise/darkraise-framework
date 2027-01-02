using System.Runtime.CompilerServices;
using Darkraise.Css;
using Darkraise.Text.Html.Core;
using Darkraise.Web.Bindings;

namespace Darkraise.Web;

/// <summary>Something that goes against a policy (CSP 3 §2.4).</summary>
/// <param name="Policy">The policy.</param>
/// <param name="Directive">The name of its directive that counts.</param>
/// <param name="Blocked">The whole address that was asked for, or a word for anything else.</param>
/// <param name="Element">The element that it is about, or null.</param>
/// <param name="Sample">The start of the text, or "".</param>
internal sealed record PolicyViolation(LoadPolicy Policy, string Directive, string Blocked, HtmlElement? Element, string Sample);

/// <summary>A request that its page's policies were asked about.</summary>
/// <param name="Address">The address to ask for.</param>
/// <param name="Refusal">Why it is not asked for, or null.</param>
/// <param name="MayRedirectTo">What a network asks before it follows a redirect; null where it may follow any.</param>
/// <param name="Upgraded">What gives the address to ask for in place of one that a redirect leads to; null for the same.</param>
internal sealed record HeldLoad(
    WebAddress Address,
    string? Refusal,
    Func<string, bool>? MayRedirectTo,
    Func<WebAddress, WebAddress>? Upgraded
);

/// <summary>
/// Holds one page to its policies (CSP 3): what its elements load, run and style, each to the policies that stand before it in the
/// document, and tells of what goes against them, those that only report too. Used on the owner thread.
/// </summary>
internal sealed class ContentGuard(CodePolicy policy) : IStyleRules
{
    private const int MostTold = 256;

    private readonly HashSet<string> _told = new(StringComparer.Ordinal);

    // What was decided when an element was given its text or address. A later policy changes nothing of it.
    private readonly ConditionalWeakTable<HtmlElement, Decision> _styles = [];
    private readonly ConditionalWeakTable<HtmlElement, Decision> _attributes = [];
    private readonly ConditionalWeakTable<HtmlElement, LinkDecision> _links = [];
    private readonly ConditionalWeakTable<HtmlElement, Dictionary<string, Decision>> _handlers = [];
    private readonly ConditionalWeakTable<HtmlElement, object> _written = [];
    private readonly ConditionalWeakTable<HtmlElement, string> _nonces = [];
    private (HtmlElement Element, string Href, bool IsAllowed)? _base;

    // A page can go against its policies without end, and is told of so much.
    private const int MostViolations = 4096;
    private const int MostViolationText = 4 * 1024 * 1024;
    private const int SampleLength = 40;

    // Of those that pages in frames cause by going where they want, which leave the page's own room alone.
    private const int MostOfFrames = 64;

    // The text by its length and hash: it may be long, and a script can give an element one after the other.
    private readonly ConditionalWeakTable<HtmlElement, HashSet<(string What, int Length, int Hash, int Policy)>> _violatedBy = [];
    private int _violations;
    private int _violationsOfFrames;
    private int _violationText;

    private sealed record Decision(string Text, bool IsAllowed);

    private sealed record LinkDecision(string Href, PolicyDirective Directive, LoadGate Gate);

    /// <summary>Gets or sets what gives an element's place among those of the markup whose order counts; null for any other.</summary>
    public Func<HtmlElement, int?> PlaceOf { get; set; } = static _ => null;

    /// <summary>Gets or sets what tells the policies how far the document is read; false where no script sees the difference.</summary>
    public Func<bool> ReachHere { get; set; } = static () => false;

    /// <summary>Gets or sets what gives the nonce that a script gave an element; null where none did.</summary>
    public Func<HtmlElement, string?> NonceSetOf { get; set; } = static _ => null;

    /// <summary>Gets or sets what takes the sentences for the report.</summary>
    public Action<PageIssueKind, string, HtmlElement?>? Report { get; set; }

    /// <summary>Gets or sets what takes each thing that goes against a policy.</summary>
    public Action<PolicyViolation>? Violated { get; set; }

    /// <summary>Gets or sets what runs something on the owner thread, from any.</summary>
    public Action<Action> Post { get; set; } = static _ => { };

    /// <inheritdoc/>
    public bool IsActive => policy.HasLimits;

    /// <summary>Gets whether the nonces of the page's elements are kept from its style sheets (HTML §2.5.6).</summary>
    public bool HidesNonces => policy.HasHeaderPolicy;

    /// <summary>Gets what gives the address to ask for in place of one that the page leads the window to; null for the same.</summary>
    public Func<WebAddress, WebAddress>? UpgradedPlaces => IsActive ? policy.UpgradedPlacesAt(Here) : null;

    /// <summary>Gets the address that is asked for in place of one that the page names.</summary>
    public WebAddress Upgraded(WebAddress address) =>
        IsActive && Now?.Upgrades == true ? InsecureRequests.Upgraded(address) : address;

    private int Here => ReachHere() ? policy.Reached : int.MaxValue;

    private LoadRules? Now => IsActive ? policy.RulesAt(Here) : null;

    /// <summary>Gets what a file that no element names is held to.</summary>
    public LoadGate GateOf(PolicyDirective directive) =>
        IsActive && policy.RulesAt(int.MaxValue) is { } rules ? rules.GateOf(directive) : LoadGate.Open;

    /// <summary>Gets what a file that an element names is held to.</summary>
    public LoadGate GateOf(PolicyDirective directive, HtmlElement element) =>
        RulesOf(element)?.GateOf(directive) ?? LoadGate.Open;

    /// <summary>Gets what an address is held to that a script asks for now.</summary>
    public LoadGate GateNow(PolicyDirective directive) => Now?.GateOf(directive) ?? LoadGate.Open;

    /// <summary>Gets what a file is held to that is named at a place of the document.</summary>
    public LoadGate GateAt(PolicyDirective directive, int order) =>
        IsActive && policy.RulesAt(Math.Max(order, policy.Reached)) is { } rules ? rules.GateOf(directive) : LoadGate.Open;

    /// <summary>Gets what the file of a script element is held to.</summary>
    public LoadGate ScriptGateOf(HtmlElement script) =>
        RulesOfScript(script)?.GateOf(PolicyDirective.ScriptElement, TermsOf(script)) ?? LoadGate.Open;

    /// <summary>Gets what a module is held to that another script names.</summary>
    public LoadGate ModuleGateOf(LoadTerms terms) => Now?.GateOf(PolicyDirective.ScriptElement, terms) ?? LoadGate.Open;

    /// <summary>Gets what the file of a link is held to, the same each time until the link names another.</summary>
    public LoadGate LinkGateOf(HtmlElement link, string href, PolicyDirective directive)
    {
        if (!IsActive)
            return LoadGate.Open;
        if (_links.TryGetValue(link, out LinkDecision? known) && known.Href == href && known.Directive == directive)
            return known.Gate;
        LoadGate gate = RulesOf(link)?.GateOf(directive, TermsOf(link) with { IsByParser = false }) ?? LoadGate.Open;
        _links.AddOrUpdate(link, new LinkDecision(href, directive, gate));
        return gate;
    }

    /// <summary>Holds a request of the page to a gate, and its redirects, and tells of what goes against a policy.</summary>
    /// <param name="gate">What it is held to.</param>
    /// <param name="address">The address as the page named it.</param>
    /// <param name="shown">What the page is told of it, where a page in a frame of it goes there by itself.</param>
    public HeldLoad Hold(LoadGate? gate, WebAddress address, string? shown = null)
    {
        if (gate is null || ReferenceEquals(gate, LoadGate.Open))
            return new HeldLoad(address, null, null, null);
        string blocked = shown ?? address.ToString();
        bool isOfFrame = shown is not null;
        string? refusal = TellRefusal(gate, address, null, blocked, isOfFrame: isOfFrame);
        string directive = gate.DirectiveName;
        var way = new HeldWay(gate, policy => Post(() => Violate(policy, directive, blocked, isOfFrame: isOfFrame)));
        return new HeldLoad(gate.Upgraded(address), refusal, way.MayGoTo, gate.Upgrades ? gate.Upgraded : null);
    }

    /// <summary>Gets why a file is not asked for, or null, and tells of what goes against a policy.</summary>
    /// <param name="gate">What it is held to.</param>
    /// <param name="file">The file.</param>
    /// <param name="asked">The address that the network asks for, where it changes it; null for the same.</param>
    /// <param name="since">The number of policies that the file was held to before, which count no more.</param>
    public string? TellRefusal(LoadGate gate, WebReference file, WebAddress? asked = null, int since = 0)
    {
        if (ReferenceEquals(gate, LoadGate.Open))
            return null;
        WebAddress? address = LoadGate.AddressOf(file);
        WebAddress? named = file.Named is { } name ? WebAddress.Parse(name, null) : null;
        return address is null
            ? null
            : TellRefusal(gate, named ?? address, asked ?? address, (named ?? address).ToString(), since);
    }

    private string? TellRefusal(
        LoadGate gate,
        WebAddress address,
        WebAddress? asked,
        string blocked,
        int since = 0,
        bool isOfFrame = false
    )
    {
        bool isRefused = false;
        foreach (LoadPolicy violated in gate.ViolatedBy(address, asked) ?? [])
        {
            if (violated.Id < since)
                continue;
            isRefused |= !violated.IsReport;
            Violate(violated, gate.DirectiveName, blocked, isOfFrame: isOfFrame);
        }
        return isRefused ? gate.Refusal : null;
    }

    /// <summary>Gets what tells of the policies that a redirect of a file goes against; any thread may use it.</summary>
    public Action<LoadPolicy> TellerOf(LoadGate gate, WebReference file)
    {
        string blocked = file.Named ?? file.Location;
        string directive = gate.DirectiveName;
        return policy => Post(() => Violate(policy, directive, blocked));
    }

    /// <summary>A text goes against policies by becoming code (CSP 3 §4.4.1).</summary>
    public void ViolateCode(List<LoadPolicy> violated, string text)
    {
        foreach (LoadPolicy policy in violated)
            Violate(policy, "script-src", "eval", null, policy.Code!.TellsSamples ? SampleOf(text) : "");
    }

    /// <summary>A text goes against policies that want the page to check it, or the name of a policy for texts does.</summary>
    /// <param name="violated">The policies.</param>
    /// <param name="sink">Where the text was to go; null for a name.</param>
    /// <param name="text">The text or the name.</param>
    public void ViolateText(List<LoadPolicy> violated, string? sink, string text)
    {
        string sample = SampleOf(text);
        foreach (LoadPolicy policy in violated)
            if (sink is null)
                Violate(policy, "trusted-types", "trusted-types-policy", null, sample);
            else
                Violate(policy, "require-trusted-types-for", "trusted-types-sink", null, $"{sink}|{sample}");
    }

    private static string SampleOf(string text) => text.Length <= SampleLength ? text : text[..SampleLength];

    private void Violate(
        LoadPolicy violated,
        string directive,
        string blocked,
        HtmlElement? element = null,
        string sample = "",
        bool isOfFrame = false
    )
    {
        if (Violated is not { } tell)
            return;
        if (isOfFrame)
        {
            if (_violationsOfFrames == MostOfFrames)
                return;
            _violationsOfFrames++;
        }
        else
        {
            if (_violations == MostViolations || _violationText > MostViolationText)
                return;
            _violations++;
            _violationText += blocked.Length + sample.Length;
        }
        tell(new PolicyViolation(violated, directive, blocked, element, sample));
    }

    // Decides on a text of the markup. Where it is looked at again each policy that it goes against is told once.
    private bool Decide(LoadRules? rules, InlineKind kind, string text, HtmlElement? element, string what, bool isAgain = true)
    {
        bool isOfParser = kind == InlineKind.Script && TermsOf(element!).IsByParser;
        string nonce = element is not null && kind is InlineKind.Script or InlineKind.Style ? NonceOf(element) : "";
        if (rules?.ViolatedBy(kind, text, nonce, isOfParser) is not { } violated)
            return true;
        PolicyDirective directive = LoadRules.DirectiveOf(kind);
        bool isAllowed = true;
        int hash = isAgain ? text.GetHashCode(StringComparison.Ordinal) : 0;
        foreach (LoadPolicy policy in violated)
        {
            isAllowed &= policy.IsReport;
            if (
                !isAgain
                || _violations < MostViolations
                    && _violatedBy.GetOrCreateValue(element!).Add((what, text.Length, hash, policy.Id))
            )
                Violate(
                    policy,
                    LoadPolicy.NameOf(directive),
                    "inline",
                    // What a link runs is of no element (CSP 3 §4.2.4).
                    kind == InlineKind.Address
                        ? null
                        : element,
                    policy[directive]!.TellsSamples ? SampleOf(text) : ""
                );
        }
        return isAllowed || Refuse(kind, element);
    }

    /// <summary>
    /// Decides on the handlers and the style of an element as it comes into the page, which are told of though nobody asks for them.
    /// </summary>
    public void Look(HtmlElement element)
    {
        if (!IsActive || element.AttributeCount == 0)
            return;
        KeepHandlers(element);
        if (element.GetAttributeValue("style") is { Length: > 0 } text)
            Allows(element, text, isAttribute: true);
    }

    /// <summary>
    /// Takes the nonce of an element of the markup out of its attribute, where style sheets could read it (HTML §2.5.6).
    /// </summary>
    public void HideNonce(HtmlElement element)
    {
        if (!HidesNonces || element.GetAttributeValue("nonce") is not { Length: > 0 } nonce)
            return;
        element.SetAttribute("nonce", "");
        _nonces.AddOrUpdate(element, nonce);
    }

    /// <summary>Gets the nonce that was taken out of an element's attribute, or null.</summary>
    public string? HiddenNonceOf(HtmlElement element) => _nonces.TryGetValue(element, out string? nonce) ? nonce : null;

    /// <summary>A script gave an element's attribute another nonce, which counts from now on.</summary>
    public void ForgetNonce(HtmlElement element) => _nonces.Remove(element);

    /// <summary>A script's markup that was written into the document is of the parser.</summary>
    public void Written(HtmlElement script) => _written.AddOrUpdate(script, script);

    /// <summary>Gets what an element says for the file it names.</summary>
    public LoadTerms TermsOf(HtmlElement element) =>
        !IsActive
            ? default
            : new LoadTerms(
                NonceOf(element),
                element.GetAttributeValue("integrity"),
                PlaceOf(element) is not null || _written.TryGetValue(element, out _)
            );

    /// <summary>Whether the text of a script element runs; what does not is told.</summary>
    public bool AllowsScript(HtmlElement script, string text) =>
        Decide(RulesOfScript(script), InlineKind.Script, text, script, "");

    /// <summary>Whether the text of an event handler attribute runs.</summary>
    /// <param name="element">The element.</param>
    /// <param name="attribute">The attribute's name in lower case.</param>
    /// <param name="text">The text.</param>
    public bool AllowsHandler(HtmlElement element, string attribute, string text)
    {
        if (!IsActive)
            return true;
        return
            _handlers.TryGetValue(element, out Dictionary<string, Decision>? known)
            && known.TryGetValue(attribute, out Decision? decided)
            && decided.Text == text
            ? decided.IsAllowed
            : IsHandlerAllowed(element, attribute, text);
    }

    /// <summary>A script gave an element an event handler attribute, which the policies of now decide on.</summary>
    public void TakeHandler(HtmlElement element, string attribute, string? text)
    {
        if (IsActive && text is not null)
            _handlers.GetOrCreateValue(element)[attribute] = new Decision(
                text,
                Decide(Now, InlineKind.Handler, text, element, attribute, isAgain: false)
            );
    }

    // It counts as it stands in the markup, whenever its event comes.
    private bool IsHandlerAllowed(HtmlElement element, string attribute, string text) =>
        Decide(
            PlaceOf(element) is { } order ? policy.RulesAt(order) : RulesOf(element),
            InlineKind.Handler,
            text,
            element,
            attribute
        );

    private void KeepHandlers(HtmlElement element)
    {
        foreach (HtmlAttribute attribute in element.Attributes)
        {
            if (!attribute.Name.StartsWith("on", StringComparison.OrdinalIgnoreCase))
                continue;
            string name = attribute.Name.ToLowerInvariant();
            if (!DomBindings.IsHandler(name))
                continue;
            Dictionary<string, Decision> known = _handlers.GetOrCreateValue(element);
            if (!known.ContainsKey(name))
                known[name] = new Decision(attribute.Value, IsHandlerAllowed(element, name, attribute.Value));
        }
    }

    /// <summary>Whether the code of a <c>javascript:</c> address runs.</summary>
    /// <param name="address">The address as the URL standard writes it; null for one that it does not know, which does not run.</param>
    /// <param name="link">The link that names it, or null.</param>
    public bool AllowsAddress(string? address, HtmlElement? link) =>
        // CSP 3 §4.2.4: its hash is that of the whole address.
        Now is not { } rules
        || Decide(rules, InlineKind.Address, address ?? "", link, "", isAgain: false)
            && (address is not null || Refuse(InlineKind.Address, link));

    /// <summary>Whether a base element moves the base.</summary>
    public bool AllowsBase(HtmlElement element, string href, WebAddress address)
    {
        if (!IsActive)
            return true;
        if (_base is { } known && ReferenceEquals(known.Element, element) && known.Href == href)
            return known.IsAllowed;
        bool isAllowed = true;
        foreach (LoadPolicy violated in RulesOf(element)?.GateOf(PolicyDirective.Base).ViolatedBy(address) ?? [])
        {
            isAllowed &= violated.IsReport;
            Violate(violated, LoadPolicy.NameOf(PolicyDirective.Base), "inline");
        }
        if (!isAllowed)
            Tell(
                PageIssueKind.Html,
                $"The base {WebReference.Shown(href)} does not count: {LoadGate.Reason(PolicyDirective.Base)}",
                element
            );
        _base = (element, href, isAllowed);
        return isAllowed;
    }

    /// <inheritdoc/>
    public bool Allows(HtmlElement element, string text, bool isAttribute)
    {
        if (!IsActive)
            return true;
        ConditionalWeakTable<HtmlElement, Decision> decided = isAttribute ? _attributes : _styles;
        if (decided.TryGetValue(element, out Decision? known) && known.Text == text)
            return known.IsAllowed;
        InlineKind kind = isAttribute ? InlineKind.StyleAttribute : InlineKind.Style;
        bool isAllowed = Decide(RulesOf(element), kind, text, element, isAttribute ? "style" : "");
        decided.AddOrUpdate(element, new Decision(text, isAllowed));
        return isAllowed;
    }

    /// <summary>A script wrote an element's style through the object model, which no policy limits.</summary>
    public void TakeOwnStyle(HtmlElement element, string text)
    {
        if (IsActive)
            _attributes.AddOrUpdate(element, new Decision(text, true));
    }

    /// <summary>The page around a file is the engine's own, and its styles are of no policy.</summary>
    public void TakeOwnStyles(HtmlDocument document)
    {
        foreach (HtmlElement element in document.DescendantElements())
            if (element.GetAttributeValue("style") is { } text)
                TakeOwnStyle(element, text);
    }

    /// <summary>A copy of an element has the style that the element has.</summary>
    public void CopyStyles(HtmlNode from, HtmlNode to)
    {
        if (!IsActive)
            return;
        foreach (
            (HtmlNode old, HtmlNode made) in from.DescendantElements().Prepend(from).Zip(to.DescendantElements().Prepend(to))
        )
            if (
                old is HtmlElement element
                && element.GetAttributeValue("style") is { Length: > 0 } text
                && _attributes.TryGetValue(element, out Decision? known)
                && known.Text == text
            )
                _attributes.AddOrUpdate((HtmlElement)made, known);
    }

    /// <summary>The parser met a policy: what stands before it is as it was.</summary>
    public void Meet(HtmlElement meta, int order)
    {
        if (!CodePolicy.IsPolicy(meta))
            return;
        for (HtmlElement? around = meta.ParentElement; around is not null; around = around.ParentElement)
        {
            KeepStyle(around);
            KeepHandlers(around);
        }
        policy.AddAhead(meta, order);
        // What was asked for before the base came does not see it.
        _base = null;
    }

    /// <summary>A script puts a policy into a document, whose elements stay as they are.</summary>
    /// <returns>The elements that stand behind the script, which are held to it, and the number of policies before it.</returns>
    public (IReadOnlyList<HtmlElement> Behind, int Since) Take(HtmlElement meta, HtmlDocument document)
    {
        int since = policy.Count;
        if (!CodePolicy.IsPolicy(meta))
            return ([], since);
        ReachHere();
        List<HtmlElement> behind = policy.IsFull ? [] : KeepAll(document);
        policy.Add(meta);
        foreach (HtmlElement element in behind)
            Look(element);
        return (behind, since);
    }

    private List<HtmlElement> KeepAll(HtmlDocument document)
    {
        List<HtmlElement> behind = [];
        LoadRules? before = policy.RulesAt(policy.Reached);
        bool isBehind = false;
        foreach (HtmlElement element in FlatTree.ComposedDescendants(document).OfType<HtmlElement>())
        {
            // What stands behind the script that runs was parsed ahead of its time, and is held to the new policy.
            if (isBehind && element.SourcePosition.IsKnown)
            {
                _attributes.Remove(element);
                _styles.Remove(element);
                _links.Remove(element);
                _handlers.Remove(element);
                behind.Add(element);
                continue;
            }
            isBehind |= PlaceOf(element) is { } order && order >= policy.Reached;
            KeepStyle(element);
            KeepHandlers(element);
            if (element.LocalName == "style" && !_styles.TryGetValue(element, out _))
                Keep(element, string.Concat(StyleEngine.ChildTexts(element)), _styles, InlineKind.Style);
            else if (
                element.LocalName == "link"
                && element.GetAttributeValue("href") is { } href
                && !_links.TryGetValue(element, out _)
            )
                _links.Add(
                    element,
                    new LinkDecision(
                        href,
                        PolicyDirective.StyleElement,
                        before?.GateOf(PolicyDirective.StyleElement, TermsOf(element)) ?? LoadGate.Open
                    )
                );
        }
        return behind;
    }

    /// <summary>Tells of something refused, once.</summary>
    public void Tell(PageIssueKind kind, string message, HtmlElement? element = null)
    {
        // The report says itself when it has no room for more.
        if (_told.Count <= MostTold && _told.Add(message))
            Report?.Invoke(kind, message, element);
    }

    private void KeepStyle(HtmlElement element)
    {
        if (element.GetAttributeValue("style") is { Length: > 0 } text && !_attributes.TryGetValue(element, out _))
            Keep(element, text, _attributes, InlineKind.StyleAttribute);
    }

    private void Keep(HtmlElement element, string text, ConditionalWeakTable<HtmlElement, Decision> decided, InlineKind kind)
    {
        string what = kind == InlineKind.StyleAttribute ? "style" : "";
        decided.Add(element, new Decision(text, Decide(policy.RulesAt(policy.Reached), kind, text, element, what)));
    }

    // An element of the markup is held to the policies before it, and to those that hold when a script changes it later.
    private LoadRules? RulesOf(HtmlElement element)
    {
        if (!IsActive)
            return null;
        if (PlaceOf(element) is { } order)
            return policy.RulesAt(Math.Max(order, policy.Reached));
        // The place of each such element of the markup is known. Any other stands behind the head, where policies are.
        return
            element.LocalName is "link" or "style" or "script" or "img" or "iframe" or "base" || !element.SourcePosition.IsKnown
            ? Now
            : policy.RulesAt(int.MaxValue);
    }

    // A script runs in its turn, however far the document is read.
    private LoadRules? RulesOfScript(HtmlElement script) =>
        !IsActive ? null
        : PlaceOf(script) is { } order ? policy.RulesAt(order)
        : Now;

    private string NonceOf(HtmlElement element)
    {
        string nonce = NonceSetOf(element) ?? HiddenNonceOf(element) ?? element.GetAttributeValue("nonce") ?? "";
        // CSP 3 §6.7.3.1: markup that was left open before the script may have taken the script's nonce for its own element.
        return
            nonce.Length > 0
            && (element.HasDuplicateAttribute || element.LocalName == "script" && element.Attributes.Any(HoldsMarkup))
            ? ""
            : nonce;
    }

    private static bool HoldsMarkup(HtmlAttribute attribute) => HoldsMarkup(attribute.Name) || HoldsMarkup(attribute.Value);

    private static bool HoldsMarkup(string text) =>
        text.Contains('<')
        && (
            text.Contains("<script", StringComparison.OrdinalIgnoreCase)
            || text.Contains("<style", StringComparison.OrdinalIgnoreCase)
            || text.Contains("<link", StringComparison.OrdinalIgnoreCase)
        );

    private bool Refuse(InlineKind kind, HtmlElement? element)
    {
        string what = kind switch
        {
            InlineKind.Script => "A script in the markup was not run",
            InlineKind.Handler => "An event handler attribute was not run",
            InlineKind.Address => "A javascript: address was not run",
            InlineKind.Style => "A style element does not count",
            _ => "A style attribute does not count",
        };
        bool isStyle = kind is InlineKind.Style or InlineKind.StyleAttribute;
        Tell(
            isStyle ? PageIssueKind.Css : PageIssueKind.Script,
            $"{what}: {LoadGate.Reason(LoadRules.DirectiveOf(kind))}",
            element
        );
        return false;
    }
}
