using System.Runtime.InteropServices;
using Darkraise.Css.Cascade;
using Darkraise.Css.Selectors;
using Darkraise.Css.Syntax;
using Darkraise.Css.Values;
using Darkraise.Text.Html.Core;

namespace Darkraise.Css;

// What a change makes be styled again. While the document changes, only what changed is noted; the next restyle finds the
// elements whose rules it can turn, by the names the selectors read (SelectorFeatures) and the answers :has() gave before.
// Each is styled by itself, and what is inside it follows where something it inherits changed.
public sealed partial class StyleEngine
{
    // Past it, all the answers a list of :has() gave are asked for again rather than those around each changed element.
    private const int MaxChangedPerList = 512;

    // Elements to style again with all that is inside them, whatever they inherit.
    private readonly HashSet<HtmlElement> _forced = new(ReferenceEqualityComparer.Instance);

    // Elements with what is inside them whose attributes say something else.
    private readonly HashSet<HtmlNode> _restated = new(ReferenceEqualityComparer.Instance);

    // Elements and shadow roots inside which those that match one of the compounds are to be styled again.
    private readonly Dictionary<HtmlNode, HashSet<SimpleSelector[]>> _searched = new(ReferenceEqualityComparer.Instance);

    // Those of whose children alone.
    private readonly Dictionary<HtmlNode, HashSet<SimpleSelector[]>> _searchedNear = new(ReferenceEqualityComparer.Instance);

    // Those some child of which came or went.
    private readonly HashSet<HtmlNode> _regrouped = new(ReferenceEqualityComparer.Instance);

    // Shadow trees whose slots may show others than they did.
    private readonly HashSet<HtmlShadowRoot> _reslotted = new(ReferenceEqualityComparer.Instance);

    // For each :has() a change may have turned, the elements and shadow roots at which it was; null for anywhere.
    private readonly Dictionary<HasList, HashSet<HtmlNode>?> _asked = new(ReferenceEqualityComparer.Instance);

    private readonly HashSet<HtmlNode> _askedAt = new(ReferenceEqualityComparer.Instance);

    private readonly HasAnswers _hasAnswers = new();
    private readonly List<ReachSet> _reached = [];
    private readonly HashSet<Reach> _reaches = [];
    private readonly HashSet<HasList> _lists = new(ReferenceEqualityComparer.Instance);

    // What the next restyle makes anew stands already, whatever else changes.
    private bool IsAllDirty => _allDirty || _rules is null;

    private bool HasChanges =>
        _dirty.Count > 0
        || _restated.Count > 0
        || _forced.Count > 0
        || _searched.Count > 0
        || _searchedNear.Count > 0
        || _regrouped.Count > 0
        || _asked.Count > 0;

    private void ForgetChanges()
    {
        _dirty.Clear();
        _forced.Clear();
        _searched.Clear();
        _searchedNear.Clear();
        _restated.Clear();
        _regrouped.Clear();
        _reslotted.Clear();
        _asked.Clear();
        _askedAt.Clear();
    }

    // A change of something no selector's name tells: the element and its siblings, where one reads those, with all inside.
    private void MarkDirty(HtmlElement element)
    {
        if (IsAllDirty)
            return;
        bool usesSiblings = false;
        foreach (SelectorFeatures features in FeaturesFor(element))
        {
            usesSiblings |= features.UsesSiblings;
            foreach (HasList list in features.HasOfStates)
                Ask(list, element);
        }
        Force(usesSiblings ? GroupOf(element) : element);
    }

    private void MarkIfRead(HtmlElement element, PointerStates state)
    {
        if (IsAllDirty)
            return;
        ReaderSets sets = FeaturesFor(element);
        foreach (SelectorFeatures features in sets)
            if (features.ReadsAnywhere(state))
            {
                MarkDirty(element);
                return;
            }
        _stateReaches.Clear();
        foreach (SelectorFeatures features in sets)
            features.CollectStates(element, state, Context, _stateReaches);
        foreach ((Reach reach, HasList? list) in _stateReaches)
            if (list is null)
                Mark(element, reach);
            else
                Ask(list, element);
    }

    private readonly HashSet<(Reach Reach, HasList? Has)> _stateReaches = [];

