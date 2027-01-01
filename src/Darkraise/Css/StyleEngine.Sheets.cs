using Darkraise.Css.Cascade;
using Darkraise.Css.Selectors;
using Darkraise.Css.Values;
using Darkraise.Text.Html.Core;

namespace Darkraise.Css;

// What a sheet that came, went or changed makes be styled again: the rules of its tree are built anew and compared with those that
// stood, and the elements that a rule in only one of the two matches are styled. What a document's own changes were noted for is
// found by the rules that stood, before they go.
public sealed partial class StyleEngine
{
    // Past so many attributes that generated content has shown all is styled again, which forgets those no sheet names any more.
    private const int MaxShownAttributes = 1024;

    // The trees whose sheets are others than those their rules were made of.
    private readonly HashSet<HtmlShadowRoot> _staleTrees = new(ReferenceEqualityComparer.Instance);

    // What the last differences between the rules of trees were, for the trees that share them.
    private readonly Dictionary<(CascadeRuleSet Before, CascadeRuleSet After), RuleChanges?> _treeChanges = [];

    private void FollowSheets()
    {
        _allDirty |= _shownAttributes.Count > MaxShownAttributes;
        bool wasAllDirty = _allDirty;
        if (wasAllDirty)
            ForgetStyleIssues();
        SettleChanges();
        if (_sheetsDirty)
        {
            RebuildRules();
            _sheetsDirty = false;
        }
        RebuildTrees();
        if (!_allDirty)
            return;
        // The layout this asks for reads those of the new rules.
        _shownAttributes.Clear();
        if (!wasAllDirty)
            ForgetStyleIssues();
        _pending = StyleImpact.Layout;
    }

    // Each element tells again what its style has to report.
    private void ForgetStyleIssues()
    {
        _styleIssues.Clear();
        ClearAttributeBlocks();
        _countedStyles.Clear();
    }

    // Finds what the noted changes reach by the rules they were noted for.
    private void SettleChanges()
    {
        if (IsAllDirty || !HasChanges)
            return;
        Context.Siblings!.Clear();
        Context.HasAnswers = null;
        FindChanged();
        Context.HasAnswers = _hasAnswers;
        _searched.Clear();
        _searchedNear.Clear();
        _restated.Clear();
        _regrouped.Clear();
        _asked.Clear();
        _askedAt.Clear();
    }

    // Marks what the difference between two sets of rules reaches. A meter that ends it leaves all to be styled again.
    private void FollowRules(CascadeRuleSet? before, CascadeRuleSet after, HtmlShadowRoot? tree)
    {
        if (_allDirty || before is null || ReferenceEquals(before, after))
        {
            _allDirty |= before is null && tree is null;
            return;
        }
        _allDirty = true;
        RuleChanges? changes;
        if (tree is null)
            changes = RuleChanges.Between(before, after, Context.Meter);
        else if (!_treeChanges.TryGetValue((before, after), out changes))
            _treeChanges[(before, after)] = changes = RuleChanges.Between(before, after, Context.Meter);
        if (changes is null && tree is null)
            return;
        HtmlElement? host = tree?.Host;
        // An animation of a tree may be that of any element in it, or of what its slots show.
        if (changes is null || tree is not null && changes.Keyframes.Count > 0)
            _forced.Add(host!);
        else
        {
            MarkChanged(changes, tree, host);
        }
        // Last, since the rules that went were asked just now.
        if (!before.Features.HasNoListBut(after.Features))
            _hasAnswers.Forget(
                host,
                list => after.Features.HasList(list) || host is null && _userAgentRules?.Features.HasList(list) == true,
                Context.Meter
            );
        _allDirty = false;
    }

    private void MarkChanged(RuleChanges changes, HtmlShadowRoot? tree, HtmlElement? host)
    {
        MarkMatching(changes.Rules, tree, host);
        if (changes.Keyframes.Count > 0)
            MarkAnimated(changes.Keyframes);
    }

