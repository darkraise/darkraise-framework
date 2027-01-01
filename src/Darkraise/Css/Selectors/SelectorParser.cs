using System.Text;
using Darkraise.Css.Cascade;

namespace Darkraise.Css.Selectors;

/// <summary>
/// Selectors Level 4's selector lists over component values, with CSS Nesting's <c>&amp;</c> and relative nested
/// selectors; what it accepts and refuses is Chrome 150's, within D3's set. A result of null is an invalid selector.
/// </summary>
internal sealed class SelectorParser
{
    // :is(), :where(), :not(), :has() and nth-*( of …) inside each other.
    internal const int MaxNesting = 32;

    // Simple selectors in one complex selector, counted through argument lists and nesting selectors: it bounds the
    // matcher's work per element and its recursion, and a nesting selector that doubles per rule level.
    internal const int MaxSize = 512;

    private enum ListMode
    {
        Unforgiving,
        Forgiving,
        Relative,
    }

    private readonly NestingSelector _nesting;
    private bool _sawNesting;
    private int _hasDepth;

    // Scratch lists by argument-list depth, and one type selector per name: a list of half a million selectors then
    // allocates little more than the selectors themselves.
    private readonly List<List<SimpleSelector[]>> _compounds = [];
    private readonly List<List<Combinator>> _combinators = [];
    private readonly List<List<SimpleSelector>> _simples = [];
    private readonly Dictionary<(string, NamespacePrefix), TypeSelector> _types = [];

    private SelectorParser(NestingSelector? parent) => _nesting = parent ?? NestingSelector.TopLevel;

    // A style rule's selector list; parent is the enclosing style rule's nesting selector for a nested rule, else null.
    internal static ComplexSelector[]? Parse(IReadOnlyList<CssComponentValue> values, NestingSelector? parent) =>
        new SelectorParser(parent).ParseList(values, 0, values.Count, ListMode.Unforgiving, depth: 0, topLevel: true);

    private bool InNestedRule => _nesting.Parent is not null;

    private ComplexSelector[]? ParseList(
        IReadOnlyList<CssComponentValue> values,
        int start,
        int end,
        ListMode mode,
        int depth,
        bool topLevel
    )
    {
        var result = new List<ComplexSelector>();
        int size = 0;
        int itemStart = start;
        for (int i = start; i <= end; i++)
        {
            if (i < end && values[i] is not CssToken { Kind: CssTokenKind.Comma })
                continue;
            ComplexSelector? item = ParseComplex(values, itemStart, i, mode, depth, topLevel);
            if (item is { SelectsElements: false } && !topLevel)
                item = null;
            if (item is not null)
                result.Add(item);
            else if (mode != ListMode.Forgiving)
                return null;
            // An argument list this large makes its selector too large: stop before building the rest of it.
            if (!topLevel && (size += item?.Size ?? 0) >= MaxSize)
                return null;
            itemStart = i + 1;
        }
        return [.. result];
    }

