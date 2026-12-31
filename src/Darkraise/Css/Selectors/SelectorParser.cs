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
            if (item is not null && item.PseudoElement != CssPseudoElement.None && !topLevel)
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

        var pseudoElement = CssPseudoElement.None;
        string? pseudoElementName = null;
        int size = 0;
        while (true)
        {
            SimpleSelector[]? compound = ParseCompound(values, ref i, end, depth, out pseudoElement, out pseudoElementName);
            if (compound is null)
                return null;
            compounds.Add(compound);
            if ((size += compound.Sum(simple => simple.Size)) > MaxSize)
                return null;
            if (_reached is { } reached)
            {
                // ::slotted() or ::part(), which the elements it reaches are a compound of their own behind.
                _reached = null;
                compounds.Add(reached.Compound);
                combinators.Add(reached.By);
                if ((size += reached.Compound.Sum(simple => simple.Size)) > MaxSize)
                    return null;
            }
            if (pseudoElement != CssPseudoElement.None || combinators.Count > 0 && combinators[^1] >= Combinator.Slotted)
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
            pseudoElement,
            pseudoElementName
        );
        return selector.Size <= MaxSize ? selector : null;
    }

    private SimpleSelector[]? ParseCompound(
        IReadOnlyList<CssComponentValue> values,
        ref int i,
        int end,
        int depth,
        out CssPseudoElement pseudoElement,
        out string? pseudoElementName
    )
    {
        pseudoElement = CssPseudoElement.None;
        pseudoElementName = null;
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
                    if (i + 1 >= end)
                        return null;
                    if (values[i + 1] is CssToken { Kind: CssTokenKind.Colon })
                    {
                        if (i + 2 < end && values[i + 2] is CssFunction reach)
                        {
                            i += 3;
                            return ParseReach(reach, values, ref i, end, depth, ref pseudoElement, ref pseudoElementName)
                                ? [.. simples]
                                : null;
                        }
                        if (i + 2 >= end || values[i + 2] is not CssToken { Kind: CssTokenKind.Ident } element)
                            return null;
                        pseudoElement = PseudoElementOf(element.Value, legacy: false);
                        pseudoElementName = element.Value.ToLowerInvariant();
                        i += 3;
                        return pseudoElement == CssPseudoElement.None ? null : [.. simples];
                    }
                    if (values[i + 1] is CssToken { Kind: CssTokenKind.Ident } pseudo)
                    {
                        if (PseudoElementOf(pseudo.Value, legacy: true) is not CssPseudoElement.None and var legacy)
                        {
                            pseudoElement = legacy;
                            pseudoElementName = pseudo.Value.ToLowerInvariant();
                            i += 2;
                            return [.. simples];
                        }
                        if (pseudo.Value.Equals("host", StringComparison.OrdinalIgnoreCase))
                        {
                            simples.Add(HostSelector.Plain);
                            i += 2;
                            break;
                        }
                        if (PseudoClassOf(pseudo.Value) is not { } kind)
                            return null;
                        simples.Add(new PseudoClassSelector(kind, pseudo.Value.ToLowerInvariant()));
                        i += 2;
                        break;
                    }
                    if (values[i + 1] is not CssFunction function || ParseFunctional(function, depth) is not { } functional)
                        return null;
                    simples.Add(functional);
                    i += 2;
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

    // What ::slotted() or ::part() of the compound just read reaches, until the compound is put in its place.
    private (SimpleSelector[] Compound, Combinator By)? _reached;

    // ::slotted(compound) and ::part(names), each with a pseudo-element behind it, and ::part() with pseudo-classes before that:
    // CSS Scoping §3.2 and CSS Shadow Parts §3 with what Chrome 150 takes.
    private bool ParseReach(
        CssFunction function,
        IReadOnlyList<CssComponentValue> values,
        ref int i,
        int end,
        int depth,
        ref CssPseudoElement pseudoElement,
        ref string? pseudoElementName
    )
    {
        if (depth > 0 || _reached is not null)
            return false;
        var compound = new List<SimpleSelector>();
        bool isPart = function.Name.Equals("part", StringComparison.OrdinalIgnoreCase);
        if (isPart)
        {
            string[] names =
            [
                .. function.Arguments.OfType<CssToken>().Where(t => t.Kind == CssTokenKind.Ident).Select(t => t.Value),
            ];
            if (names.Length == 0 || !function.Arguments.All(v => IsWhitespace(v) || v is CssToken { Kind: CssTokenKind.Ident }))
                return false;
            compound.Add(new PartSelector(names));
        }
        else if (function.Name.Equals("slotted", StringComparison.OrdinalIgnoreCase))
        {
            if (ParseOneCompound(function.Arguments, depth + 1) is not [{ Compounds: [var argument] }])
                return false;
            compound.AddRange(argument);
        }
        else
        {
            return false;
        }
        while (i < end)
        {
            if (values[i] is not CssToken { Kind: CssTokenKind.Colon })
                return false;
            if (At(values, i + 1, end) is CssToken { Kind: CssTokenKind.Colon })
            {
                if (At(values, i + 2, end) is not CssToken { Kind: CssTokenKind.Ident } element)
                    return false;
                (pseudoElement, pseudoElementName) = (
                    PseudoElementOf(element.Value, legacy: false),
                    element.Value.ToLowerInvariant()
                );
                i += 3;
                if (pseudoElement == CssPseudoElement.None)
                    return false;
                break;
            }
            switch (At(values, i + 1, end))
            {
                case CssToken { Kind: CssTokenKind.Ident } legacy
                    when PseudoElementOf(legacy.Value, legacy: true) is not CssPseudoElement.None and var kind:
                    (pseudoElement, pseudoElementName) = (kind, legacy.Value.ToLowerInvariant());
                    break;
                case CssToken { Kind: CssTokenKind.Ident } state when isPart && PseudoClassOf(state.Value) is { } kind:
                    if (kind is PseudoClass.Root or PseudoClass.Scope or PseudoClass.Empty or >= PseudoClass.FirstChild)
                        return false;
                    compound.Add(new PseudoClassSelector(kind, state.Value.ToLowerInvariant()));
                    break;
                case CssFunction states
                    when isPart
                        && ParseFunctional(states, depth) is SimpleSelector functional
                        && functional is StateSelector or LogicalSelector { Kind: not LogicalKind.Has }:
                    compound.Add(functional);
                    break;
                default:
                    return false;
            }
            i += 2;
            if (pseudoElement != CssPseudoElement.None)
                break;
        }
        _reached = ([.. compound], isPart ? Combinator.Part : Combinator.Slotted);
        return true;
    }

    // The one compound selector of :host(), :host-context() and ::slotted().
    private ComplexSelector[]? ParseOneCompound(IReadOnlyList<CssComponentValue> arguments, int depth) =>
        depth <= MaxNesting
        && ParseList(arguments, 0, arguments.Count, ListMode.Unforgiving, depth, topLevel: false) is [{ Combinators: [] }] list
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
            case "host-context":
                return ParseOneCompound(arguments, depth + 1) is { } host
                    ? new HostSelector(host, function.Name.Equals("host-context", StringComparison.OrdinalIgnoreCase))
                    : null;
            case "state":
            {
                CssComponentValue[] own =
                [
                    .. arguments.Where(static value => value is not CssToken { Kind: CssTokenKind.Whitespace }),
                ];
                return own is [CssToken { Kind: CssTokenKind.Ident } state] ? new StateSelector(state.Value) : null;
            }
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
            "any-link" => PseudoClass.AnyLink,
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
            _ => null,
        };

    private static CssPseudoElement PseudoElementOf(string name, bool legacy)
    {
        string lower = name.ToLowerInvariant();
        if (legacy)
            return lower switch
            {
                "before" => CssPseudoElement.Before,
                "after" => CssPseudoElement.After,
                "first-line" or "first-letter" => CssPseudoElement.Unsupported,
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
            "first-line" or "first-letter" => CssPseudoElement.Unsupported,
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
