using System.Runtime.CompilerServices;
using Darkraise.Css.Cascade;
using Darkraise.Css.Selectors;
using Darkraise.Css.Syntax;
using Darkraise.Text.Html.Core;

namespace Darkraise.Css;

// The style sheets of shadow trees (CSS Scoping): each tree has the rules of the sheets in it and of those a script gave it, read
// when an element of the tree or its host is first styled. Trees with the same sheets share their rules.
public sealed partial class StyleEngine
{
    // How deep trees inside trees are told apart in the cascade.
    private const int MaxTreeDepth = 1000;

    private sealed class ShadowScope(CascadeRuleSet rules, bool loadsFiles)
    {
        internal CascadeRuleSet Rules { get; } = rules;

        // It has a link or an import, whose file may still come.
        internal bool LoadsFiles { get; } = loadsFiles;
    }

    // The sheets a tree has, by what they were read into: equal ones give the same rules.
    private sealed class SheetKey(List<CssSheetInput> sheets) : IEquatable<SheetKey>
    {
        private readonly List<CssSheetInput> _sheets = sheets;

        public bool Equals(SheetKey? other)
        {
            if (other is null || other._sheets.Count != _sheets.Count)
                return false;
            for (int i = 0; i < _sheets.Count; i++)
                if (
                    !ReferenceEquals(_sheets[i].Sheet, other._sheets[i].Sheet)
                    || !ReferenceEquals(_sheets[i].Media, other._sheets[i].Media)
                    || _sheets[i].Source != other._sheets[i].Source
                )
                    return false;
            return true;
        }

        public override bool Equals(object? obj) => Equals(obj as SheetKey);

        public override int GetHashCode()
        {
            var hash = new HashCode();
            foreach (CssSheetInput sheet in _sheets)
                hash.Add(RuntimeHelpers.GetHashCode(sheet.Sheet));
            return hash.ToHashCode();
        }
    }

    // Past these the rules and texts that trees share are dropped, but for those in use.
    private const int MaxSharedSets = 1024;

    private readonly Dictionary<HtmlShadowRoot, ShadowScope> _scopes = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<SheetKey, ShadowScope> _sharedScopes = [];
    private readonly Dictionary<string, ParsedSheet> _sheetsByText = new(StringComparer.Ordinal);

    // The user agent's rules alone, for elements that those of the document do not reach.
    private CascadeRuleSet? _userAgentRules;

    // The keyframes known in each tree: its own and those of the trees around it.
    private readonly Dictionary<HtmlShadowRoot, IReadOnlyDictionary<string, CssKeyframes>> _keyframesIn = new(
        ReferenceEqualityComparer.Instance
    );

    // The different ones of the rules of the trees.
    private readonly HashSet<CascadeRuleSet> _treeRules = new(ReferenceEqualityComparer.Instance);

    // What the rules of all trees ask of elements outside of their own: of a host, a slotted element or a part alone, and of
    // what is around one too.
    private SelectorFeatures _nearOutside = new(StringComparer.Ordinal);
    private SelectorFeatures _farOutside = new(StringComparer.Ordinal);

    // What the sheets of the shadow trees take, and what they took when every element was last styled.
    private long _scopeBytes;
    private long _scopeBytesInUse;

    // The sheets that a script gave the document.
    internal IReadOnlyList<ScriptedSheet> Adopted { get; private set; } = [];

    // The sheets of elements that a script asked for: they stand in place of what their text or file says.
    private readonly Dictionary<HtmlElement, ScriptedSheet> _scripted = new(ReferenceEqualityComparer.Instance);

    // The rules put behind the others of a document's sheet since the rules were built.
    private readonly List<(ScriptedSheet Sheet, CssRule Rule)> _appended = [];

    private bool HasShadowTrees => _document.HasShadowTrees;

    // The element whose style an element inherits.
    private HtmlElement? Around(HtmlElement element) => HasShadowTrees ? FlatTree.Parent(element) : element.ParentElement;

    private static HtmlShadowRoot? TreeOf(HtmlNode node)
    {
        while (node.ParentNode is { } parent)
            node = parent;
        return node as HtmlShadowRoot;
    }

