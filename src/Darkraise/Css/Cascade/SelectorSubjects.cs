using Darkraise.Css.Selectors;
using Darkraise.Text.Html.Core;

namespace Darkraise.Css.Cascade;

[Flags]
internal enum PointerStates : byte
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
}

/// <summary>
/// What the selectors of a rule set ask of an element: the ids and classes they name, and the compounds that hold a pointer
/// state. A change none of them can tell apart restyles nothing.
/// </summary>
internal sealed class SelectorSubjects
{
    // Past it a state counts as read on every element: asking each compound would cost more than the restyle it saves.
    private const int MaxCompounds = 256;

    // The same for a compound that takes this many simple selectors to try, those of the rule it is nested in included.
    private const int MaxCompoundSize = 32;

    private readonly HashSet<string> _ids;
    private readonly HashSet<string> _classes;
    private readonly HashSet<string>.AlternateLookup<ReadOnlySpan<char>> _classLookup;
    private readonly List<(PointerStates States, SimpleSelector[] Compound)> _compounds = [];
    private PointerStates _anywhere;

    internal SelectorSubjects(StringComparer names)
    {
        _ids = new(names);
        _classes = new(names);
        _classLookup = _classes.GetAlternateLookup<ReadOnlySpan<char>>();
    }

    internal void Add(SimpleSelector[] compound)
    {
        PointerStates states = PointerStates.None;
        foreach (SimpleSelector simple in compound)
            switch (simple)
            {
                case IdSelector id:
                    _ids.Add(id.Id);
                    break;
                case ClassSelector cls:
                    _classes.Add(cls.Name);
                    break;
                case PseudoClassSelector pseudo:
                    states |= StateOf(pseudo.Kind);
                    break;
            }
        states &= ~_anywhere;
        if (states == PointerStates.None)
            return;
        if (
            _compounds.Count == MaxCompounds
            || compound.Sum(simple => simple.Size) > MaxCompoundSize
            || !compound.Any(simple => IsLasting(simple) || simple is NestingSelector)
        )
            _anywhere |= states;
        else
            _compounds.Add((states, compound));
    }

    // Whether any selector asks for one of the states.
    internal bool Reads(PointerStates states) =>
        (_anywhere & states) != 0 || _compounds.Exists(compound => (compound.States & states) != 0);

    internal bool NamesId(string? id) => id is not null && _ids.Contains(id);

    // Whether a selector names a class that one of two class attributes has and the other has not.
    internal bool TellApart(string? before, string? after) =>
        _classes.Count > 0
        && (NamedIn(before), NamedIn(after)) switch
        {
            (null, null) => false,
            ({ } old, { } now) => !old.SetEquals(now),
            _ => true,
        };

    // Whether one of the states makes a difference to how a selector matches the element itself.
    internal bool ReadsState(HtmlElement element, PointerStates states, SelectorContext context)
    {
        if ((_anywhere & states) != 0)
            return true;
        foreach ((PointerStates read, SimpleSelector[] compound) in _compounds)
            if ((read & states) != 0 && Array.TrueForAll(compound, simple => MayMatch(simple, element, context)))
                return true;
        return false;
    }

    // The classes of an attribute that a selector names; null for none.
    private HashSet<string>? NamedIn(string? classes)
    {
        HashSet<string>? named = null;
        ReadOnlySpan<char> rest = classes;
        while (ClassSelector.TryNextWord(ref rest, out ReadOnlySpan<char> word))
            if (_classLookup.TryGetValue(word, out string? name))
                (named ??= new(StringComparer.Ordinal)).Add(name);
        return named;
    }

    private static bool MayMatch(SimpleSelector simple, HtmlElement element, SelectorContext context) =>
        simple is NestingSelector { Parent: { } parents }
            ? parents.Any(parent => parent.Compounds[^1].All(outer => !IsLasting(outer) || outer.Matches(element, context, null)))
            : !IsLasting(simple) || simple.Matches(element, context, null);

    // What holds for an element whatever state it is in; a change of it restyles the element by itself.
    private static bool IsLasting(SimpleSelector simple) =>
        simple is TypeSelector { LocalName: not null } or IdSelector or ClassSelector or AttributeSelector;

    private static PointerStates StateOf(PseudoClass kind) =>
        kind switch
        {
            PseudoClass.Hover => PointerStates.Hover,
            PseudoClass.Active => PointerStates.Active,
            PseudoClass.Focus => PointerStates.Focus,
            PseudoClass.FocusVisible => PointerStates.FocusVisible,
            PseudoClass.FocusWithin => PointerStates.FocusWithin,
            PseudoClass.Target => PointerStates.Target,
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