    // What the attributes of an element say of it changed, or what the user made of that. Those inside it may follow it, as the
    // controls of a fieldset do, and a control may be one of those its parent holds.
    private void MarkStates(HtmlElement element)
    {
        if (IsAllDirty)
            return;
        _dirty.Add(element);
        foreach (SelectorFeatures features in FeaturesFor(element))
        foreach (HasList list in features.HasOfStates)
            Ask(list, element);
        _restated.Add(element.LocalName is "input" or "option" or "optgroup" ? GroupOf(element) : element);
    }

    private void FindRestated()
    {
        foreach (HtmlNode root in _restated)
        {
            HtmlNode? outer = root.ParentNode;
            for (; outer is not null && !_restated.Contains(outer); outer = outer.ParentNode)
                Context.Meter?.Step(1);
            if (outer is not null)
                continue;
            foreach (HtmlNode node in FlatTree.ComposedDescendants(root))
            {
                Context.Meter?.Step(1);
                if (node is HtmlElement element)
                    MarkIfRead(element, PointerStates.Attribute);
            }
        }
    }

    // The elements that were hovered, active or around the focus at the last update.
    private readonly HashSet<HtmlElement>[] _inState =
    [
        [],
        [],
        [],
    ];

    // Slots that show others put what is hovered elsewhere, without another element being it.
    private void FollowStates()
    {
        Follow(0, Context.Hovered, PointerStates.Hover);
        Follow(1, Context.Active, PointerStates.Active);
        Follow(2, Context.Focused, PointerStates.FocusWithin);

        void Follow(int index, HtmlElement? element, PointerStates state)
        {
            var now = new HashSet<HtmlElement>(ReferenceEqualityComparer.Instance);
            for (HtmlElement? at = element; at is not null; at = Around(at))
                now.Add(at);
            HashSet<HtmlElement> before = _inState[index];
            _inState[index] = now;
            foreach (HtmlElement gone in before)
                if (!now.Contains(gone))
                    MarkIfRead(gone, state);
            foreach (HtmlElement come in now)
                if (!before.Contains(come))
                    MarkIfRead(come, state);
        }
    }

    // Where the siblings of an element are, itself among them.
    private static HtmlNode GroupOf(HtmlNode node) => node.ParentNode is HtmlElement or HtmlShadowRoot ? node.ParentNode : node;

    // The same for a change that the element itself may match by: one without a parent is in no group that is searched.
    private HtmlNode MarkAlone(HtmlNode node)
    {
        HtmlNode group = GroupOf(node);
        if (ReferenceEquals(group, node))
            _dirty.Add(Styled(node));
        return group;
    }

    // What is in a shadow tree is styled again from its host.
    private static HtmlElement Styled(HtmlNode node) => node as HtmlElement ?? ((HtmlShadowRoot)node).Host;

    private void Force(HtmlNode node) => _forced.Add(Styled(node));

    // The node is an element, or the shadow root of a host as the sheets of its tree see it.
    private void Mark(HtmlNode node, ReachSet reach)
    {
        if (reach.Self)
            _dirty.Add(Styled(node));
        if (reach.AllBelow)
            Force(node);
        else if (reach.Below.Count > 0)
            Search(node, reach.Below);
        if (reach.AllAround)
            Force(GroupOf(node));
        else if (reach.Around.Count > 0)
            Search(MarkAlone(node), reach.Around);
        foreach (SimpleSelector[] subject in reach.Children)
            SearchNear(node, subject);
        foreach (SimpleSelector[] subject in reach.Siblings)
            SearchNear(MarkAlone(node), subject);
        if (node is HtmlElement element)
            foreach (HasList list in reach.Has)
                Ask(list, element);
    }

    private void Mark(HtmlElement element, Reach reach)
    {
        if (reach.Kind == ReachKind.Self)
        {
            _dirty.Add(element);
            return;
        }
        HtmlNode root = reach.Kind is ReachKind.Around or ReachKind.Siblings ? MarkAlone(element) : element;
        if (reach.Kind is ReachKind.Children or ReachKind.Siblings)
            SearchNear(root, reach.Subject);
        else if (SelectorSubject.IsTelling(reach.Subject))
            Search(root, [reach.Subject]);
        else
            Force(root);
    }

    private void Search(HtmlNode root, IReadOnlyCollection<SimpleSelector[]> subjects)
    {
        ref HashSet<SimpleSelector[]>? known = ref CollectionsMarshal.GetValueRefOrAddDefault(_searched, root, out _);
        known ??= new(ReferenceEqualityComparer.Instance);
        known.UnionWith(subjects);
        if (known.Count <= ReachSet.MaxSubjects)
            return;
        _searched.Remove(root);
        Force(root);
    }