    private ShadowScope ScopeOf(HtmlShadowRoot root)
    {
        if (_scopes.TryGetValue(root, out ShadowScope? scope))
            return scope;
        var parsing = new CssBudget(Math.Max(0, CssBudget.MaxBytes - _scopeBytes), Context.Meter);
        var reading = new CssBudget(Math.Max(0, CssBudget.MaxBytes - _scopeBytes), Context.Meter);
        var sheets = new List<CssSheetInput>();
        var seen = new HashSet<HtmlElement>(ReferenceEqualityComparer.Instance);
        CollectSheets(root, sheets, seen, parsing);
        foreach (ScriptedSheet adopted in root.Adopted as IReadOnlyList<ScriptedSheet> ?? [])
            AddScripted(adopted, sheets);
        bool loadsFiles =
            sheets.Any(LoadsFile) || _links.Count > 0 && _links.Keys.Any(link => ReferenceEquals(TreeOf(link), root));
        var key = new SheetKey(sheets);
        if (loadsFiles || !_sharedScopes.TryGetValue(key, out scope))
        {
            scope = new ShadowScope(
                CascadeRuleSet.Build(sheets, _media, _loadSheet, _issues, parsing, reading, _document.IsQuirksMode),
                loadsFiles
            );
            long bytes = parsing.Taken + reading.Taken;
            _scopeBytes += bytes;
            Kept?.Invoke(bytes);
            _treeRules.Add(scope.Rules);
            FollowOutside(scope.Rules);
            if (!loadsFiles)
            {
                if (_sharedScopes.Count >= MaxSharedSets)
                    _sharedScopes.Clear();
                _sharedScopes[key] = scope;
            }
        }
        _scopes[root] = scope;
        return scope;
    }

    private static bool LoadsFile(CssSheetInput input) =>
        input.Source is not null || input.Sheet.Rules.Any(rule => rule is CssAtRule { Name: "import" });

    private static void AddScripted(ScriptedSheet sheet, List<CssSheetInput> sheets)
    {
        if (!sheet.IsDisabled)
            sheets.Add(new CssSheetInput(sheet.Sheet, CssOrigin.Author, sheet.Media ?? MediaQueryList.All, sheet.Source, 0, 0));
    }

    // The sheets of the style and link elements of one tree.
    private void CollectSheets(HtmlNode tree, List<CssSheetInput> sheets, HashSet<HtmlElement> seen, CssBudget parsing)
    {
        foreach (HtmlElement element in tree.DescendantElements())
        {
            parsing.Step(1);
            if (element.LocalName == "style" && StyleSheetInput(element, parsing) is { } style)
            {
                seen.Add(element);
                if (!_disabledStyles.Contains(element))
                    sheets.Add(style);
            }
            else if (element.LocalName == "link" && LinkInput(element, seen, parsing) is { } link)
            {
                if (_scripted.TryGetValue(element, out ScriptedSheet? scripted) && scripted.IsDisabled)
                    continue;
                sheets.Add(link);
            }
        }
    }

    // Everything the shadow trees were given is asked for again.
    private void ForgetScopes()
    {
        _scopes.Clear();
        _sharedScopes.Clear();
        _sheetsByText.Clear();
        _keyframesIn.Clear();
        _treeRules.Clear();
        _scopeBytes = _scopeBytesInUse = 0;
    }

    // Reads anew what all known rules ask of the elements outside of their trees.
    private void FollowOutside()
    {
        StringComparer names = CascadeRuleSet.NamesOf(_document.IsQuirksMode);
        (_nearOutside, _farOutside) = (new(names), new(names));
        _treeRules.Clear();
        _treeRules.UnionWith(_scopes.Values.Concat(_sharedScopes.Values).Select(scope => scope.Rules));
        FollowOutside(_rules!);
        foreach (CascadeRuleSet rules in _treeRules)
            FollowOutside(rules);
    }

    private void FollowOutside(CascadeRuleSet rules)
    {
        foreach ((SimpleSelector[] compound, HasList? has, bool isWide) in rules.Features.Outside)
            (isWide ? _farOutside : _nearOutside).AddOutside(compound, has);
    }

