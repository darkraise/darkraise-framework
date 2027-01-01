using Darkraise.Css.Selectors;
using Darkraise.Text.Html.Core;

namespace Darkraise.Css.Cascade;

[Flags]
internal enum PointerStates : ushort
{
    None = 0,
    Hover = 1,
    Active = 2,
    Focus = 4,
    FocusVisible = 8,
    FocusWithin = 16,
    Target = 32,

    // What a form control's value decides: its validity, its range, whether its placeholder shows.
    Field = 64,

    // Whether a custom element has its class and what states that gave it, and whether an element is in the top layer.
    Own = 128,

    // What the attributes of an element or of one around it say, whichever pseudo-class asks.
    Attribute = 256,
}

/// <summary>
/// What the selectors of a rule set ask of an element and of what is around it, each with the elements whose styles a change
/// of it can reach. A change none of them can tell apart restyles nothing.
/// </summary>
internal sealed class SelectorFeatures
{
    // Past it a state counts as read on every element.
    private const int MaxCompounds = 1 << 14;

    // The same for a compound that takes this many simple selectors to try, those of the rule it is nested in included.
    private const int MaxCompoundSize = 32;

    private readonly StringComparer _names;
    private readonly Dictionary<string, ReachSet> _ids;
    private readonly Dictionary<string, ReachSet> _classes;
    private readonly Dictionary<string, ReachSet>.AlternateLookup<ReadOnlySpan<char>> _classLookup;
    private readonly Dictionary<string, ReachSet> _attributes = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _stateAttributes = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<PointerStates, SubjectIndex<(Reach Reach, HasList? Has)>> _states = [];
    private int _stateCompounds;
    private readonly Dictionary<ComplexSelector[], HasList> _has = new(ReferenceEqualityComparer.Instance);
    private readonly HashSet<(SimpleSelector[], HasList?)> _outsideKnown = [];
    private PointerStates _anywhere;

    // The lists walked already, each for one reach: the rules nested in one all name it.
    private readonly HashSet<(ComplexSelector[], Reach, HasList?, SimpleSelector[]?)> _walked = [];

    // Names compares ids and classes.
    internal SelectorFeatures(StringComparer names)
    {
        _names = names;
        _ids = new(names);
        _classes = new(names);
        _classLookup = _classes.GetAlternateLookup<ReadOnlySpan<char>>();
        OfSiblings = new(names);
        OfEmpty = new(names);
        HasSubjects = new(names);
    }

    // A sibling combinator or a position among siblings is asked for somewhere.
    internal bool UsesSiblings { get; private set; }

    // The compounds an element matches by which siblings it has, and those it matches by having no content.
    internal SubjectIndex<Reach> OfSiblings { get; }

    internal SubjectIndex<Reach> OfEmpty { get; }

    // The :has() lists by what an element that comes or goes has to match to turn their answer.
    internal SubjectIndex<HasList> HasSubjects { get; }

    // Those that any element that comes or goes can turn, any text, and a state that no name tells.
    internal HashSet<HasList> HasOfSiblings { get; } = new(ReferenceEqualityComparer.Instance);

    internal HashSet<HasList> HasOfText { get; } = new(ReferenceEqualityComparer.Instance);

    internal HashSet<HasList> HasOfStates { get; } = new(ReferenceEqualityComparer.Instance);

    // What the selectors ask of elements outside of their tree, a compound each: of its host and what is around that, of what its
    // slots show and of parts, or where it is wide of any element there. Those outside have features of their own (AddOutside).
    internal HashSet<(SimpleSelector[] Compound, HasList? Has, bool IsWide)> Outside { get; } = [];

    internal bool HasLists => _has.Count > 0;

    internal bool HasList(ComplexSelector[] list) => _has.ContainsKey(list);

    // Whether each :has() these ask for is one of the others' too.
    internal bool HasNoListBut(SelectorFeatures others) => _has.Keys.All(others.HasList);

    internal void Add(ComplexSelector selector) => Walk(selector, null, null, null);

    // What a match of a compound turns is inside the element it reads, or what is around that: slots and hosts show it there.
    internal void AddOutside(SimpleSelector[] compound, HasList? has)
    {
        if (_outsideKnown.Add((compound, has)))
            Walk(compound, compound, new Reach(ReachKind.Below, []), has, followsSibling: false);
    }

