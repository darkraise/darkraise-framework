using System.Runtime.CompilerServices;
using Darkraise.Css.Selectors;
using Darkraise.Text.Html.Core;

namespace Darkraise.Css.Cascade;

/// <summary>Where the elements are that a change of one element can make match a rule, or no longer match it.</summary>
internal enum ReachKind : byte
{
    // The element itself.
    Self,

    // Its children alone.
    Children,

    // Elements inside it.
    Below,

    // Its siblings alone.
    Siblings,

    // Its siblings and what is inside them.
    Around,
}

/// <summary>The elements a rule's match can change for: where they are, and the compound they have to match.</summary>
internal readonly record struct Reach(ReachKind Kind, SimpleSelector[] Subject)
{
    // Where the elements are that are somewhere from others which are somewhere from one.
    internal static ReachKind Then(ReachKind first, ReachKind second) =>
        (first, second) switch
        {
            (ReachKind.Self, _) => second,
            (_, ReachKind.Self) => first,
            (ReachKind.Children or ReachKind.Siblings, ReachKind.Siblings) => first,
            (ReachKind.Children or ReachKind.Below, _) => ReachKind.Below,
            _ => ReachKind.Around,
        };
}

/// <summary>All the elements a change of one name can reach.</summary>
internal sealed class ReachSet
{
    // Past it each element in reach counts: asking all the subjects would cost more than a restyle.
    internal const int MaxSubjects = 64;

    private readonly HashSet<SimpleSelector[]> _below = new(ReferenceEqualityComparer.Instance);
    private readonly HashSet<SimpleSelector[]> _around = new(ReferenceEqualityComparer.Instance);
    private readonly HashSet<SimpleSelector[]> _children = new(ReferenceEqualityComparer.Instance);
    private readonly HashSet<SimpleSelector[]> _siblings = new(ReferenceEqualityComparer.Instance);
    private readonly HashSet<HasList> _has = new(ReferenceEqualityComparer.Instance);

    internal bool Self { get; private set; }

    internal bool AllBelow { get; private set; }

    internal bool AllAround { get; private set; }

    internal IReadOnlyCollection<SimpleSelector[]> Below => _below;

    internal IReadOnlyCollection<SimpleSelector[]> Around => _around;

    internal IReadOnlyCollection<SimpleSelector[]> Children => _children;

    internal IReadOnlyCollection<SimpleSelector[]> Siblings => _siblings;

    // The :has() lists that ask for the name.
    internal IReadOnlyCollection<HasList> Has => _has;

    internal void Add(HasList list) => _has.Add(list);

    internal void Add(Reach reach)
    {
        switch (reach.Kind)
        {
            case ReachKind.Self:
                Self = true;
                break;
            case ReachKind.Children:
                AddNear(_children, reach.Subject);
                break;
            case ReachKind.Siblings:
                AddNear(_siblings, reach.Subject);
                break;
            case ReachKind.Below when !AllBelow:
                if (!SelectorSubject.IsTelling(reach.Subject) || _below.Add(reach.Subject) && _below.Count > MaxSubjects)
                    AllBelow = true;
                break;
            case ReachKind.Around when !AllAround:
                if (!SelectorSubject.IsTelling(reach.Subject) || _around.Add(reach.Subject) && _around.Count > MaxSubjects)
                    AllAround = true;
                break;
        }
    }

    // Adds one that an element of a few has to match; one that tells nothing stands for all, and so does one past the most.
    internal static void AddNear(HashSet<SimpleSelector[]> subjects, SimpleSelector[] subject)
    {
        if (subjects.Contains(SelectorSubject.Any))
            return;
        if (SelectorSubject.IsTelling(subject) && subjects.Count < MaxSubjects)
        {
            subjects.Add(subject);
            return;
        }
        subjects.Clear();
        subjects.Add(SelectorSubject.Any);
    }
}

/// <summary>The arguments of a <c>:has()</c>, with what a change of its answer for an element reaches.</summary>
internal sealed class HasList(ComplexSelector[] selectors)
{
    internal ComplexSelector[] Selectors { get; } = selectors;

    internal ReachSet Reach { get; } = new();

    // An argument starts with a sibling combinator: the elements before a changed one ask about it too.
    internal bool LeadsToSiblings { get; set; }

    // An argument holds a list whose selectors may match elements outside the one asked for: every answer can change.
    internal bool ReachesOut { get; set; }
}