    // Whether the sheets of another tree may ask about an element by itself.
    private static bool IsNearOutside(HtmlNode node) =>
        node is HtmlElement element
        && (
            element.ShadowRoot is not null
            || element.ParentNode is HtmlElement { ShadowRoot: not null }
            || element.HasAttribute("part")
        );

    // What the selectors read of what is in the tree of a node. Rules not read yet styled nothing.
    private ReaderSets FeaturesFor(HtmlNode node)
    {
        if (!HasShadowTrees)
            return new ReaderSets(_rules!.Features, null, null, null);
        SelectorFeatures? near = IsNearOutside(node) ? _nearOutside : null;
        return TreeOf(node) is not { } tree
            ? new ReaderSets(_rules!.Features, null, _farOutside, near)
            : new ReaderSets(_scopes.GetValueOrDefault(tree)?.Rules.Features, _userAgentRules?.Features, _farOutside, near);
    }

    private readonly struct ReaderSets(
        SelectorFeatures? tree,
        SelectorFeatures? userAgent,
        SelectorFeatures? far,
        SelectorFeatures? near
    )
    {
        internal ReaderSets With(SelectorFeatures? nearOne) => new(tree, userAgent, far, nearOne);

        public IEnumerator<SelectorFeatures> GetEnumerator()
        {
            if (tree is not null)
                yield return tree;
            if (userAgent is not null)
                yield return userAgent;
            if (far is not null)
                yield return far;
            if (near is not null)
                yield return near;
        }
    }

    private void ForgetScope(HtmlShadowRoot root)
    {
        _keyframesIn.Clear();
        if (!_scopes.Remove(root, out ShadowScope? scope) || !scope.Rules.Features.HasLists)
            return;
        // No change is followed for them until the tree is read again.
        _hasAnswers.Forget(root.Host);
        foreach (HtmlElement element in Context.DescendantsOf(root))
            _hasAnswers.Forget(element);
    }

    private void BuildLinkedScopes()
    {
        foreach (HtmlNode node in FlatTree.ComposedDescendants(_document))
        {
            Context.Meter?.Step(1);
            if (node is HtmlElement { LocalName: "link" } && TreeOf(node) is { } root)
                ScopeOf(root);
        }
    }

    // The sheets of a tree are others now.
    internal void TreeSheetsChanged(HtmlNode tree)
    {
        if (tree is not HtmlShadowRoot root)
        {
            _sheetsDirty = true;
            return;
        }
        ForgetScope(root);
        if (IsConnected(root))
            MarkDirty(root.Host);
        Raise(StyleImpact.Layout);
    }

    internal void Adopt(HtmlNode tree, IReadOnlyList<ScriptedSheet> sheets)
    {
        IReadOnlyList<ScriptedSheet> old = AdoptedBy(tree);
        foreach (ScriptedSheet sheet in old)
            sheet.Adopters.Remove(tree);
        foreach (ScriptedSheet sheet in sheets)
            sheet.Adopters.Add(tree);
        if (tree is HtmlShadowRoot root)
            root.Adopted = sheets;
        else
            Adopted = sheets;
        TreeSheetsChanged(tree);
    }

    internal IReadOnlyList<ScriptedSheet> AdoptedBy(HtmlNode tree) =>
        tree is HtmlShadowRoot root ? root.Adopted as IReadOnlyList<ScriptedSheet> ?? [] : Adopted;

    // Reads what scripts did to the lists of sheets they were given; the web runtime's.
    internal Action? Adopting { get; set; }

    // Whether a style or link element has a sheet, without reading it.
    internal bool HasSheet(HtmlElement element) =>
        IsConnected(element)
        && (
            element.LocalName == "style"
                ? element.GetAttributeValue("type") is not { Length: > 0 } type || IsCss(type)
                : _links.TryGetValue(element, out LinkState? link) && link is { Preloads: false, Sheet: not null }
        );

    // The sheets of elements that a script was given.
    internal IReadOnlyCollection<ScriptedSheet> ScriptedSheets => _scripted.Values;

    // The sheet a script has of an element, if one asked for it.
    internal ScriptedSheet? KnownSheetOf(HtmlElement element) => _scripted.GetValueOrDefault(element);

