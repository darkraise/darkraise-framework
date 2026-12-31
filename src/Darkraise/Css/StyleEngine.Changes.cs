using System.Runtime.InteropServices;
using Darkraise.Css.Cascade;
using Darkraise.Css.Selectors;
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

    // Elements inside which those that match one of the compounds are to be styled again.
    private readonly Dictionary<HtmlElement, HashSet<SimpleSelector[]>> _searched = new(ReferenceEqualityComparer.Instance);

    // Elements some child of which came or went.
    private readonly HashSet<HtmlElement> _regrouped = new(ReferenceEqualityComparer.Instance);

    // For each :has() a change may have turned, the elements at which it was; null for anywhere.
    private readonly Dictionary<HasList, HashSet<HtmlElement>?> _asked = new(ReferenceEqualityComparer.Instance);

    private readonly HashSet<HtmlElement> _askedAt = new(ReferenceEqualityComparer.Instance);

    private readonly HasAnswers _hasAnswers = new();
    private readonly List<ReachSet> _reached = [];
    private readonly HashSet<Reach> _reaches = [];
    private readonly HashSet<HasList> _lists = new(ReferenceEqualityComparer.Instance);

    // What the next restyle makes anew stands already, whatever else changes.
    private bool IsAllDirty => _allDirty || _sheetsDirty || _rules is null;

    private bool HasChanges =>
        _dirty.Count > 0 || _forced.Count > 0 || _searched.Count > 0 || _regrouped.Count > 0 || _asked.Count > 0;

    private void ForgetChanges()
    {
        _dirty.Clear();
        _forced.Clear();
        _searched.Clear();
        _regrouped.Clear();
        _asked.Clear();
        _askedAt.Clear();
    }

    // A change of something no selector's name tells: the element and its siblings, where one reads those, with all inside.
    private void MarkDirty(HtmlElement element)
    {
        if (IsAllDirty)
            return;
        SelectorFeatures features = _rules!.Features;
        _forced.Add(features.UsesSiblings && element.ParentElement is { } parent ? parent : element);
        foreach (HasList list in features.HasOfStates)
            Ask(list, element);
    }

    private void MarkIfRead(HtmlElement element, PointerStates state)
    {
        if (IsAllDirty)
            return;
        SelectorFeatures features = _rules!.Features;
        if (features.ReadsAnywhere(state))
        {
            MarkDirty(element);
            return;
        }
        foreach ((Reach reach, HasList? list) in features.OfState(element, state, Context))
            if (list is null)
                Mark(element, reach);
            else
                Ask(list, element);
    }

    private void Mark(HtmlElement element, ReachSet reach)
    {
        if (reach.Self)
            _dirty.Add(element);
        if (reach.AllBelow)
            _forced.Add(element);
        else if (reach.Below.Count > 0)
            Search(element, reach.Below);
        if (reach.AllAround)
            _forced.Add(element.ParentElement ?? element);
        else if (reach.Around.Count > 0)
            Search(element.ParentElement ?? element, reach.Around);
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
        HtmlElement root = reach.Kind == ReachKind.Around && element.ParentElement is { } parent ? parent : element;
        if (SelectorSubject.IsTelling(reach.Subject))
            Search(root, [reach.Subject]);
        else
            _forced.Add(root);
    }

    private void Search(HtmlElement root, IReadOnlyCollection<SimpleSelector[]> subjects)
    {
        ref HashSet<SimpleSelector[]>? known = ref CollectionsMarshal.GetValueRefOrAddDefault(_searched, root, out _);
        known ??= new(ReferenceEqualityComparer.Instance);
        known.UnionWith(subjects);
        if (known.Count <= ReachSet.MaxSubjects)
            return;
        _searched.Remove(root);
        _forced.Add(root);
    }

    private void Ask(HasList list, HtmlElement at)
    {
        ref HashSet<HtmlElement>? places = ref CollectionsMarshal.GetValueRefOrAddDefault(_asked, list, out bool isKnown);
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

    // A node came or went: a style of its own is made where it has none.
    private void MarkRegrouped(HtmlElement parent, HtmlNode child, bool came)
    {
        if (IsAllDirty)
            return;
        SelectorFeatures features = _rules!.Features;
        if (child is not HtmlElement element)
        {
            MarkText(parent);
            return;
        }
        if (came)
            _dirty.Add(element);
        if (element.LocalName == "source")
            MarkPicture(parent);
        // Every link has the colour the body names.
        if (element.LocalName == "body")
            _forced.Add(parent);
        if (!features.OfSiblings.IsEmpty)
            _regrouped.Add(parent);
        MarkEmpty(parent);
        foreach (HasList list in features.HasOfSiblings)
            Ask(list, parent);
        if (features.HasSubjects.IsEmpty)
            return;
        _lists.Clear();
        AddLists(element);
        foreach (HtmlElement inside in Context.DescendantsOf(element))
            AddLists(inside);
        foreach (HasList list in _lists)
            Ask(list, parent);

        // Those it may match, and those it was changed for before it went, which can match it no more.
        void AddLists(HtmlElement one)
        {
            features.HasSubjects.Collect(one, Context, _lists);
            if (!came && _askedAt.Remove(one))
                foreach ((HasList list, HashSet<HtmlElement>? places) in _asked)
                    if (places?.Remove(one) == true)
                        _lists.Add(list);
        }
    }

    // An img in a picture has the sides that the source it shows names.
    private void MarkPicture(HtmlElement picture)
    {
        if (SourceShown is null || picture.LocalName != "picture")
            return;
        foreach (HtmlElement child in Context.ChildrenOf(picture))
            if (child.LocalName == "img")
                _dirty.Add(child);
    }

    // Text decides only whether an element is empty.
    private void MarkText(HtmlElement parent)
    {
        if (IsAllDirty)
            return;
        MarkEmpty(parent);
        foreach (HasList list in _rules!.Features.HasOfText)
            Ask(list, parent);
    }

    private void MarkEmpty(HtmlElement parent)
    {
        SubjectIndex<Reach> index = _rules!.Features.OfEmpty;
        if (index.IsEmpty)
            return;
        _reaches.Clear();
        index.Collect(parent, Context, _reaches);
        foreach (Reach reach in _reaches)
            Mark(parent, reach);
    }

    private void MarkAttribute(HtmlElement element, string name, string? before, string? after)
    {
        if (IsAllDirty)
            return;
        SelectorFeatures features = _rules!.Features;
        if (features.IsState(name) || StateAttributes.Contains(name))
            MarkDirty(element);
        else if (LegacyHints.InnerAttributes.Contains(name))
            _forced.Add(element);
        else if (HintAttributes.Contains(name))
            _dirty.Add(element);
        if (element is { LocalName: "source", ParentElement: { } picture })
            MarkPicture(picture);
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
        SelectorFeatures features = _rules!.Features;
        foreach (HtmlElement parent in _regrouped)
        {
            if (_forced.Contains(parent))
                continue;
            foreach (HtmlElement child in Context.ChildrenOf(parent))
            {
                _reaches.Clear();
                features.OfSiblings.Collect(child, Context, _reaches);
                foreach (Reach reach in _reaches)
                    Mark(child, reach);
            }
        }
        foreach ((HasList list, HashSet<HtmlElement>? places) in _asked)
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
        foreach ((HtmlElement root, HashSet<SimpleSelector[]> subjects) in _searched)
        {
            if (_forced.Contains(root))
                continue;
            foreach (HtmlElement element in Context.DescendantsOf(root))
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
    }

    // An answer can only have turned for the elements around a changed one, and for those before them where an argument
    // starts at a sibling.
    private void AskAround(HasList list, HashSet<HtmlElement> places)
    {
        var asked = new HashSet<HtmlElement>(ReferenceEqualityComparer.Instance);
        foreach (HtmlElement place in places)
        {
            // A child of it may be the one that came or went.
            if (list.LeadsToSiblings)
                foreach (HtmlElement child in Context.ChildrenOf(place))
                    if (asked.Add(child))
                        AskAgain(list, child);
            for (HtmlElement? element = place; element is not null && asked.Add(element); element = element.ParentElement)
            {
                Context.Meter?.Step(1);
                AskAgain(list, element);
                if (list.LeadsToSiblings)
                    for (HtmlElement? e = Context.PreviousOf(element); e is not null; e = Context.PreviousOf(e))
                        AskAgain(list, e);
            }
        }
    }

    private void AskAgain(HasList list, HtmlElement element)
    {
        if (_hasAnswers.Find(list.Selectors, element) is not { } answer)
            return;
        bool holds = SelectorMatcher.Ask(list.Selectors, element, Context);
        if (holds == answer.Holds)
            return;
        Mark(element, list.Reach);
        answer.Holds = holds;
    }

    // The elements around those to style again: a restyle goes down through them alone.
    private HashSet<HtmlElement> AroundChanged()
    {
        var around = new HashSet<HtmlElement>(ReferenceEqualityComparer.Instance);
        void Add(HashSet<HtmlElement> elements)
        {
            foreach (HtmlElement element in elements)
                for (HtmlElement? e = element.ParentElement; e is not null && around.Add(e); e = e.ParentElement)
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
    // that was put elsewhere since touched its new parent.
    internal void Touch(HtmlElement? element)
    {
        if (_touched is null)
            return;
        for (; element is not null && _touched.Add(element); element = element.ParentElement)
            Context.Meter?.Step(1);
    }

    // Whether the boxes of an element's pseudo-elements may be others while its own style stands; the styles they still have
    // are kept.
    private bool MovesPseudos(HtmlElement element, ElementStyle old, ElementStyle now)
    {
        if (_motion is not null)
            return true;
        if (
            old.HasBefore == false && Appears(CssPseudoElement.Before, ref now.HasBefore)
            || old.HasAfter == false && Appears(CssPseudoElement.After, ref now.HasAfter)
        )
            return true;
        if (old.Pseudo is null)
            return false;
        bool moves = false;
        foreach ((CssPseudoElement pseudo, ComputedStyle before) in old.Pseudo)
        {
            ComputedStyle after = ComputePseudo(element, pseudo, now, before: null);
            bool isSame = !PassesOn(before, after) && IsSame(before, after);
            moves |= !isSame;
            (now.Pseudo ??= [])[pseudo] = isSame ? before : after;
        }
        return moves;

        bool Appears(CssPseudoElement pseudo, ref bool? generates) =>
            _rules!.Keyframes.Count > 0 || BeginsToGenerate(element, pseudo, now.Style, ref generates);
    }

    // Whether what is inside an element can tell its new style from its old one.
    private bool PassesOn(ComputedStyle before, ComputedStyle after)
    {
        if (ReferenceEquals(before, after))
            return false;
        if (
            before.Lengths != after.Lengths
            || before.BlockifiesChildren != after.BlockifiesChildren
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
            || before.HasOwnMarginTop != after.HasOwnMarginTop
            || before.HasOwnMarginBottom != after.HasOwnMarginBottom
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

    private bool SameCustom(ComputedStyle before, ComputedStyle after)
    {
        if (ReferenceEquals(before.CustomProperties, after.CustomProperties))
            return true;
        if (before.CustomProperties.Count != after.CustomProperties.Count)
            return false;
        Context.Meter?.Step(before.CustomProperties.Count);
        foreach ((string name, CustomValue value) in before.CustomProperties)
            if (
                !after.CustomProperties.TryGetValue(name, out CustomValue? now)
                || value.Length != now.Length
                || !SameTokens(value.Values, now.Values)
            )
                return false;
        return true;
    }

    // Blocks nest no deeper than the parser lets them.
    private bool SameTokens(IReadOnlyList<CssComponentValue> before, IReadOnlyList<CssComponentValue> after)
    {
        if (ReferenceEquals(before, after))
            return true;
        if (before.Count != after.Count)
            return false;
        Context.Meter?.Step(before.Count);
        for (int i = 0; i < before.Count; i++)
        {
            bool same =
                ReferenceEquals(before[i], after[i])
                || (before[i], after[i]) switch
                {
                    (CssToken a, CssToken b) => (a.Kind, a.Value, a.Unit, a.IsInteger, a.HasSign, a.IsIdHash)
                        == (b.Kind, b.Value, b.Unit, b.IsInteger, b.HasSign, b.IsIdHash)
                        && a.NumericValue.Equals(b.NumericValue),
                    (CssFunction a, CssFunction b) => a.Name == b.Name && SameTokens(a.Arguments, b.Arguments),
                    (CssSimpleBlock a, CssSimpleBlock b) => a.Opening == b.Opening && SameTokens(a.Contents, b.Contents),
                    _ => false,
                };
            if (!same)
                return false;
        }
        return true;
    }
}