    private ComplexSelector? ParseComplex(
        IReadOnlyList<CssComponentValue> values,
        int start,
        int end,
        ListMode mode,
        int depth,
        bool topLevel
    )
    {
        while (start < end && IsWhitespace(values[start]))
            start++;
        while (end > start && IsWhitespace(values[end - 1]))
            end--;
        if (start == end)
            return null;
        if (topLevel)
            (_sawNesting, _reached) = (false, null);

        List<SimpleSelector[]> compounds = Scratch(_compounds, depth);
        List<Combinator> combinators = Scratch(_combinators, depth);
        int i = start;
        bool absolutize = topLevel && InNestedRule;
        if (TryCombinator(values, ref i, end) is { } leading)
        {
            if (mode == ListMode.Relative)
                compounds.Add([AnchorSelector.Instance]);
            else if (absolutize)
            {
                compounds.Add([_nesting]);
                absolutize = false;
            }
            else
                return null;
            combinators.Add(leading);
        }
        else if (mode == ListMode.Relative)
        {
            compounds.Add([AnchorSelector.Instance]);
            combinators.Add(Combinator.Descendant);
        }

        PseudoTail? tail;
        int size = 0;
        while (true)
        {
            SimpleSelector[]? compound = ParseCompound(values, ref i, end, depth, out tail);
            if (compound is null)
                return null;
            compounds.Add(compound);
            if ((size += compound.Sum(simple => simple.Size)) > MaxSize)
                return null;
            if (_reached is { } reached)
            {
                // What ::slotted() or ::part() reaches is a compound of its own behind the one before it.
                compounds.Add(reached.Compound);
                combinators.Add(reached.By);
                if ((size += reached.Compound.Sum(simple => simple.Size)) > MaxSize)
                    return null;
            }
            if (tail is not null || _reached is not null)
            {
                if (i != end)
                    return null;
                break;
            }
            bool whitespace = SkipWhitespace(values, ref i, end);
            if (i == end)
                break;
            if (TryCombinator(values, ref i, end) is { } combinator)
            {
                if (i == end)
                    return null;
                combinators.Add(combinator);
            }
            else if (whitespace)
                combinators.Add(Combinator.Descendant);
            else
                return null;
        }

        if (absolutize && !_sawNesting)
        {
            compounds.Insert(0, [_nesting]);
            combinators.Insert(0, Combinator.Descendant);
        }

        // `& x` under one parent selector P is `P x`: splicing P in keeps a deep nest of rules linear to match.
        if (InNestedRule && compounds[0] is [NestingSelector] && _nesting.Parent is [{ } single] && compounds.Count > 1)
        {
            compounds.RemoveAt(0);
            compounds.InsertRange(0, single.Compounds);
            combinators.InsertRange(0, single.Combinators);
        }

        var selector = new ComplexSelector(
            [.. compounds],
            combinators.Count == 0 ? [] : [.. combinators],
            tail?.Element ?? CssPseudoElement.None,
            tail?.Name
        );
        return selector.Size <= MaxSize ? selector : null;
    }

    private SimpleSelector[]? ParseCompound(
        IReadOnlyList<CssComponentValue> values,
        ref int i,
        int end,
        int depth,
        out PseudoTail? tail
    )
    {
        tail = null;
        List<SimpleSelector> simples = Scratch(_simples, depth);
        if (!TryParseTypeSelector(values, ref i, end, out TypeSelector? type))
            return null;
        if (type is not null)
            simples.Add(type);

        while (i < end)
        {
            if (simples.Count > MaxSize)
                return null;
            switch (values[i])
            {
                case CssToken { Kind: CssTokenKind.Hash } hash:
                    if (!hash.IsIdHash)
                        return null;
                    simples.Add(new IdSelector(hash.Value));
                    i++;
                    break;
                case CssToken { Kind: CssTokenKind.Delim, Value: "." }:
                    if (i + 1 >= end || values[i + 1] is not CssToken { Kind: CssTokenKind.Ident } className)
                        return null;
                    simples.Add(new ClassSelector(className.Value));
                    i += 2;
                    break;
                case CssToken { Kind: CssTokenKind.Delim, Value: "&" }:
                    simples.Add(_nesting);
                    _sawNesting = true;
                    i++;
                    break;
                case CssSimpleBlock { Opening: CssTokenKind.OpenBracket } block:
                    if (ParseAttribute(block.Contents) is not { } attribute)
                        return null;
                    simples.Add(attribute);
                    i++;
                    break;
                case CssToken { Kind: CssTokenKind.Colon }:
                    if (IsPseudoElement(values, i, end))
                        return TryParsePseudoElement(values, ref i, end, depth, isInner: false, out tail) ? [.. simples] : null;
                    if (ParsePseudoClass(values, ref i, end, depth) is not { } pseudo)
                        return null;
                    simples.Add(pseudo);
                    break;
                case CssToken { Kind: CssTokenKind.Ident }:
                case CssToken { Kind: CssTokenKind.Delim, Value: "*" or "|" }:
                    return null;
                default:
                    return simples.Count == 0 ? null : [.. simples];
            }
        }
        return simples.Count == 0 ? null : [.. simples];
    }