    // The sheet of a style or link element for a script; null while it has none.
    internal ScriptedSheet? ScriptedSheetOf(HtmlElement element)
    {
        if (!IsConnected(element))
            return null;
        if (_scripted.TryGetValue(element, out ScriptedSheet? known))
            return known;
        var budget = new CssBudget(CssBudget.MaxBytes, Context.Meter);
        CssSheetInput? input = element.LocalName switch
        {
            "style" => StyleSheetInput(element, budget),
            "link" when _links.TryGetValue(element, out LinkState? link) && link is { Preloads: false, Sheet: { } loaded } =>
                new CssSheetInput(loaded.Read(budget), CssOrigin.Author, MediaQueryList.All, loaded.Location, 0, 0),
            _ => null,
        };
        if (input is null)
            return null;
        // Its rules stay the ones the cascade read, so asking for it changes nothing.
        return _scripted[element] = new ScriptedSheet(ScriptedRules.Kept(input.Sheet.Rules, Context.Meter))
        {
            Owner = element,
            Source = input.Source,
            IsReadable = element.LocalName == "style" || _links[element].Sheet is { IsReadable: true },
            Bytes = input.Sheet.Bytes,
            IsDisabled = _disabledStyles.Contains(element),
        };
    }

    // A script changed the rules, the media or the state of a sheet.
    internal void SheetChanged(ScriptedSheet sheet)
    {
        sheet.Changed();
        if (sheet.Owner is { } owner)
        {
            if (_scripted.TryGetValue(owner, out ScriptedSheet? its) && ReferenceEquals(its, sheet) && IsConnected(owner))
                TreeSheetsChanged(TreeOf(owner) ?? (HtmlNode)_document);
            return;
        }
        foreach (HtmlNode tree in sheet.Adopters)
            TreeSheetsChanged(tree);
    }

    // The same for a rule put behind the others, which the rules known already are kept for where it stands behind all of them.
    internal void RuleAppended(ScriptedSheet sheet, CssRule rule)
    {
        if (
            _sheetsDirty
            || _rules is null
            || rule is not (CssStyleRule or CssAtRule { Name: "media" or "supports" })
            || (sheet.Owner is null || !IsConnected(sheet.Owner) || TreeOf(sheet.Owner) is not null)
            || !_scripted.TryGetValue(sheet.Owner, out ScriptedSheet? its)
            || !ReferenceEquals(its, sheet)
        )
        {
            SheetChanged(sheet);
            return;
        }
        sheet.Changed();
        _appended.Add((sheet, rule));
    }

    // Puts the rules added to the document's sheets among the others, and marks the elements they are for.
    private void Append()
    {
        var added = new List<CascadeRule>();
        var budget = new CssBudget(Math.Max(0, CssBudget.MaxBytes - _sheetBytes), Context.Meter);
        foreach ((ScriptedSheet sheet, CssRule rule) in _appended)
            if (!_rules!.TryAppend(sheet, rule, _media, _issues, budget, added))
            {
                _appended.Clear();
                _sheetsDirty = true;
                return;
            }
        _appended.Clear();
        _sheetBytes += budget.Taken;
        Kept?.Invoke(budget.Taken);
        if (added.Count == 0 || _document.DocumentElement is not { } root)
            return;
        FollowOutside(_rules!);
        var index = new RuleIndex(CascadeRuleSet.NamesOf(_document.IsQuirksMode));
        foreach (CascadeRule rule in added)
        {
            if (rule.Selector.Reach >= Combinator.Slotted)
            {
                _allDirty = true;
                return;
            }
            index.Add(rule);
        }
        var candidates = new List<CascadeRule>();
        Context.Siblings!.Clear();
        foreach (HtmlElement element in Enumerate(root))
        {
            Context.Meter?.Step(1);
            candidates.Clear();
            index.Collect(element, candidates);
            foreach (CascadeRule rule in candidates)
                if (SelectorMatcher.Matches(rule.Selector, element, Context))
                {
                    _dirty.Add(element);
                    break;
                }
        }
    }