    private void SearchNear(HtmlNode root, SimpleSelector[] subject)
    {
        ref HashSet<SimpleSelector[]>? known = ref CollectionsMarshal.GetValueRefOrAddDefault(_searchedNear, root, out _);
        ReachSet.AddNear(known ??= new(ReferenceEqualityComparer.Instance), subject);
    }

    private void Ask(HasList list, HtmlNode at)
    {
        ref HashSet<HtmlNode>? places = ref CollectionsMarshal.GetValueRefOrAddDefault(_asked, list, out bool isKnown);
        if (isKnown && places is null)
            return;
        if (list.ReachesOut || places?.Count >= MaxChangedPerList)
        {
            places = null;
            return;
        }
        (places ??= new(ReferenceEqualityComparer.Instance)).Add(at);
        _askedAt.Add(at);
    }

    // A node came or went: a style of its own is made where it has none. The parent is an element or a shadow root.
    private void MarkRegrouped(HtmlNode parent, HtmlNode child, bool came)
    {
        if (parent is HtmlElement { ShadowRoot: { } root })
            MarkShown(root, child);
        if (IsAllDirty)
            return;
        if (child is not HtmlElement element)
        {
            MarkText(parent);
            return;
        }
        if (came)
            _dirty.Add(element);
        if (element.LocalName == "source")
            MarkPicture(parent as HtmlElement);
        // Every link has the colour the body names.
        if (element.LocalName == "body")
            Force(parent);
        MarkEmpty(parent as HtmlElement);
        ReaderSets sets = FeaturesFor(parent);
        if (HasShadowTrees && !_nearOutside.OfSiblings.IsEmpty)
            _regrouped.Add(parent);
        foreach (SelectorFeatures features in sets)
        {
            if (!features.OfSiblings.IsEmpty)
                _regrouped.Add(parent);
            foreach (HasList list in features.HasOfSiblings)
                Ask(list, parent);
        }
        _lists.Clear();
        foreach (SelectorFeatures features in sets)
        {
            if (features.HasSubjects.IsEmpty)
                continue;
            AddLists(features, element);
            foreach (HtmlElement inside in Context.DescendantsOf(element))
                AddLists(features, inside);
        }
        foreach (HasList list in _lists)
            Ask(list, parent);

        // Those it may match, and those it was changed for before it went, which can match it no more.
        void AddLists(SelectorFeatures features, HtmlElement one)
        {
            features.HasSubjects.Collect(one, Context, _lists);
            if (!came && _askedAt.Remove(one))
                foreach ((HasList list, HashSet<HtmlNode>? places) in _asked)
                    if (places?.Remove(one) == true)
                        _lists.Add(list);
        }
    }

    // A child of a host came or went: with the first one, and after the last, its slot shows its own content no more or again.
    private void MarkShown(HtmlShadowRoot root, HtmlNode child)
    {
        if (root.SlotFor(child) is not { } slot)
            return;
        Touch(slot);
        if (!IsAllDirty && root.AssignedTo(slot).Count < 2)
            _forced.Add(slot);
    }

    // The slots of a shadow tree may show others.
    private void MarkReslotted(HtmlShadowRoot root)
    {
        Raise(StyleImpact.Layout);
        Touch(root.Host);
        _reslotted.Add(root);
        if (!IsAllDirty)
            _forced.Add(root.Host);
    }

    private void TouchSlots()
    {
        foreach (HtmlShadowRoot root in _reslotted)
        foreach (HtmlElement element in Context.DescendantsOf(root))
            if (HtmlShadowRoot.IsSlot(element))
                Touch(element);
        _reslotted.Clear();
    }

    // An img in a picture has the sides that the source it shows names.
    private void MarkPicture(HtmlElement? picture)
    {
        if (SourceShown is null || picture?.LocalName != "picture")
            return;
        foreach (HtmlElement child in Context.ChildrenOf(picture))
            if (child.LocalName == "img")
                _dirty.Add(child);
    }

    // Text decides only whether an element is empty.
    private void MarkText(HtmlNode parent)
    {
        if (IsAllDirty)
            return;
        MarkEmpty(parent as HtmlElement);
        foreach (SelectorFeatures features in FeaturesFor(parent))
        foreach (HasList list in features.HasOfText)
            Ask(list, parent);
    }