    private static bool IsPseudoElement(IReadOnlyList<CssComponentValue> values, int i, int end) =>
        At(values, i, end) is CssToken { Kind: CssTokenKind.Colon }
        && At(values, i + 1, end) switch
        {
            CssToken { Kind: CssTokenKind.Colon } => true,
            CssToken { Kind: CssTokenKind.Ident } name => PseudoElementOf(name.Value, legacy: true) != CssPseudoElement.None,
            _ => false,
        };

    private SimpleSelector? ParsePseudoClass(IReadOnlyList<CssComponentValue> values, ref int i, int end, int depth)
    {
        SimpleSelector? selector = At(values, i + 1, end) switch
        {
            CssToken { Kind: CssTokenKind.Ident } name when name.Value.Equals("host", StringComparison.OrdinalIgnoreCase) =>
                HostSelector.Plain,
            CssToken { Kind: CssTokenKind.Ident } name => PseudoClassOf(name.Value) is { } kind
                ? new PseudoClassSelector(kind, name.Value.ToLowerInvariant())
                : null,
            CssFunction function => ParseFunctional(function, depth),
            _ => null,
        };
        i += 2;
        return selector;
    }

    private sealed record PseudoTail(CssPseudoElement Element, string? Name);

    // What a ::slotted() or ::part() of the selector being read reaches, and how.
    private (SimpleSelector[] Compound, Combinator By)? _reached;

    // A pseudo-element and what may stand behind it: a state of a part or of one no element here has, and another
    // pseudo-element of a slotted element, a part or a ::before.
    private bool TryParsePseudoElement(
        IReadOnlyList<CssComponentValue> values,
        ref int i,
        int end,
        int depth,
        bool isInner,
        out PseudoTail? tail
    )
    {
        tail = null;
        bool legacy = At(values, i + 1, end) is not CssToken { Kind: CssTokenKind.Colon };
        CssComponentValue? named = At(values, legacy ? i + 1 : i + 2, end);
        i += legacy ? 2 : 3;
        if (named is CssFunction function)
        {
            string name = function.Name.ToLowerInvariant();
            if (name is "slotted" or "part" && isInner)
                return false;
            if (name == "slotted")
            {
                if (depth > 0 || ParseOneCompound(function.Arguments, depth) is not [{ Compounds: [var slotted] }])
                    return false;
                PseudoTail? inner = null;
                if (
                    IsPseudoElement(values, i, end) && !TryParsePseudoElement(values, ref i, end, depth, isInner: true, out inner)
                )
                    return false;
                (tail, _reached) = (inner, (slotted, Combinator.Slotted));
                return true;
            }
            if (name == "part")
            {
                if (depth > 0 || PartNames(function.Arguments) is not { } parts)
                    return false;
                var states = new List<SimpleSelector> { new PartSelector(parts) };
                while (i < end && states.Count < MaxSize && !IsPseudoElement(values, i, end))
                    if (
                        values[i] is not CssToken { Kind: CssTokenKind.Colon }
                        || ParsePseudoClass(values, ref i, end, depth) is not { } state
                        || !MayFollowPart(state)
                    )
                        return false;
                    else
                        states.Add(state);
                PseudoTail? inner = null;
                if (i < end && !TryParsePseudoElement(values, ref i, end, depth, isInner: true, out inner))
                    return false;
                (tail, _reached) = (inner, ([.. states], Combinator.Part));
                return true;
            }
            if (name == "highlight")
            {
                if (HighlightName(function.Arguments) is not { } highlight)
                    return false;
                tail = new PseudoTail(CssPseudoElement.Highlight, ComplexSelector.NameOfHighlight(highlight));
                return true;
            }
            if (!UndrawnFunctions.Contains(name) || function.Arguments.Count == 0)
                return false;
            return TryParseUndrawn(values, ref i, end, depth, CssComponentWriter.Write([function], 80), out tail);
        }
        if (named is not CssToken { Kind: CssTokenKind.Ident } element)
            return false;
        CssPseudoElement kind = PseudoElementOf(element.Value, legacy);
        string lower = element.Value.ToLowerInvariant();
        if (kind == CssPseudoElement.None)
            return false;
        if (kind == CssPseudoElement.Unsupported && lower is not ("first-line" or "first-letter"))
            return TryParseUndrawn(values, ref i, end, depth, lower, out tail);
        if (
            kind is CssPseudoElement.Before or CssPseudoElement.After
            && IsPseudoElement(values, i, end)
            && At(values, i + 2, end) is CssToken { Kind: CssTokenKind.Ident } marker
            && PseudoElementOf(marker.Value, legacy: false) == CssPseudoElement.Marker
        )
        {
            (kind, lower) = (CssPseudoElement.Unsupported, lower + "::marker");
            i += 3;
        }
        tail = new PseudoTail(kind, lower);
        return true;
    }