    // The trees whose sheets may say something of an element, each with what it is to them, from the outermost in; the element's
    // own among them. Null for an element of the document that has none of them.
    private List<(CascadeRuleSet Rules, HtmlElement? Host, RuleReach Reach)>? ScopesAround(HtmlElement element, out int own)
    {
        own = 0;
        if (!HasShadowTrees)
            return null;
        HtmlShadowRoot? tree = TreeOf(element);
        HtmlShadowRoot? around = (element.ParentNode as HtmlElement)?.ShadowRoot;
        if (tree is null && around is null && element.ShadowRoot is null)
            return null;
        var scopes = new List<(CascadeRuleSet, HtmlElement?, RuleReach)>();
        if (tree is not null)
        {
            _userAgentRules ??= CascadeRuleSet.Build(UserAgentSheets(), _media, null, _issues, isQuirky: _document.IsQuirksMode);
            if (element.HasAttribute("part"))
            {
                var outer = new List<(CascadeRuleSet, HtmlElement?, RuleReach)>();
                HtmlShadowRoot? at = tree;
                for (int depth = 0; at is not null && depth < MaxTreeDepth; depth++)
                {
                    HtmlShadowRoot? next = TreeOf(at.Host);
                    CascadeRuleSet rules = next is null ? _rules! : ScopeOf(next).Rules;
                    if (rules.HasRulesFor(RuleReach.Part))
                        outer.Add((rules, next?.Host, RuleReach.Part));
                    at = next;
                }
                outer.Reverse();
                scopes.AddRange(outer);
            }
            own = scopes.Count;
            CascadeRuleSet its = ScopeOf(tree).Rules;
            scopes.Add((its, tree.Host, RuleReach.Tree));
            if (its.HasRulesFor(RuleReach.Part) && element.HasAttribute("part"))
                scopes.Add((its, tree.Host, RuleReach.Part));
        }
        else
        {
            scopes.Add((_rules!, null, RuleReach.Tree));
        }
        HtmlNode shown = element;
        for (int depth = 0; around is not null && depth < MaxTreeDepth; depth++)
        {
            CascadeRuleSet rules = ScopeOf(around).Rules;
            if (rules.HasRulesFor(RuleReach.Slotted))
                scopes.Add((rules, around.Host, RuleReach.Slotted));
            if (around.SlotOf(shown) is not { } slot)
                break;
            shown = slot;
            around = (slot.ParentNode as HtmlElement)?.ShadowRoot;
        }
        if (element.ShadowRoot is { } inner && ScopeOf(inner).Rules is var inside && inside.HasRulesFor(RuleReach.Host))
            scopes.Add((inside, element, RuleReach.Host));
        // Those of the document say nothing else of it.
        return tree is null && scopes.Count == 1 ? null : scopes;
    }

    private List<CssSheetInput> UserAgentSheets()
    {
        List<CssSheetInput> sheets = [new(UserAgentSheet.Value, CssOrigin.UserAgent, MediaQueryList.All, null, 0, 0)];
        if (_document.IsQuirksMode)
            sheets.Add(new(QuirksSheet.Value, CssOrigin.UserAgent, MediaQueryList.All, null, 0, 0));
        return sheets;
    }

    // The rules that an element or one of its pseudo-elements matches.
    private MatchedRules Match(HtmlElement element, CssPseudoElement pseudo, HtmlElement? container, ComputedStyle? around)
    {
        List<(CascadeRuleSet Rules, HtmlElement? Host, RuleReach Reach)>? scopes = ScopesAround(element, out int own);
        if (scopes is null)
        {
            Context.ShadowHost = null;
            return new MatchedRules(MatchIn(_rules!, element, pseudo, RuleReach.Tree, container, around, 0, null));
        }
        var matched = new List<(CascadeRule Rule, int Context)>();
        if (TreeOf(element) is not null)
            MatchIn(_userAgentRules!, element, pseudo, RuleReach.Tree, container, around, 0, matched);
        for (int i = 0; i < scopes.Count; i++)
        {
            (CascadeRuleSet rules, HtmlElement? host, RuleReach reach) = scopes[i];
            Context.ShadowHost = host;
            try
            {
                MatchIn(rules, element, pseudo, reach, container, around, scopes.Count - 1 - i, matched);
            }
            finally
            {
                Context.ShadowHost = null;
            }
        }
        matched.Sort(
            static (a, b) =>
                a.Rule.Origin != b.Rule.Origin ? a.Rule.Origin.CompareTo(b.Rule.Origin)
                : a.Context != b.Context ? a.Context.CompareTo(b.Context)
                : Compare(a.Rule, b.Rule)
        );
        return new MatchedRules([.. matched.Select(m => m.Rule)], [.. matched.Select(m => m.Context)], scopes.Count - 1 - own);
    }