    // Whether a compound asks nothing of what is around the host, the slotted element or the part itself.
    private static bool IsNear(SimpleSelector[] compound) => Array.TrueForAll(compound, IsNear);

    private static bool IsNear(SimpleSelector simple) =>
        simple switch
        {
            TypeSelector
            or IdSelector
            or ClassSelector
            or AttributeSelector
            or PseudoClassSelector
            or StateSelector
            or PartSelector => true,
            LogicalSelector { Kind: not LogicalKind.Has } list => Array.TrueForAll(list.Selectors, IsOneNear),
            NestingSelector nesting => nesting.Parent is not { } parent || Array.TrueForAll(parent, IsOneNear),
            NthSelector nth => nth.Of is null,
            _ => false,
        };

    private static bool IsOneNear(ComplexSelector selector) => selector.Compounds is [var compound] && IsNear(compound);

    // Whether a pseudo-class reads the attribute: which elements it then matches is not told.
    internal bool IsState(string attribute) => _stateAttributes.Contains(attribute);

    internal ReachSet? OfAttribute(string name) => _attributes.GetValueOrDefault(name);

    internal ReachSet? OfId(string? id) => id is null ? null : _ids.GetValueOrDefault(id);

    // What the classes reach that one of two class attributes has and the other has not.
    internal void CollectClasses(string? before, string? after, List<ReachSet> into)
    {
        if (_classes.Count == 0)
            return;
        AddMissing(before, after, into);
        AddMissing(after, before, into);
    }

    private void AddMissing(string? classes, string? others, List<ReachSet> into)
    {
        ReadOnlySpan<char> rest = classes;
        HashSet<string>? there = null;
        while (ClassSelector.TryNextWord(ref rest, out ReadOnlySpan<char> word))
        {
            if (!_classLookup.TryGetValue(word, out string? name, out ReachSet? reach))
                continue;
            if (there is null)
            {
                there = new(_names);
                ReadOnlySpan<char> other = others;
                while (ClassSelector.TryNextWord(ref other, out ReadOnlySpan<char> known))
                    if (_classLookup.TryGetValue(known, out string? known2, out _))
                        there.Add(known2);
            }
            if (there.Add(name))
                into.Add(reach);
        }
    }

    // Whether any selector asks for one of the states.
    internal bool Reads(PointerStates states) => (_anywhere & states) != 0 || EachOf(states).Any(_states.ContainsKey);

    internal bool ReadsAnywhere(PointerStates states) => (_anywhere & states) != 0;

    // Adds what a change of one of the states of an element reaches, for the compounds the element may match.
    internal void CollectStates(
        HtmlElement element,
        PointerStates states,
        SelectorContext context,
        HashSet<(Reach Reach, HasList? Has)> into
    )
    {
        if (_states.Count == 0)
            return;
        foreach (PointerStates state in EachOf(states))
            if (_states.TryGetValue(state, out SubjectIndex<(Reach, HasList?)>? compounds))
                compounds.Collect(element, context, into);
    }

    private static IEnumerable<PointerStates> EachOf(PointerStates states)
    {
        for (int rest = (int)states; rest != 0; rest &= rest - 1)
            yield return (PointerStates)(rest & -rest);
    }

    // Outer is what a match of the whole selector reaches when it is an argument, has the :has() it is one of, and holder a
    // compound that the element it matches has to match as well.
    private void Walk(ComplexSelector selector, Reach? outer, HasList? has, SimpleSelector[]? holder)
    {
        int last = selector.Compounds.Length - 1;
        for (int i = 0; i <= last; i++)
        {
            SimpleSelector[] compound = selector.Compounds[i];
            if (compound is [AnchorSelector])
                continue;
            if (i > 0 && selector.Combinators[i - 1] >= Combinator.Slotted)
            {
                AddOut(compound, has, isContext: false);
                continue;
            }
            bool followsSibling = i > 0 && IsSibling(selector.Combinators[i - 1]);
            SimpleSelector[] filter = i == last && holder is not null && !SelectorSubject.IsTelling(compound) ? holder : compound;
            ReachKind kind = KindOf(selector, i);
            // No name here tells what ::slotted() and ::part() reach.
            SimpleSelector[] subject =
                i == last ? filter
                : selector.IsAcrossTrees ? []
                : selector.Compounds[^1];
            if (i != last && holder is not null && !SelectorSubject.IsTelling(subject))
                subject = holder;
            if (outer is { } around)
            {
                if (around.Kind != ReachKind.Self)
                    subject = around.Subject;
                kind = Reach.Then(kind, around.Kind);
            }
            Walk(compound, filter, new Reach(kind, subject), has, followsSibling);
        }
    }