    private bool TryParseUndrawn(
        IReadOnlyList<CssComponentValue> values,
        ref int i,
        int end,
        int depth,
        string name,
        out PseudoTail? tail
    )
    {
        tail = null;
        var written = new StringBuilder(name);
        while (i < end)
        {
            if (values[i] is not CssToken { Kind: CssTokenKind.Colon } || IsPseudoElement(values, i, end))
                return false;
            if (ParsePseudoClass(values, ref i, end, depth) is not { } state)
                return false;
            state.Write(written);
        }
        tail = new PseudoTail(CssPseudoElement.Unsupported, written.ToString());
        return true;
    }

    // Nothing that tells where a part is in its tree, or what is in it.
    private static bool MayFollowPart(SimpleSelector state) =>
        state switch
        {
            PseudoClassSelector { Kind: var kind } => kind
                is not (
                    PseudoClass.Root
                    or PseudoClass.Scope
                    or PseudoClass.Empty
                    or (>= PseudoClass.FirstChild and <= PseudoClass.OnlyOfType)
                ),
            LogicalSelector logical => logical.Kind != LogicalKind.Has,
            NthSelector or HostSelector => false,
            _ => true,
        };

    private static string[]? PartNames(IReadOnlyList<CssComponentValue> arguments)
    {
        var names = new List<string>();
        foreach (CssComponentValue argument in arguments)
            if (argument is CssToken { Kind: CssTokenKind.Ident } name)
                names.Add(name.Value);
            else if (!IsWhitespace(argument))
                return null;
        return names.Count == 0 ? null : [.. names];
    }

    // The argument of :host() and its kin: one compound selector.
    private ComplexSelector[]? ParseOneCompound(IReadOnlyList<CssComponentValue> arguments, int depth) =>
        depth + 1 <= MaxNesting
        && ParseList(arguments, 0, arguments.Count, ListMode.Unforgiving, depth + 1, topLevel: false)
            is [{ Combinators.Length: 0 }]
                and var list
            ? list
            : null;

    // An optional type or universal selector with its namespace prefix: false when one is malformed, a null type when
    // none is there.
    private bool TryParseTypeSelector(IReadOnlyList<CssComponentValue> values, ref int i, int end, out TypeSelector? type)
    {
        type = null;
        var prefix = NamespacePrefix.Default;
        if (At(values, i, end) is CssToken { Kind: CssTokenKind.Delim, Value: "|" })
        {
            prefix = NamespacePrefix.None;
            i++;
        }
        else if (At(values, i + 1, end) is CssToken { Kind: CssTokenKind.Delim, Value: "|" })
        {
            // A named prefix needs an @namespace rule, which D3 leaves out.
            if (values[i] is CssToken { Kind: CssTokenKind.Ident })
                return false;
            if (values[i] is CssToken { Kind: CssTokenKind.Delim, Value: "*" })
            {
                prefix = NamespacePrefix.Any;
                i += 2;
            }
        }

        switch (At(values, i, end))
        {
            case CssToken { Kind: CssTokenKind.Ident } name:
                string localName = name.Value.ToLowerInvariant();
                if (!_types.TryGetValue((name.Value, prefix), out type))
                    _types[(name.Value, prefix)] = type = new TypeSelector(localName, prefix, name.Value);
                i++;
                return true;
            case CssToken { Kind: CssTokenKind.Delim, Value: "*" }:
                type = prefix == NamespacePrefix.Default ? TypeSelector.Universal : new TypeSelector(null, prefix);
                i++;
                return true;
            default:
                return prefix == NamespacePrefix.Default;
        }
    }

    private static List<T> Scratch<T>(List<List<T>> pool, int depth)
    {
        while (pool.Count <= depth)
            pool.Add([]);
        List<T> list = pool[depth];
        list.Clear();
        return list;
    }