/// <summary>
/// Compounds as a filter: what holds for an element whatever state it is in and whatever is around it. A change of that
/// restyles the element by itself.
/// </summary>
internal static class SelectorSubject
{
    // What any element matches.
    internal static readonly SimpleSelector[] Any = [];

    // Whether some elements can be told not to match.
    internal static bool IsTelling(SimpleSelector[] compound) => Array.Exists(compound, IsTelling);

    private static bool IsTelling(SimpleSelector simple) =>
        simple switch
        {
            NestingSelector { Parent: { } parents } => Array.TrueForAll(parents, parent => IsTelling(parent.Compounds[^1])),
            LogicalSelector { Kind: LogicalKind.Is or LogicalKind.Where } list => Array.TrueForAll(
                list.Selectors,
                selector => IsTelling(selector.Compounds[^1])
            ),
            _ => IsLasting(simple),
        };

    internal static bool MayMatch(SimpleSelector[] compound, HtmlElement element, SelectorContext context)
    {
        foreach (SimpleSelector simple in compound)
        {
            bool may = simple switch
            {
                NestingSelector { Parent: { } parents } => AnyMayMatch(parents, element, context),
                LogicalSelector { Kind: LogicalKind.Is or LogicalKind.Where } list => AnyMayMatch(
                    list.Selectors,
                    element,
                    context
                ),
                _ => !IsLasting(simple) || simple.Matches(element, context, null),
            };
            if (!may)
                return false;
        }
        return true;
    }

    private static bool AnyMayMatch(ComplexSelector[] selectors, HtmlElement element, SelectorContext context)
    {
        context.Meter?.Step(selectors.Length);
        foreach (ComplexSelector selector in selectors)
            if (MayMatch(selector.Compounds[^1], element, context))
                return true;
        return false;
    }

    private static bool IsLasting(SimpleSelector simple) =>
        simple is TypeSelector { LocalName: not null } or IdSelector or ClassSelector or AttributeSelector;
}

/// <summary>Values by a compound that an element has to match, found by the id, class or type the compound names.</summary>
internal sealed class SubjectIndex<T>(StringComparer names)
{
    private readonly Dictionary<string, List<(SimpleSelector[], T)>> _byId = new(names);
    private readonly Dictionary<string, List<(SimpleSelector[], T)>> _byClass = new(names);
    private readonly Dictionary<string, List<(SimpleSelector[], T)>> _byType = new(StringComparer.Ordinal);
    private readonly List<(SimpleSelector[], T)> _any = [];
    private readonly HashSet<(SimpleSelector[], T)> _known = [];

    internal bool IsEmpty => _known.Count == 0;

    internal void Add(SimpleSelector[] compound, T value)
    {
        if (!_known.Add((compound, value)))
            return;
        List<(SimpleSelector[], T)> bucket = _any;
        if (compound.OfType<IdSelector>().FirstOrDefault() is { } id)
            bucket = BucketOf(_byId, id.Id);
        else if (compound.OfType<ClassSelector>().FirstOrDefault() is { } cls)
            bucket = BucketOf(_byClass, cls.Name);
        else if (
            compound.OfType<TypeSelector>().FirstOrDefault(type => type.LocalName is not null) is { LocalName: { } name } type
        )
            // Other than an HTML element's, a foreign one's name can be written in another case.
            bucket = name.All(c => char.ToLowerInvariant(c) == c) && !name.Contains(':') ? BucketOf(_byType, name) : _any;
        bucket.Add((compound, value));
    }

    private static List<(SimpleSelector[], T)> BucketOf(Dictionary<string, List<(SimpleSelector[], T)>> buckets, string key)
    {
        if (!buckets.TryGetValue(key, out List<(SimpleSelector[], T)>? list))
            buckets[key] = list = [];
        return list;
    }