    // Where the elements are that the selector matches, from one that matches one of its compounds.
    private static ReachKind KindOf(ComplexSelector selector, int compound)
    {
        int last = selector.Compounds.Length - 1;
        if (compound == last)
            return ReachKind.Self;
        bool isBeside = IsSibling(selector.Combinators[compound]);
        if (!selector.IsAcrossTrees && (isBeside || selector.Combinators[compound] == Combinator.Child))
        {
            int next = compound + 1;
            while (next < last && IsSibling(selector.Combinators[next]))
                next++;
            if (next == last)
                return isBeside ? ReachKind.Siblings : ReachKind.Children;
        }
        return isBeside ? ReachKind.Around : ReachKind.Below;
    }

    private void Walk(SimpleSelector[] compound, SimpleSelector[] filter, Reach reach, HasList? has, bool followsSibling)
    {
        UsesSiblings |= followsSibling;
        PointerStates states = PointerStates.None;
        bool ofSiblings = followsSibling;
        bool isEmpty = false;
        foreach (SimpleSelector simple in compound)
            switch (simple)
            {
                // What part an element is, its own attribute says.
                case TypeSelector or AnchorSelector or PartSelector:
                    break;
                case IdSelector id:
                    Add(_ids, id.Id, reach, has);
                    break;
                case ClassSelector cls:
                    Add(_classes, cls.Name, reach, has);
                    break;
                case AttributeSelector attribute:
                    Add(_attributes, attribute.Name, reach, has);
                    break;
                case PseudoClassSelector pseudo:
                    PointerStates state = StateOf(pseudo.Kind);
                    states |= state;
                    if (
                        pseudo.Kind == PseudoClass.Modal
                        || state is PointerStates.None or PointerStates.Field && !IsFixed(pseudo.Kind)
                    )
                        states |= PointerStates.Attribute;
                    _stateAttributes.UnionWith(FormStates.AttributesOf(pseudo.Kind));
                    isEmpty |= pseudo.Kind == PseudoClass.Empty;
                    ofSiblings |= IsPosition(pseudo.Kind);
                    if (has is not null && !IsFixed(pseudo.Kind))
                        HasOfStates.Add(has);
                    break;
                case LogicalSelector { Kind: LogicalKind.Has } list when has is null:
                    WalkHas(list.Selectors, reach);
                    break;
                case LogicalSelector list:
                    // One inside another, through the rule around: its answers are kept as well.
                    if (list.Kind == LogicalKind.Has)
                        WalkHas(list.Selectors, null);
                    WalkList(list.Selectors, reach, has, filter);
                    break;
                case NestingSelector nesting:
                    if (nesting.Parent is { } parent)
                        WalkList(parent, reach, has, filter);
                    break;
                case NthSelector nth:
                    ofSiblings = true;
                    if (nth.Of is { } of)
                    {
                        UsesSiblings = true;
                        WalkList(
                            of,
                            new Reach(
                                Reach.Then(ReachKind.Siblings, reach.Kind),
                                reach.Kind == ReachKind.Self ? filter : reach.Subject
                            ),
                            has,
                            null
                        );
                    }
                    break;
                // The nearest attribute may be outside of the tree.
                case LanguageSelector:
                    AddState("lang", has);
                    states |= PointerStates.Attribute;
                    AddOut([simple], has, isContext: false);
                    break;
                case DirectionSelector:
                    AddState("dir", has);
                    states |= PointerStates.Attribute;
                    AddOut([simple], has, isContext: false);
                    break;
                case StateSelector:
                    states |= PointerStates.Own;
                    if (has is not null)
                        HasOfStates.Add(has);
                    break;
                case HostSelector host:
                    foreach (ComplexSelector asked in host.Argument ?? [])
                        AddOut(asked.Compounds[^1], has, host.IsContext);
                    break;
                // One this does not know may ask for anything.
                default:
                    UsesSiblings = ofSiblings = isEmpty = true;
                    if (has is not null)
                        HasOfStates.Add(has);
                    break;
            }
        if (has is not null)
        {
            if (ofSiblings || isEmpty)
                HasOfSiblings.Add(has);
            if (isEmpty)
                HasOfText.Add(has);
        }
        else
        {
            if (ofSiblings)
                OfSiblings.Add(filter, reach);
            if (isEmpty)
                OfEmpty.Add(filter, reach);
        }
        AddStates(states, filter, reach, has);
    }