    private static AttributeSelector? ParseAttribute(IReadOnlyList<CssComponentValue> contents)
    {
        int end = contents.Count;
        int j = 0;
        SkipWhitespace(contents, ref j, end);
        var prefix = NamespacePrefix.Default;
        if (
            At(contents, j, end) is CssToken { Kind: CssTokenKind.Delim, Value: "*" }
            && At(contents, j + 1, end) is CssToken { Kind: CssTokenKind.Delim, Value: "|" }
        )
        {
            prefix = NamespacePrefix.Any;
            j += 2;
        }
        else if (At(contents, j, end) is CssToken { Kind: CssTokenKind.Delim, Value: "|" })
        {
            prefix = NamespacePrefix.None;
            j++;
        }
        if (At(contents, j, end) is not CssToken { Kind: CssTokenKind.Ident } name)
            return null;
        j++;
        if (
            At(contents, j, end) is CssToken { Kind: CssTokenKind.Delim, Value: "|" }
            && At(contents, j + 1, end) is CssToken { Kind: CssTokenKind.Ident }
        )
            return null;
        SkipWhitespace(contents, ref j, end);
        if (j == end)
            return new AttributeSelector(name.Value, prefix, AttributeOperator.Exists, "", caseInsensitive: false);

        AttributeOperator op;
        if (contents[j] is CssToken { Kind: CssTokenKind.Delim, Value: "=" })
        {
            op = AttributeOperator.Equals;
            j++;
        }
        else if (
            contents[j] is CssToken { Kind: CssTokenKind.Delim } first
            && At(contents, j + 1, end) is CssToken { Kind: CssTokenKind.Delim, Value: "=" }
        )
        {
            switch (first.Value)
            {
                case "~":
                    op = AttributeOperator.Includes;
                    break;
                case "|":
                    op = AttributeOperator.DashMatch;
                    break;
                case "^":
                    op = AttributeOperator.Prefix;
                    break;
                case "$":
                    op = AttributeOperator.Suffix;
                    break;
                case "*":
                    op = AttributeOperator.Substring;
                    break;
                default:
                    return null;
            }
            j += 2;
        }
        else
            return null;

        SkipWhitespace(contents, ref j, end);
        if (At(contents, j, end) is not CssToken { Kind: CssTokenKind.Ident or CssTokenKind.String } value)
            return null;
        j++;
        SkipWhitespace(contents, ref j, end);
        bool caseInsensitive = false;
        // Chrome 150 refuses the s flag of Selectors Level 4.
        if (
            At(contents, j, end) is CssToken { Kind: CssTokenKind.Ident } flag
            && flag.Value.Equals("i", StringComparison.OrdinalIgnoreCase)
        )
        {
            caseInsensitive = true;
            j++;
            SkipWhitespace(contents, ref j, end);
        }
        return j == end ? new AttributeSelector(name.Value, prefix, op, value.Value, caseInsensitive) : null;
    }