    // The keyframes an element's animations name: those of its tree before those around it.
    private IReadOnlyDictionary<string, CssKeyframes> KeyframesFor(HtmlElement element)
    {
        if (!HasShadowTrees)
            return _rules!.Keyframes;
        HtmlShadowRoot? tree = element.ShadowRoot is { } own && ScopeOf(own).Rules.Keyframes.Count > 0 ? own : TreeOf(element);
        return tree is null ? _rules!.Keyframes : KeyframesIn(tree);
    }

    private IReadOnlyDictionary<string, CssKeyframes> KeyframesIn(HtmlShadowRoot tree)
    {
        if (_keyframesIn.TryGetValue(tree, out IReadOnlyDictionary<string, CssKeyframes>? known))
            return known;
        HtmlShadowRoot? outer = TreeOf(tree.Host);
        int depth = 0;
        var trees = new List<CascadeRuleSet> { ScopeOf(tree).Rules };
        for (; outer is not null && depth < MaxTreeDepth; outer = TreeOf(outer.Host), depth++)
            trees.Add(ScopeOf(outer).Rules);
        trees.Add(_rules!);
        var all = new Dictionary<string, CssKeyframes>(StringComparer.Ordinal);
        for (int i = trees.Count - 1; i >= 0; i--)
            foreach ((string name, CssKeyframes keyframes) in trees[i].Keyframes)
                all[name] = keyframes;
        return _keyframesIn[tree] = all;
    }

    private ComputedStyle? _aroundUnshown;

    // The style of an element that no slot shows: the outermost such one inherits nothing.
    private ComputedStyle StyleOfUnshown(HtmlElement element)
    {
        var around = new Stack<HtmlElement>();
        for (HtmlElement? at = element; at is not null; at = FlatTree.Parent(at))
            around.Push(at);
        ComputedStyle style = _aroundUnshown ??= Finish(
            new CascadedValues(MatchedRules.None),
            null,
            isRoot: false,
            CssPseudoElement.None
        );
        while (around.TryPop(out HtmlElement? next))
            style = StyleOfCopy(next, style);
        return style;
    }

    // Lets go of the styles of nodes that no slot shows: the children of a host, or a slot's own content beside what it was given.
    private void ForgetHidden(HtmlElement element, Dictionary<HtmlElement, ElementStyle> styles)
    {
        var hidden = new Stack<HtmlNode>();
        (HtmlElement? Slot, bool IsShown) last = default;
        for (HtmlElement? child = element.FirstElementChild; child is not null; child = child.NextElementSibling)
            if (_styles.ContainsKey(child) && !IsShownIn(child))
                hidden.Push(child);
        while (hidden.TryPop(out HtmlNode? top))
            foreach (HtmlNode node in FlatTree.ComposedDescendants(top))
            {
                if (node is not HtmlElement gone)
                    continue;
                Context.Meter?.Step(1);
                _motion?.Cancel(gone);
                styles.Remove(gone);
                ForgetContainer(gone);
                // A slot that is not shown shows nothing of the host either.
                if (HtmlShadowRoot.IsSlot(gone) && TreeOf(gone) is { } root)
                    foreach (HtmlNode shown in root.AssignedTo(gone))
                        hidden.Push(shown);
            }

        // The slot of a child may itself stand in one that shows others.
        bool IsShownIn(HtmlElement child)
        {
            if (FlatTree.Parent(child) is not { } slot)
                return false;
            if (slot != last.Slot)
            {
                HtmlElement? at = slot;
                for (; at is not null && at != element; at = FlatTree.Parent(at))
                    Context.Meter?.Step(1);
                last = (slot, at is not null);
            }
            return last.IsShown;
        }
    }
}
