using System.Runtime.CompilerServices;
using Darkraise.Css;
using Darkraise.Text.Html.Core;
using Darkraise.Web.Bindings;

namespace Darkraise.Web;

/// <summary>
/// Holds one page to its policies (CSP 3): what its elements load, run and style, each to the policies that stand before it in the
/// document, and tells of what they refuse. Used on the owner thread.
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
    private (HtmlElement Element, string Href, bool IsAllowed)? _base;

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

    /// <inheritdoc/>
    public bool IsActive => policy.HasLimits;

    private LoadRules? Now
    {
        get { return IsActive ? policy.RulesAt(ReachHere() ? policy.Reached : int.MaxValue) : null; }
    }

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
        RulesOfScript(script) is not { } rules
        || TermsOf(script) is var terms && rules.AllowsInline(InlineKind.Script, text, terms.Nonce, terms.IsByParser)
        || Refuse(InlineKind.Script, script);

    /// <summary>Whether the text of an event handler attribute runs.</summary>
    /// <param name="element">The element.</param>
    /// <param name="attribute">The attribute's name in lower case.</param>
    /// <param name="text">The text.</param>
    public bool AllowsHandler(HtmlElement element, string attribute, string text)
    {
        if (!IsActive)
            return true;
        bool isAllowed =
            _handlers.TryGetValue(element, out Dictionary<string, Decision>? known)
            && known.TryGetValue(attribute, out Decision? decided)
            && decided.Text == text
                ? decided.IsAllowed
                : IsHandlerAllowed(element, text);
        return isAllowed || Refuse(InlineKind.Handler, element);
    }

    /// <summary>A script gave an element an event handler attribute, which the policies of now decide on.</summary>
    public void TakeHandler(HtmlElement element, string attribute, string? text)
    {
        if (IsActive && text is not null)
            _handlers.GetOrCreateValue(element)[attribute] = new Decision(
                text,
                Now?.AllowsInline(InlineKind.Handler, text, "", isByParser: false) != false
            );
    }

    // It counts as it stands in the markup, whenever its event comes.
    private bool IsHandlerAllowed(HtmlElement element, string text) =>
        (PlaceOf(element) is { } order ? policy.RulesAt(order) : RulesOf(element))?.AllowsInline(
            InlineKind.Handler,
            text,
            "",
            isByParser: false
        ) != false;

    private void KeepHandlers(HtmlElement element)
    {
        foreach (HtmlAttribute attribute in element.Attributes)
            if (attribute.Name.StartsWith("on", StringComparison.OrdinalIgnoreCase))
                _handlers
                    .GetOrCreateValue(element)
                    .TryAdd(
                        attribute.Name.ToLowerInvariant(),
                        new Decision(attribute.Value, IsHandlerAllowed(element, attribute.Value))
                    );
    }

    /// <summary>Whether the code of a <c>javascript:</c> address runs.</summary>
    /// <param name="address">The address as the URL standard writes it; null for one that it does not know, which does not run.</param>
    /// <param name="link">The link that names it, or null.</param>
    public bool AllowsAddress(string? address, HtmlElement? link) =>
        Now is not { } rules
        // CSP 3 §4.2.4: its hash is that of the whole address.
        || address is not null && rules.AllowsInline(InlineKind.Address, address, "", isByParser: false)
        || Refuse(InlineKind.Address, link);

    /// <summary>Whether a base element moves the base.</summary>
    public bool AllowsBase(HtmlElement element, string href, WebAddress address)
    {
        if (!IsActive)
            return true;
        if (_base is { } known && ReferenceEquals(known.Element, element) && known.Href == href)
            return known.IsAllowed;
        bool isAllowed = RulesOf(element)?.GateOf(PolicyDirective.Base).RefusalOf(address) is null;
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
        bool isAllowed =
            RulesOf(element)?.AllowsInline(kind, text, isAttribute ? "" : NonceOf(element), isByParser: false) != false;
        if (!isAllowed)
            Refuse(kind, element);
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
            KeepStyle(around, "style", _attributes, InlineKind.StyleAttribute);
            KeepHandlers(around);
        }
        policy.AddAhead(meta, order);
        // What was asked for before the base came does not see it.
        _base = null;
    }

    /// <summary>A script puts a policy into a document, whose elements stay as they are.</summary>
    public void Take(HtmlElement meta, HtmlDocument document)
    {
        if (!CodePolicy.IsPolicy(meta))
            return;
        ReachHere();
        if (!policy.IsFull)
            KeepAll(document);
        policy.Add(meta);
    }

    private void KeepAll(HtmlDocument document)
    {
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
                continue;
            }
            isBehind |= PlaceOf(element) is { } order && order >= policy.Reached;
            KeepStyle(element, "style", _attributes, InlineKind.StyleAttribute);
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
    }

    /// <summary>Tells of something refused, once.</summary>
    public void Tell(PageIssueKind kind, string message, HtmlElement? element = null)
    {
        // The report says itself when it has no room for more.
        if (_told.Count <= MostTold && _told.Add(message))
            Report?.Invoke(kind, message, element);
    }

    private void KeepStyle(
        HtmlElement element,
        string attribute,
        ConditionalWeakTable<HtmlElement, Decision> decided,
        InlineKind kind
    )
    {
        if (element.GetAttributeValue(attribute) is { Length: > 0 } text && !decided.TryGetValue(element, out _))
            Keep(element, text, decided, kind);
    }

    private void Keep(HtmlElement element, string text, ConditionalWeakTable<HtmlElement, Decision> decided, InlineKind kind)
    {
        string nonce = kind == InlineKind.Style ? NonceOf(element) : "";
        bool isAllowed = policy.RulesAt(policy.Reached)?.AllowsInline(kind, text, nonce, isByParser: false) != false;
        if (!isAllowed)
            Refuse(kind, element);
        decided.Add(element, new Decision(text, isAllowed));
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
        string nonce = NonceSetOf(element) ?? element.GetAttributeValue("nonce") ?? "";
        // CSP 3 §6.7.3.1: markup that was left open before the script may have taken the script's nonce for its own element.
        return nonce.Length > 0 && element.LocalName == "script" && element.Attributes.Any(HoldsMarkup) ? "" : nonce;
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