    private SimpleSelector? ParseFunctional(CssFunction function, int depth)
    {
        if (depth + 1 > MaxNesting)
            return null;
        IReadOnlyList<CssComponentValue> arguments = function.Arguments;
        switch (function.Name.ToLowerInvariant())
        {
            case "is":
            case "where":
            {
                ComplexSelector[]? list = ParseList(
                    arguments,
                    0,
                    arguments.Count,
                    ListMode.Forgiving,
                    depth + 1,
                    topLevel: false
                );
                LogicalKind kind = function.Name.Equals("is", StringComparison.OrdinalIgnoreCase)
                    ? LogicalKind.Is
                    : LogicalKind.Where;
                return list is null ? null : new LogicalSelector(kind, list);
            }
            case "not":
            {
                ComplexSelector[]? list = ParseList(
                    arguments,
                    0,
                    arguments.Count,
                    ListMode.Unforgiving,
                    depth + 1,
                    topLevel: false
                );
                return list is null ? null : new LogicalSelector(LogicalKind.Not, list);
            }
            case "has":
            {
                if (_hasDepth > 0)
                    return null;
                _hasDepth++;
                ComplexSelector[]? list = ParseList(arguments, 0, arguments.Count, ListMode.Relative, depth + 1, topLevel: false);
                _hasDepth--;
                return list is null ? null : new LogicalSelector(LogicalKind.Has, list);
            }
            case "host":
                return ParseOneCompound(arguments, depth) is { } host ? new HostSelector(host, isContext: false) : null;
            case "host-context":
                return ParseOneCompound(arguments, depth) is { } around ? new HostSelector(around, isContext: true) : null;
            // Chrome 150 takes one language, one direction and one state, each a name and not a string.
            case "lang":
                return OneName(arguments) is { } language ? new LanguageSelector(language) : null;
            case "dir":
                return OneName(arguments) is { } direction ? new DirectionSelector(direction) : null;
            case "state":
                return OneName(arguments) is { } state ? new StateSelector(state) : null;
            case "nth-child":
                return ParseNth(arguments, NthKind.Child, depth);
            case "nth-last-child":
                return ParseNth(arguments, NthKind.LastChild, depth);
            case "nth-of-type":
                return ParseNth(arguments, NthKind.OfType, depth);
            case "nth-last-of-type":
                return ParseNth(arguments, NthKind.LastOfType, depth);
            default:
                return null;
        }
    }

    private static string? OneName(IReadOnlyList<CssComponentValue> arguments)
    {
        int i = 0;
        SkipWhitespace(arguments, ref i, arguments.Count);
        if (At(arguments, i, arguments.Count) is not CssToken { Kind: CssTokenKind.Ident } name)
            return null;
        i++;
        SkipWhitespace(arguments, ref i, arguments.Count);
        return i == arguments.Count ? name.Value : null;
    }

    private NthSelector? ParseNth(IReadOnlyList<CssComponentValue> arguments, NthKind kind, int depth)
    {
        int end = arguments.Count;
        int i = 0;
        SkipWhitespace(arguments, ref i, end);
        if (!AnPlusB.TryParse(arguments, ref i, end, out int a, out int b))
            return null;
        bool whitespace = SkipWhitespace(arguments, ref i, end);
        if (i == end)
            return new NthSelector(kind, a, b, of: null);
        if (
            kind is not (NthKind.Child or NthKind.LastChild)
            || !whitespace
            // Chrome 150 reads `of` with its case and needs no whitespace after it.
            || arguments[i] is not CssToken { Kind: CssTokenKind.Ident, Value: "of" }
        )
            return null;
        ComplexSelector[]? list = ParseList(arguments, i + 1, end, ListMode.Unforgiving, depth + 1, topLevel: false);
        return list is null ? null : new NthSelector(kind, a, b, list);
    }

    private static PseudoClass? PseudoClassOf(string name) =>
        name.ToLowerInvariant() switch
        {
            "hover" => PseudoClass.Hover,
            "active" => PseudoClass.Active,
            "focus" => PseudoClass.Focus,
            "focus-visible" => PseudoClass.FocusVisible,
            "focus-within" => PseudoClass.FocusWithin,
            "checked" => PseudoClass.Checked,
            "indeterminate" => PseudoClass.Indeterminate,
            "modal" => PseudoClass.Modal,
            "popover-open" => PseudoClass.PopoverOpen,
            "disabled" => PseudoClass.Disabled,
            "enabled" => PseudoClass.Enabled,
            "placeholder-shown" => PseudoClass.PlaceholderShown,
            "required" => PseudoClass.Required,
            "optional" => PseudoClass.Optional,
            "valid" => PseudoClass.Valid,
            "invalid" => PseudoClass.Invalid,
            "user-valid" => PseudoClass.UserValid,
            "user-invalid" => PseudoClass.UserInvalid,
            "read-only" => PseudoClass.ReadOnly,
            "read-write" => PseudoClass.ReadWrite,
            "in-range" => PseudoClass.InRange,
            "out-of-range" => PseudoClass.OutOfRange,
            "default" => PseudoClass.Default,
            "open" => PseudoClass.Open,
            "link" => PseudoClass.Link,
            "any-link" or "-webkit-any-link" => PseudoClass.AnyLink,
            "visited" => PseudoClass.Visited,
            "target" => PseudoClass.Target,
            "root" => PseudoClass.Root,
            "scope" => PseudoClass.Scope,
            "empty" => PseudoClass.Empty,
            "defined" => PseudoClass.Defined,
            "first-child" => PseudoClass.FirstChild,
            "last-child" => PseudoClass.LastChild,
            "only-child" => PseudoClass.OnlyChild,
            "first-of-type" => PseudoClass.FirstOfType,
            "last-of-type" => PseudoClass.LastOfType,
            "only-of-type" => PseudoClass.OnlyOfType,
            "fullscreen"
            or "-webkit-full-screen"
            or "autofill"
            or "-webkit-autofill"
            or "picture-in-picture"
            or "active-view-transition"
            or "current"
            or "past"
            or "future" => PseudoClass.Never,
            _ => null,
        };