    private void MarkEmpty(HtmlElement? parent)
    {
        if (parent is null)
            return;
        foreach (SelectorFeatures features in FeaturesFor(parent))
        {
            if (features.OfEmpty.IsEmpty)
                continue;
            _reaches.Clear();
            features.OfEmpty.Collect(parent, Context, _reaches);
            foreach (Reach reach in _reaches)
                Mark(parent, reach);
        }
    }

    private void MarkAttribute(HtmlElement element, string name, string? before, string? after)
    {
        if (IsAllDirty)
            return;
        ReaderSets sets = FeaturesFor(element);
        bool isState = StateAttributes.Contains(name);
        foreach (SelectorFeatures features in sets)
            isState |= features.IsState(name);
        if (isState)
            MarkStates(element);
        if (LegacyHints.InnerAttributes.Contains(name))
            _forced.Add(element);
        else if (HintAttributes.Contains(name))
            _dirty.Add(element);
        if (element is { LocalName: "source", ParentElement: { } picture })
            MarkPicture(picture);
        if (HasShadowTrees)
        {
            // As what a sheet outside knows it, and what is in its tree.
            if (name.Equals("part", StringComparison.OrdinalIgnoreCase))
                _dirty.Add(element);
            else if (name.Equals("exportparts", StringComparison.OrdinalIgnoreCase))
                _forced.Add(element);
        }
        foreach (SelectorFeatures features in sets)
            MarkNamed(features, element, name, before, after);
    }

    private void MarkNamed(SelectorFeatures features, HtmlElement element, string name, string? before, string? after)
    {
        if (features.OfAttribute(name) is { } reach)
            Mark(element, reach);
        if (name.Equals("class", StringComparison.OrdinalIgnoreCase))
        {
            _reached.Clear();
            features.CollectClasses(before, after, _reached);
            foreach (ReachSet set in _reached)
                Mark(element, set);
        }
        else if (name.Equals("id", StringComparison.OrdinalIgnoreCase))
        {
            if (features.OfId(before) is { } old)
                Mark(element, old);
            if (features.OfId(after) is { } now)
                Mark(element, now);
        }
    }

    // Finds the elements to style again for what was noted; asking the same twice is no harm when a meter ends it.
    private void FindChanged()
    {
        FindRestated();
        foreach (HtmlNode parent in _regrouped)
        {
            if (_forced.Contains(Styled(parent)))
                continue;
            ReaderSets sets = FeaturesFor(parent);
            foreach (HtmlElement child in Context.ChildrenOf(parent))
            foreach (SelectorFeatures features in sets.With(IsNearOutside(child) ? _nearOutside : null))
            {
                if (features.OfSiblings.IsEmpty)
                    continue;
                _reaches.Clear();
                features.OfSiblings.Collect(child, Context, _reaches);
                foreach (Reach reach in _reaches)
                    Mark(child, reach);
            }
        }
        foreach ((HasList list, HashSet<HtmlNode>? places) in _asked)
        {
            if (_hasAnswers.IsCut)
            {
                _allDirty = true;
                return;
            }
            if (places is null)
                foreach (HtmlElement element in _hasAnswers.Elements)
                    AskAgain(list, element);
            else
                AskAround(list, places);
        }
        foreach ((HtmlNode root, HashSet<SimpleSelector[]> subjects) in _searchedNear)
            if (!_forced.Contains(Styled(root)))
                MarkSubjects(Context.ChildrenOf(root), subjects);
        foreach ((HtmlNode root, HashSet<SimpleSelector[]> subjects) in _searched)
            if (!_forced.Contains(Styled(root)))
                MarkSubjects(Context.DescendantsOf(root), subjects);
    }

    private void MarkSubjects(IEnumerable<HtmlElement> elements, HashSet<SimpleSelector[]> subjects)
    {
        foreach (HtmlElement element in elements)
        {
            Context.Meter?.Step(subjects.Count);
            foreach (SimpleSelector[] subject in subjects)
                if (SelectorSubject.MayMatch(subject, element, Context))
                {
                    _dirty.Add(element);
                    break;
                }
        }
    }