    // Adds the values whose compound the element may match.
    internal void Collect(HtmlElement element, SelectorContext context, HashSet<T> into)
    {
        Collect(_any, element, context, into);
        if (_byType.Count > 0 && _byType.TryGetValue(element.LocalName, out List<(SimpleSelector[], T)>? byType))
            Collect(byType, element, context, into);
        if (element.Foreign is { QualifiedName: var name } && _byType.Count > 0)
            foreach ((string type, List<(SimpleSelector[], T)> list) in _byType)
                if (name.EndsWith(type, StringComparison.OrdinalIgnoreCase))
                    Collect(list, element, context, into);
        if (_byId.Count > 0 && element.IdText is { } id && _byId.TryGetValue(id, out List<(SimpleSelector[], T)>? byId))
            Collect(byId, element, context, into);
        if (_byClass.Count == 0 || element.ClassText is not { } classes)
            return;
        Dictionary<string, List<(SimpleSelector[], T)>>.AlternateLookup<ReadOnlySpan<char>> lookup = _byClass.GetAlternateLookup<
            ReadOnlySpan<char>
        >();
        ReadOnlySpan<char> rest = classes;
        while (ClassSelector.TryNextWord(ref rest, out ReadOnlySpan<char> word))
            if (lookup.TryGetValue(word, out List<(SimpleSelector[], T)>? byClass))
                Collect(byClass, element, context, into);
    }

    private static void Collect(List<(SimpleSelector[], T)> list, HtmlElement element, SelectorContext context, HashSet<T> into)
    {
        context.Meter?.Step(list.Count);
        foreach ((SimpleSelector[] compound, T value) in list)
            if (!into.Contains(value) && SelectorSubject.MayMatch(compound, element, context))
                into.Add(value);
    }
}

/// <summary>
/// The answers <c>:has()</c> gave for the document as it was last styled. The engine asks again for those a change may have
/// turned, and restyles what an answer that did reaches.
/// </summary>
internal sealed class HasAnswers
{
    // Past it no more are kept, and any change that may turn one restyles the document.
    internal const int Max = 1 << 18;

    // What one takes, about, its place in the table included.
    internal const int Bytes = 96;

    private readonly Dictionary<HtmlElement, Answer> _answers = new(ReferenceEqualityComparer.Instance);

    internal int Count { get; private set; }

    internal bool IsCut { get; private set; }

    internal IEnumerable<HtmlElement> Elements => _answers.Keys;

    internal void Clear()
    {
        _answers.Clear();
        Count = 0;
        IsCut = false;
    }

    // Host is that of the tree whose sheet asks: trees with the same sheets share the list, and what each sees is another.
    internal Answer? Find(ComplexSelector[] list, HtmlElement element, HtmlElement? host)
    {
        Answer? answer = First(list, element);
        while (answer is not null && answer.Host != host)
            answer = answer.After(list);
        return answer;
    }

    // The first answer about the element that the list gave, for any tree.
    internal Answer? First(ComplexSelector[] list, HtmlElement element) =>
        _answers.GetValueOrDefault(element) is not { } answer ? null
        : ReferenceEquals(answer.List, list) ? answer
        : answer.After(list);

    internal void Keep(ComplexSelector[] list, HtmlElement element, HtmlElement? host, bool holds)
    {
        if (Count >= Max)
        {
            IsCut = true;
            return;
        }
        Count++;
        _answers[element] = new Answer(list, host, _answers.GetValueOrDefault(element)) { Holds = holds };
    }

    internal void Forget(HtmlElement element)
    {
        if (_answers.Count == 0 || !_answers.Remove(element, out Answer? answer))
            return;
        for (; answer is not null; answer = answer.Next)
            Count--;
    }

    // Lets go of the answers for the tree of a host, or for the document, whose lists its sheets have no more: nothing tells of a
    // change that turns one.
    internal void Forget(HtmlElement? host, Func<ComplexSelector[], bool> isKnown, ISelectorMeter? meter)
    {
        foreach (HtmlElement element in _answers.Keys.ToList())
        {
            Answer? kept = null;
            int gone = 0;
            for (Answer? answer = _answers[element]; answer is not null; answer = answer.Next)
            {
                meter?.Step(1);
                if (answer.Host == host && !isKnown(answer.List))
                    gone++;
                else
                    kept = new Answer(answer.List, answer.Host, kept) { Holds = answer.Holds };
            }
            if (gone == 0)
                continue;
            Count -= gone;
            if (kept is null)
                _answers.Remove(element);
            else
                _answers[element] = kept;
        }
    }

    internal sealed class Answer(ComplexSelector[] list, HtmlElement? host, Answer? next)
    {
        internal ComplexSelector[] List => list;

        internal HtmlElement? Host => host;

        internal Answer? Next => next;

        internal bool Holds { get; set; }

        internal Answer? After(ComplexSelector[] asked)
        {
            Answer? answer = next;
            while (answer is not null && !ReferenceEquals(answer.List, asked))
                answer = answer.Next;
            return answer;
        }
    }
}