    // Chrome's pseudo-elements of what no page here has.
    private static readonly HashSet<string> UndrawnFunctions =
    [
        "cue",
        "picker",
        "scroll-button",
        "view-transition-group",
        "view-transition-image-pair",
        "view-transition-old",
        "view-transition-new",
    ];

    // The one identifier in the brackets of ::highlight(), or null.
    internal static string? HighlightName(IReadOnlyList<CssComponentValue> arguments)
    {
        string? name = null;
        foreach (CssComponentValue value in arguments)
            if (value is CssToken { Kind: CssTokenKind.Ident } ident && name is null)
                name = ident.Value;
            else if (value is not CssToken { Kind: CssTokenKind.Whitespace })
                return null;
        return name;
    }

    private static CssPseudoElement PseudoElementOf(string name, bool legacy)
    {
        string lower = name.ToLowerInvariant();
        if (legacy)
            return lower switch
            {
                "before" => CssPseudoElement.Before,
                "after" => CssPseudoElement.After,
                "first-letter" => CssPseudoElement.FirstLetter,
                "first-line" => CssPseudoElement.Unsupported,
                _ => CssPseudoElement.None,
            };
        return lower switch
        {
            "before" => CssPseudoElement.Before,
            "after" => CssPseudoElement.After,
            "marker" => CssPseudoElement.Marker,
            "placeholder" => CssPseudoElement.Placeholder,
            "selection" => CssPseudoElement.Selection,
            "backdrop" => CssPseudoElement.Backdrop,
            "file-selector-button" or "-webkit-file-upload-button" => CssPseudoElement.FileSelectorButton,
            "first-letter" => CssPseudoElement.FirstLetter,
            "first-line"
            or "cue"
            or "details-content"
            or "target-text"
            or "search-text"
            or "spelling-error"
            or "grammar-error"
            or "view-transition"
            or "column"
            or "checkmark"
            or "picker-icon"
            or "scroll-marker"
            or "scroll-marker-group" => CssPseudoElement.Unsupported,
            _ when lower.StartsWith("-webkit-", StringComparison.Ordinal) => CssPseudoElement.Unsupported,
            _ => CssPseudoElement.None,
        };
    }

    private static Combinator? TryCombinator(IReadOnlyList<CssComponentValue> values, ref int i, int end)
    {
        Combinator? combinator = At(values, i, end) switch
        {
            CssToken { Kind: CssTokenKind.Delim, Value: ">" } => Combinator.Child,
            CssToken { Kind: CssTokenKind.Delim, Value: "+" } => Combinator.NextSibling,
            CssToken { Kind: CssTokenKind.Delim, Value: "~" } => Combinator.SubsequentSibling,
            _ => null,
        };
        if (combinator is not null)
        {
            i++;
            SkipWhitespace(values, ref i, end);
        }
        return combinator;
    }

    private static CssComponentValue? At(IReadOnlyList<CssComponentValue> values, int i, int end) =>
        i >= 0 && i < end ? values[i] : null;

    internal static bool IsWhitespace(CssComponentValue value) => value is CssToken { Kind: CssTokenKind.Whitespace };

    internal static bool SkipWhitespace(IReadOnlyList<CssComponentValue> values, ref int i, int end)
    {
        int start = i;
        while (i < end && IsWhitespace(values[i]))
            i++;
        return i > start;
    }
}