    // An answer can only have turned for the elements around a changed one, and for those before them where an argument
    // starts at a sibling.
    private void AskAround(HasList list, HashSet<HtmlNode> places)
    {
        var asked = new HashSet<HtmlNode>(ReferenceEqualityComparer.Instance);
        foreach (HtmlNode place in places)
        {
            // A child of it may be the one that came or went.
            if (list.LeadsToSiblings)
                foreach (HtmlElement child in Context.ChildrenOf(place))
                    if (asked.Add(child))
                        AskAgain(list, child);
            // The sheets of a shadow tree ask its host as well.
            for (HtmlNode? node = place; node is not null && asked.Add(node); node = FlatTree.ComposedParent(node))
            {
                Context.Meter?.Step(1);
                if (node is not HtmlElement element)
                    continue;
                AskAgain(list, element);
                if (list.LeadsToSiblings)
                    for (HtmlElement? e = Context.PreviousOf(element); e is not null; e = Context.PreviousOf(e))
                        AskAgain(list, e);
            }
        }
    }

    private void AskAgain(HasList list, HtmlElement element)
    {
        for (
            HasAnswers.Answer? answer = _hasAnswers.First(list.Selectors, element);
            answer is not null;
            answer = answer.After(list.Selectors)
        )
        {
            bool holds;
            Context.ShadowHost = answer.Host;
            try
            {
                holds = SelectorMatcher.Ask(list.Selectors, element, Context);
            }
            finally
            {
                Context.ShadowHost = null;
            }
            if (holds == answer.Holds)
                continue;
            Mark(answer.Host == element ? element.ShadowRoot! : element, list.Reach);
            answer.Holds = holds;
        }
    }

    // The elements around those to style again: a restyle goes down through them alone.
    private HashSet<HtmlElement> AroundChanged()
    {
        var around = new HashSet<HtmlElement>(ReferenceEqualityComparer.Instance);
        void Add(HashSet<HtmlElement> elements)
        {
            foreach (HtmlElement element in elements)
                for (HtmlElement? e = Around(element); e is not null && around.Add(e); e = Around(e))
                    Context.Meter?.Step(1);
        }
        Add(_dirty);
        Add(_forced);
        Add(_moved);
        return around;
    }

    // The elements that got another style object, content or attribute that layout reads since a layout took them, and those
    // around each; null until a layout asks for them.
    private HashSet<HtmlElement>? _touched;
    private bool _touchesAll;

    // The elements touched so far; those touched from now on are the next layout's. Null for the first layout that asks, and
    // where any element may be another.
    internal HashSet<HtmlElement>? TakeTouched()
    {
        HashSet<HtmlElement>? touched = _touchesAll ? null : _touched;
        _touchesAll = false;
        _touched = new HashSet<HtmlElement>(ReferenceEqualityComparer.Instance);
        return touched;
    }

    // An element's box, or one in it, is not what it was. What is around an element that is known already is known as well: one
    // that was put elsewhere since touched its new parent. What no slot shows can still be read: an option takes all its text.
    internal void Touch(HtmlElement? element)
    {
        if (_touched is null)
            return;
        for (; element is not null && _touched.Add(element); element = Around(element) ?? element.ParentElement)
            Context.Meter?.Step(1);
    }

    // Whether the boxes of an element's pseudo-elements may be others while its own style stands; the styles they still have
    // are kept.
    private bool MovesPseudos(HtmlElement element, ElementStyle old, ElementStyle now)
    {
        if (_motion is not null)
            return true;
        bool moves =
            old.HasBefore == false && Appears(CssPseudoElement.Before, ref now.HasBefore)
            || old.HasAfter == false && Appears(CssPseudoElement.After, ref now.HasAfter)
            || ChangesFirstLetter(element, old, now);
        if (old.Pseudo is null)
            return moves;
        foreach ((CssPseudoElement pseudo, ComputedStyle before) in old.Pseudo)
        {
            ComputedStyle after = ComputePseudo(element, pseudo, now, before: null);
            bool isSame = !PassesOn(before, after) && IsSame(before, after);
            moves |= !isSame;
            (now.Pseudo ??= [])[pseudo] = isSame ? before : after;
        }
        return moves;

        bool Appears(CssPseudoElement pseudo, ref bool? generates) =>
            KeyframesFor(element).Count > 0 || BeginsToGenerate(element, pseudo, now.Style, ref generates);
    }