    private void AddOut(SimpleSelector[] compound, HasList? has, bool isContext)
    {
        if (compound.Length > 0)
            Outside.Add((compound, has, isContext || has is not null || !IsNear(compound)));
    }

    private void WalkList(ComplexSelector[] selectors, Reach reach, HasList? has, SimpleSelector[]? holder)
    {
        if (!_walked.Add((selectors, reach, has, holder)))
            return;
        foreach (ComplexSelector selector in selectors)
        {
            if (has is not null && selector.Compounds.Length > 1)
                has.ReachesOut = true;
            Walk(selector, reach, has, holder);
        }
    }

    private void WalkHas(ComplexSelector[] selectors, Reach? reach)
    {
        bool isNew = !_has.TryGetValue(selectors, out HasList? list);
        if (isNew)
            _has[selectors] = list = new HasList(selectors);
        if (reach is { } own)
            list!.Reach.Add(own);
        if (!isNew)
            return;
        foreach (ComplexSelector selector in selectors)
        {
            list!.LeadsToSiblings |= IsSibling(selector.Combinators[0]);
            if (Array.Exists(selector.Combinators, IsSibling))
                HasOfSiblings.Add(list);
            SimpleSelector[] subject = selector.Compounds[^1];
            HasSubjects.Add(subject, list);
            Walk(selector, null, list, null);
        }
    }

    private void AddState(string attribute, HasList? has)
    {
        _stateAttributes.Add(attribute);
        if (has is not null)
            HasOfStates.Add(has);
    }

    private static void Add(Dictionary<string, ReachSet> names, string name, Reach reach, HasList? has)
    {
        if (!names.TryGetValue(name, out ReachSet? set))
            names[name] = set = new ReachSet();
        if (has is null)
            set.Add(reach);
        else
            set.Add(has);
    }

    private void AddStates(PointerStates states, SimpleSelector[] compound, Reach reach, HasList? has)
    {
        states &= ~_anywhere;
        if (states == PointerStates.None)
            return;
        if (_stateCompounds >= MaxCompounds || compound.Sum(simple => simple.Size) > MaxCompoundSize)
        {
            _anywhere |= states;
            if (has is not null)
                HasOfStates.Add(has);
            return;
        }
        foreach (PointerStates state in EachOf(states))
        {
            if (!_states.TryGetValue(state, out SubjectIndex<(Reach, HasList?)>? compounds))
                _states[state] = compounds = new SubjectIndex<(Reach, HasList?)>(_names);
            compounds.Add(compound, (reach, has));
            _stateCompounds++;
        }
    }

    private static bool IsSibling(Combinator combinator) => combinator is Combinator.NextSibling or Combinator.SubsequentSibling;

    // What no change of the document or of a state turns by itself.
    private static bool IsFixed(PseudoClass kind) =>
        kind is PseudoClass.Root or PseudoClass.Scope or PseudoClass.Visited or PseudoClass.Empty || IsPosition(kind);

    private static bool IsPosition(PseudoClass kind) =>
        kind
            is PseudoClass.FirstChild
                or PseudoClass.LastChild
                or PseudoClass.OnlyChild
                or PseudoClass.FirstOfType
                or PseudoClass.LastOfType
                or PseudoClass.OnlyOfType;

    private static PointerStates StateOf(PseudoClass kind) =>
        kind switch
        {
            PseudoClass.Hover => PointerStates.Hover,
            PseudoClass.Active => PointerStates.Active,
            PseudoClass.Focus => PointerStates.Focus,
            PseudoClass.FocusVisible => PointerStates.FocusVisible,
            PseudoClass.FocusWithin => PointerStates.FocusWithin,
            PseudoClass.Target => PointerStates.Target,
            PseudoClass.Defined or PseudoClass.PopoverOpen or PseudoClass.Modal => PointerStates.Own,
            PseudoClass.Indeterminate
            or PseudoClass.PlaceholderShown
            or PseudoClass.Valid
            or PseudoClass.Invalid
            or PseudoClass.UserValid
            or PseudoClass.UserInvalid
            or PseudoClass.InRange
            or PseudoClass.OutOfRange
            or PseudoClass.Default => PointerStates.Field,
            _ => PointerStates.None,
        };
}