    // The elements that one of the rules matches as the document is now, whatever pseudo-element or container it is for.
    private void MarkMatching(IReadOnlyList<CascadeRule> rules, HtmlShadowRoot? tree, HtmlElement? host)
    {
        if (rules.Count == 0)
            return;
        var index = new RuleIndex(CascadeRuleSet.NamesOf(_document.IsQuirksMode));
        var own = new List<CascadeRule>();
        var slotted = new List<CascadeRule>();
        var parts = new List<CascadeRule>();
        foreach (CascadeRule rule in rules)
            switch (rule.Selector.Reach)
            {
                case Combinator.Slotted:
                    slotted.Add(rule);
                    break;
                case Combinator.Part:
                    parts.Add(rule);
                    break;
                default:
                    index.Add(rule);
                    own.Add(rule);
                    break;
            }
        HtmlNode root = tree ?? (HtmlNode)_document;
        var candidates = new List<CascadeRule>();
        Context.Siblings!.Clear();
        Context.ShadowHost = host;
        try
        {
            if (own.Count > 0)
                foreach (HtmlElement element in root.DescendantElements())
                {
                    candidates.Clear();
                    index.Collect(element, candidates);
                    MarkIfMatching(element, candidates);
                }
            if (host is null)
                slotted.Clear();
            else
                MarkIfMatching(host, own);
            if (slotted.Count > 0)
                foreach (HtmlElement shown in SlottedIn(host!))
                    MarkIfMatching(shown, slotted);
            if (parts.Count > 0)
                foreach (HtmlNode node in FlatTree.ComposedDescendants(root))
                {
                    Context.Meter?.Step(1);
                    if (node is HtmlElement element && element.HasAttribute("part"))
                        MarkIfMatching(element, parts);
                }
        }
        finally
        {
            Context.ShadowHost = null;
        }
    }

    // One that is styled again anyway is asked then, which keeps the answers of :has() that its rules need.
    private void MarkIfMatching(HtmlElement element, List<CascadeRule> rules)
    {
        Context.Meter?.Step(1);
        if (rules.Count == 0 || _dirty.Contains(element) || _forced.Contains(element))
            return;
        SelectorMatcher.Enter();
        try
        {
            foreach (CascadeRule rule in rules)
                if (SelectorMatcher.Matches(rule.Selector, element, Context))
                {
                    _dirty.Add(element);
                    return;
                }
        }
        finally
        {
            SelectorMatcher.Exit();
        }
    }

    // What the slots in a host's tree can show: its children, and what they show where they are slots themselves.
    private IEnumerable<HtmlElement> SlottedIn(HtmlElement host)
    {
        var open = new Stack<HtmlNode>(host.ChildNodes);
        while (open.TryPop(out HtmlNode? node))
        {
            Context.Meter?.Step(1);
            if (node is not HtmlElement element)
                continue;
            yield return element;
            if (HtmlShadowRoot.IsSlot(element) && TreeOf(element) is { } around)
                foreach (HtmlNode shown in around.AssignedTo(element))
                    open.Push(shown);
        }
    }

    // The elements an animation of one of the names is for, theirs or that of a pseudo-element: one that nothing was made of yet
    // is told by the rules that may animate it.
    private void MarkAnimated(IReadOnlySet<string> names)
    {
        bool Names(ComputedStyle style)
        {
            foreach (CssValue name in Items(style.Get(AnimationName)))
            {
                Context.Meter?.Step(1);
                if (name is CssCustomIdent { Name: var one } && names.Contains(one))
                    return true;
            }
            return false;
        }
        foreach ((HtmlElement element, ElementStyle style) in _styles)
        {
            Context.Meter?.Step(1);
            if (Names(style.Style) || style.Pseudo?.Values.Any(Names) == true)
                _dirty.Add(element);
        }
        MarkMatching(_rules!.OfAnimatedPseudos(Context.Meter), null, null);
        foreach ((HtmlShadowRoot tree, ShadowScope scope) in _scopes)
        {
            Context.Meter?.Step(1);
            if (scope.Rules.OfAnimatedPseudos(Context.Meter).Count > 0)
                _forced.Add(tree.Host);
        }
    }

    private void RebuildTrees()
    {
        if (_staleTrees.Count == 0)
            return;
        _keyframesIn.Clear();
        _treeChanges.Clear();
        foreach (HtmlShadowRoot tree in _staleTrees.ToList())
        {
            _staleTrees.Remove(tree);
            if (!_scopes.Remove(tree, out ShadowScope? before))
                continue;
            bool follows = !_allDirty;
            _allDirty = true;
            CascadeRuleSet after = ScopeOf(tree).Rules;
            _allDirty = !follows;
            FollowRules(before.Rules, after, tree);
        }
        _treeChanges.Clear();
    }
}