    // Whether what is inside an element can tell its new style from its old one.
    private bool PassesOn(ComputedStyle before, ComputedStyle after)
    {
        if (ReferenceEquals(before, after))
            return false;
        if (
            before.Lengths != after.Lengths
            || before.BlockifiesChildren != after.BlockifiesChildren
            || before.ModeAroundChildren != after.ModeAroundChildren
            || before.UsesDarkScheme != after.UsesDarkScheme
            || before.FontSizeKeyword != after.FontSizeKeyword
            || !before.FontSizeFactor.Equals(after.FontSizeFactor)
            || !SameCustom(before, after)
        )
            return true;
        Context.Meter?.Step(CssProperties.Longhands.Length / 32);
        ReadOnlySpan<CssValue> values = after.Values;
        for (int id = 0; id < values.Length; id++)
            if (
                !ReferenceEquals(before.Values[id], values[id])
                && (CssProperties.Longhands[id].Inherited || id == Display.Id || _inheritedByRule[id])
                && !StyleDifference.Same(before.Values[id], values[id], Context.Meter)
            )
                return true;
        return false;
    }

    // Whether two styles that pass on the same are the same in the rest too.
    private bool IsSame(ComputedStyle before, ComputedStyle after)
    {
        if (
            before.OriginallyInline != after.OriginallyInline
            || before.KeepsControlFrame != after.KeepsControlFrame
            || before.DeclaredPlacing != after.DeclaredPlacing
            || before.OwnMargins != after.OwnMargins
            || before.KeptHorizontal != after.KeptHorizontal
            || before.FileButton is not null
            || after.FileButton is not null
        )
            return false;
        Context.Meter?.Step(CssProperties.Longhands.Length / 32);
        ReadOnlySpan<CssValue> values = after.Values;
        for (int id = 0; id < values.Length; id++)
            if (!StyleDifference.Same(before.Values[id], values[id], Context.Meter))
                return false;
        return true;
    }

    // What the children have of them is another once the property is registered otherwise.
    private bool SameCustom(ComputedStyle before, ComputedStyle after) =>
        SameCustom(before.CustomProperties, after.CustomProperties)
        && (
            ReferenceEquals(before.PassedCustomProperties, before.CustomProperties)
                && ReferenceEquals(after.PassedCustomProperties, after.CustomProperties)
            || SameCustom(before.PassedCustomProperties, after.PassedCustomProperties)
        );

    private bool SameCustom(IReadOnlyDictionary<string, CustomValue> before, IReadOnlyDictionary<string, CustomValue> after)
    {
        if (ReferenceEquals(before, after))
            return true;
        return before.Count == after.Count
            && Same(CustomTable.Changed(before))
            && Same(CustomTable.Changed(after))
            && Same(Differing(CustomTable.Shared(before), CustomTable.Shared(after)));

        bool Same(IEnumerable<string> names)
        {
            foreach (string name in names)
                if (!SameCustom(before, after, name))
                    return false;
            return true;
        }
    }

    private bool SameCustom(
        IReadOnlyDictionary<string, CustomValue> before,
        IReadOnlyDictionary<string, CustomValue> after,
        string name
    )
    {
        Context.Meter?.Step(1);
        CustomValue? value = before.GetValueOrDefault(name);
        CustomValue? now = after.GetValueOrDefault(name);
        return ReferenceEquals(value, now)
            || value is not null
                && now is not null
                && value.Length == now.Length
                && CssTokens.Same(value.Values, now.Values, Context.Meter);
    }

    private const int MaxDifferingTables = 16;

    // What differs between tables that many elements share, for the restyle: a root with hundreds of properties that is styled
    // again is not compared again for each of them.
    private readonly Dictionary<(object Before, object After), List<string>> _differing = [];

    private List<string> Differing(
        IReadOnlyDictionary<string, CustomValue> before,
        IReadOnlyDictionary<string, CustomValue> after
    )
    {
        if (ReferenceEquals(before, after))
            return [];
        if (_differing.TryGetValue((before, after), out List<string>? known))
            return known;
        var names = new List<string>();
        foreach (string name in before.Keys)
            if (!SameCustom(before, after, name))
                names.Add(name);
        foreach (string name in after.Keys)
            if (!before.ContainsKey(name))
                names.Add(name);
        if (_differing.Count >= MaxDifferingTables)
            _differing.Clear();
        _differing.Add((before, after), names);
        return names;
    }
}
