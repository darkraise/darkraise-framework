using Darkraise.Css.Selectors;
using Darkraise.Css.Syntax;
using Darkraise.Css.Values;

namespace Darkraise.Css.Cascade;

/// <summary>What a condition is asked of: a container's style, and its size on the axes it is contained on and laid out.</summary>
internal readonly record struct ContainerView(ComputedStyle Style, ContainerSize Size, ISelectorMeter? Meter);

/// <summary>
/// The prelude of an <c>@container</c> rule (CSS Conditional 5 §6): it holds when one of its conditions does, and those of the
/// <c>@container</c> rules around it do, each for the container that it picks itself.
/// </summary>
internal sealed class ContainerQuery
{
    internal static readonly string[] NotNames = ["none", "and", "or", "not"];

    private ContainerQuery(IReadOnlyList<ContainerCondition> conditions, ContainerQuery? outer)
    {
        Conditions = conditions;
        Outer = outer;
    }

    internal IReadOnlyList<ContainerCondition> Conditions { get; }

    internal ContainerQuery? Outer { get; }

    // One of the conditions asks something that is not known, so that it never holds.
    internal bool HasUnknown => Conditions.Any(condition => condition.IsUnknown);

    internal static ContainerQuery Parse(IReadOnlyList<CssComponentValue> prelude, ContainerQuery? outer) =>
        new([.. ConditionReader.SplitCommas(prelude).Select(ContainerCondition.Parse)], outer);

    // For an element in `nearest`, and in the container that is nearest of all: its parent, or the element of a pseudo-element.
    internal bool Matches(ContainerState? nearest, ComputedStyle? around, ISelectorMeter? meter)
    {
        for (ContainerQuery? query = this; query is not null; query = query.Outer)
            if (!query.MatchesOwn(nearest, around, meter))
                return false;
        return true;
    }

    private bool MatchesOwn(ContainerState? nearest, ComputedStyle? around, ISelectorMeter? meter)
    {
        foreach (ContainerCondition condition in Conditions)
        {
            meter?.Step(1);
            if (condition.Matches(nearest, around, meter))
                return true;
        }
        return false;
    }
}

/// <summary>
/// One condition of an <c>@container</c> rule: a name, a query of sizes and custom properties, or both. As in Chrome a query with
/// a feature or a function that is not known holds nowhere, whatever the rest of it says.
/// </summary>
internal sealed class ContainerCondition
{
    private readonly string? _name;
    private readonly Func<ContainerView, bool?>? _test;

    private ContainerCondition(string? name, Func<ContainerView, bool?>? test, Parser parser, bool isUnknown)
    {
        _name = name;
        _test = test;
        NeedsWidth = parser.NeedsWidth;
        NeedsHeight = parser.NeedsHeight;
        NeedsInline = parser.NeedsInline;
        NeedsBlock = parser.NeedsBlock;
        IsUnknown = isUnknown || parser.HasUnknown;
    }

    internal bool IsUnknown { get; }

    private bool NeedsWidth { get; }

    private bool NeedsHeight { get; }

    // The size along the container's lines, and the one across them.
    private bool NeedsInline { get; }

    private bool NeedsBlock { get; }

    private bool NeedsSize => NeedsWidth || NeedsHeight || NeedsInline || NeedsBlock;

    internal static ContainerCondition Parse(IReadOnlyList<CssComponentValue> values)
    {
        var reader = new ConditionReader(values);
        var parser = new Parser();
        string? name = null;
        if (reader.Peek is CssToken { Kind: CssTokenKind.Ident } first && !IsWord(first, "not"))
        {
            name = CssGrammar.CustomIdent(new CssValueReader([first]), ContainerQuery.NotNames);
            reader.Next();
            if (name is null || reader.AtEnd)
                return new ContainerCondition(name, null, parser, isUnknown: name is null);
        }
        Func<ContainerView, bool?>? test = Parser.Logic(reader, parser.InParens);
        return new ContainerCondition(name, test, parser, test is null || !reader.AtEnd);
    }

    internal bool Matches(ContainerState? nearest, ComputedStyle? around, ISelectorMeter? meter)
    {
        if (IsUnknown)
            return false;
        // Every element is a container for its custom properties.
        if (_name is null && !NeedsSize)
            return around is not null && Holds(new ContainerView(around, default, meter));
        ContainerState? container = nearest;
        while (container is not null && !IsFor(container, meter))
        {
            meter?.Step(1);
            container = container.Outer;
        }
        return container is not null && Holds(new ContainerView(container.Style, container.Size, meter));
    }

    // Whether a container of another size gives another answer to those that ask it.
    internal bool TellsApart(ContainerState container, ContainerSize size, ISelectorMeter? meter) =>
        !IsUnknown
        && NeedsSize
        && IsFor(container, meter)
        && Holds(new ContainerView(container.Style, container.Size, meter))
            != Holds(new ContainerView(container.Style, size, meter));

    private bool IsFor(ContainerState container, ISelectorMeter? meter) =>
        (!NeedsWidth || container.HasWidth)
        && (!NeedsHeight || container.HasHeight)
        && (!NeedsInline || (container.Style.Flow.IsVertical ? container.HasHeight : container.HasWidth))
        && (!NeedsBlock || (container.Style.Flow.IsVertical ? container.HasWidth : container.HasHeight))
        && (_name is null || container.IsNamed(_name, meter));

    private bool Holds(in ContainerView view)
    {
        view.Meter?.Step(1);
        return _test is null || _test(view) == true;
    }

    private static bool IsWord(CssComponentValue? value, string word) =>
        value is CssToken { Kind: CssTokenKind.Ident } token && token.Value.Equals(word, StringComparison.OrdinalIgnoreCase);

    private static bool IsCustomName(CssComponentValue? value) =>
        value is CssToken { Kind: CssTokenKind.Ident, Value.Length: > 2 } token
        && token.Value.StartsWith("--", StringComparison.Ordinal);

    // <container-query> and <style-query>, whose logic is the same around other operands.
    private sealed class Parser
    {
        internal bool NeedsWidth { get; private set; }

        internal bool NeedsHeight { get; private set; }

        internal bool NeedsInline { get; private set; }

        internal bool NeedsBlock { get; private set; }

        internal bool HasUnknown { get; private set; }

        internal static Func<ContainerView, bool?>? Logic(
            ConditionReader reader,
            Func<CssComponentValue?, Func<ContainerView, bool?>?> operand
        )
        {
            if (reader.TryIdent("not"))
                return operand(reader.Next()) is { } negated ? view => !Count(view, negated) : null;
            if (operand(reader.Next()) is not { } first)
                return null;
            if (reader.AtEnd)
                return first;
            bool all = IsWord(reader.Peek, "and");
            if (!all && !IsWord(reader.Peek, "or"))
                return first;
            var operands = new List<Func<ContainerView, bool?>> { first };
            while (reader.TryIdent(all ? "and" : "or"))
            {
                if (operand(reader.Next()) is not { } next)
                    return null;
                operands.Add(next);
            }
            return view =>
            {
                bool? result = all;
                foreach (Func<ContainerView, bool?> part in operands)
                {
                    bool? value = Count(view, part);
                    if (value == !all)
                        return value;
                    if (value is null)
                        result = null;
                }
                return result;
            };
        }

        private static bool? Count(in ContainerView view, Func<ContainerView, bool?> test)
        {
            view.Meter?.Step(1);
            return test(view);
        }

        private Func<ContainerView, bool?> Unknown()
        {
            HasUnknown = true;
            return static _ => null;
        }

        internal Func<ContainerView, bool?>? InParens(CssComponentValue? value)
        {
            if (value is CssFunction function)
            {
                if (!function.Name.Equals("style", StringComparison.OrdinalIgnoreCase))
                    return Unknown();
                var arguments = new ConditionReader(function.Arguments);
                if (Nested(arguments, StyleInParens) is { } nested)
                    return nested;
                return StyleFeature(new ConditionReader(function.Arguments)) ?? Unknown();
            }
            if (value is not CssSimpleBlock { Opening: CssTokenKind.OpenParenthesis } block)
                return null;
            return Nested(new ConditionReader(block.Contents), InParens)
                ?? SizeFeature(new ConditionReader(block.Contents))
                ?? Unknown();
        }

        private Func<ContainerView, bool?>? StyleInParens(CssComponentValue? value) =>
            value is not CssSimpleBlock { Opening: CssTokenKind.OpenParenthesis } block
                ? null
                : Nested(new ConditionReader(block.Contents), StyleInParens)
                    ?? StyleFeature(new ConditionReader(block.Contents))
                    ?? Unknown();

        // A query in parentheses rather than a feature: it starts with a word of the logic, a block or a function.
        private static Func<ContainerView, bool?>? Nested(
            ConditionReader reader,
            Func<CssComponentValue?, Func<ContainerView, bool?>?> operand
        ) =>
            (IsWord(reader.Peek, "not") || reader.Peek is CssSimpleBlock || IsStyle(reader.Peek))
            && Logic(reader, operand) is { } query
            && reader.AtEnd
                ? query
                : null;

        private static bool IsStyle(CssComponentValue? value) =>
            value is CssFunction function && !CssMath.IsMathFunction(CssValueReader.Lower(function.Name));

        private Func<ContainerView, bool?>? SizeFeature(ConditionReader reader)
        {
            int start = reader.Position;
            if (reader.Next() is CssToken { Kind: CssTokenKind.Ident } name)
            {
                string feature = name.Value.ToLowerInvariant();
                if (reader.AtEnd)
                    return SizeOf(feature) is { } size ? view => size(view) is { } value ? value != 0 : null
                        : feature == "orientation" ? Orientation(null)
                        : null;
                if (reader.TryColon())
                {
                    if (reader.ReadValueToEnd() is not { } value)
                        return null;
                    if (feature == "orientation")
                        return value is [CssToken { Kind: CssTokenKind.Ident } word] ? Orientation(word.Value) : null;
                    if (feature.StartsWith("min-", StringComparison.Ordinal))
                        return Compare(feature[4..], MediaFeature.Op.GreaterOrEqual, value);
                    return feature.StartsWith("max-", StringComparison.Ordinal)
                        ? Compare(feature[4..], MediaFeature.Op.LessOrEqual, value)
                        : Compare(feature, MediaFeature.Op.Equal, value);
                }
            }
            reader.Position = start;
            return Range(
                reader,
                (side, op, bound) =>
                    side is [CssToken { Kind: CssTokenKind.Ident } n] ? Compare(n.Value.ToLowerInvariant(), op, bound) : null
            );
        }

        // left op right, or low op middle op high: `compare` gets the side that names a feature, first tried on the left.
        private static Func<ContainerView, bool?>? Range(
            ConditionReader reader,
            Func<
                IReadOnlyList<CssComponentValue>,
                MediaFeature.Op,
                IReadOnlyList<CssComponentValue>,
                Func<ContainerView, bool?>?
            > compare
        )
        {
            if (
                reader.ReadValueUntilOp() is not { } left
                || MediaFeature.ReadOp(reader) is not { } first
                || reader.ReadValueUntilOp() is not { } middle
            )
                return null;
            if (reader.AtEnd)
                return compare(left, first, middle) ?? compare(middle, MediaFeature.Flip(first), left);
            if (MediaFeature.ReadOp(reader) is not { } second || reader.ReadValueUntilOp() is not { } right || !reader.AtEnd)
                return null;
            bool rises = first is MediaFeature.Op.Less or MediaFeature.Op.LessOrEqual;
            bool stillRises = second is MediaFeature.Op.Less or MediaFeature.Op.LessOrEqual;
            if (rises != stillRises || first == MediaFeature.Op.Equal || second == MediaFeature.Op.Equal)
                return null;
            return compare(middle, MediaFeature.Flip(first), left) is { } low && compare(middle, second, right) is { } high
                ? view => low(view) is { } a && high(view) is { } b ? a && b : null
                : null;
        }

        private Func<ContainerView, bool?>? Orientation(string? value)
        {
            bool? landscape = value?.ToLowerInvariant() switch
            {
                "landscape" => true,
                "portrait" => false,
                _ => null,
            };
            if (value is not null && landscape is null)
                return null;
            NeedsWidth = NeedsHeight = true;
            return view =>
                view.Size is { Width: { } width, Height: { } height } ? landscape is null || width > height == landscape : null;
        }

        private Func<ContainerView, double?>? SizeOf(string feature)
        {
            switch (feature)
            {
                case "inline-size":
                    NeedsInline = true;
                    return static view => view.Style.Flow.IsVertical ? view.Size.Height : view.Size.Width;
                case "block-size":
                    NeedsBlock = true;
                    return static view => view.Style.Flow.IsVertical ? view.Size.Width : view.Size.Height;
                case "width":
                    NeedsWidth = true;
                    return static view => view.Size.Width;
                case "height":
                    NeedsHeight = true;
                    return static view => view.Size.Height;
                case "aspect-ratio":
                    NeedsWidth = NeedsHeight = true;
                    return static view => view.Size.Width / view.Size.Height;
                default:
                    return null;
            }
        }

        private Func<ContainerView, bool?>? Compare(string feature, MediaFeature.Op op, IReadOnlyList<CssComponentValue> value)
        {
            var reader = new CssValueReader(value);
            if (feature == "aspect-ratio")
            {
                if (CssGrammar.Number(reader, nonNegative: true) is not { } wide)
                    return null;
                CssNumeric? high = reader.TryDelim('/') ? CssGrammar.Number(reader, nonNegative: true) : CssNumeric.Number(1);
                if (high is null || !reader.AtEnd || SizeOf(feature) is not { } ratio)
                    return null;
                double bound = wide.Resolve(default, 0) / high.Resolve(default, 0);
                return view => Holds(ratio(view), op, bound, 0.00002);
            }
            if (CssGrammar.Length(reader) is not { } length || !reader.AtEnd || SizeOf(feature) is not { } size)
                return null;
            return view => Holds(size(view), op, length.Resolve(view.Style.Lengths, 0));
        }

        // As in Chrome sizes that are no further apart than its unit of layout are equal, and one can still be the greater.
        private static bool? Holds(double? actual, MediaFeature.Op op, double bound, double near = 1.0 / 64) =>
            actual is not { } value
                ? null
                : op switch
                {
                    MediaFeature.Op.Equal => IsNear(value, bound, near),
                    MediaFeature.Op.Less => value < bound,
                    MediaFeature.Op.LessOrEqual => value <= bound || IsNear(value, bound, near),
                    MediaFeature.Op.Greater => value > bound,
                    _ => value >= bound || IsNear(value, bound, near),
                };

        private static bool IsNear(double a, double b, double near) => a == b || Math.Abs(a - b) <= near;

        // --name, --name: value, or a comparison of numbers. The properties of the subset are not asked for, as in Chrome.
        private static Func<ContainerView, bool?>? StyleFeature(ConditionReader reader)
        {
            int start = reader.Position;
            if (IsCustomName(reader.Peek))
            {
                string name = ((CssToken)reader.Next()!).Value;
                if (reader.AtEnd)
                    return view => view.Style.CustomProperties.ContainsKey(name);
                if (reader.TryColon())
                    return StyleValue(name, [.. reader.Rest()]);
            }
            reader.Position = start;
            return Range(reader, StyleRange);
        }

        private static Func<ContainerView, bool?>? StyleValue(string name, List<CssComponentValue> value)
        {
            CssParser.RemoveImportant(value);
            if (IsSubstituted(value))
                return null;
            if (value is [CssToken { Kind: CssTokenKind.Ident } word])
            {
                string keyword = CssValueReader.Lower(word.Value);
                if (keyword == "initial")
                    return view => !view.Style.CustomProperties.ContainsKey(name);
                if (keyword is "inherit" or "unset" or "revert" or "revert-layer")
                    return null;
            }
            string text = CssComponentWriter.Write(value).Trim();
            return view =>
            {
                if (!view.Style.CustomProperties.TryGetValue(name, out CustomValue? custom))
                    return false;
                view.Meter?.Step(1 + custom.Length / 16);
                return CssComponentWriter.Write(custom.Values).Trim() == text;
            };
        }

        private static bool IsSubstituted(IReadOnlyList<CssComponentValue> values) =>
            values.Any(value =>
                value is CssFunction function
                    && (
                        function.Name.Equals("var", StringComparison.OrdinalIgnoreCase)
                        || function.Name.Equals("env", StringComparison.OrdinalIgnoreCase)
                        || IsSubstituted(function.Arguments)
                    )
                || value is CssSimpleBlock block && IsSubstituted(block.Contents)
            );

        private static Func<ContainerView, bool?>? StyleRange(
            IReadOnlyList<CssComponentValue> left,
            MediaFeature.Op op,
            IReadOnlyList<CssComponentValue> right
        )
        {
            if (Side(left) is not { } a || Side(right) is not { } b)
                return null;
            return view =>
                a(view) is { } x && b(view) is { } y && IsComparable(x, y)
                    ? Holds(x.Resolve(view.Style.Lengths, 100), op, y.Resolve(view.Style.Lengths, 100))
                    : false;
        }

        // A 0 is a length too.
        private static bool IsComparable(CssNumeric a, CssNumeric b) =>
            a.Kind == b.Kind || IsZeroLength(a, b) || IsZeroLength(b, a);

        private static bool IsZeroLength(CssNumeric zero, CssNumeric other) =>
            other.Kind == CssNumericKind.Length && zero is CssNumericLiteral { Kind: CssNumericKind.Number, Value: 0 };

        private static Func<ContainerView, CssNumeric?>? Side(IReadOnlyList<CssComponentValue> values)
        {
            if (values is [CssToken { Value: var name } token] && IsCustomName(token))
                return view =>
                {
                    if (!view.Style.CustomProperties.TryGetValue(name, out CustomValue? custom))
                        return null;
                    view.Meter?.Step(1 + custom.Length / 16);
                    return Number(custom.Values);
                };
            return Number(values) is { } number ? _ => number : null;
        }

        private static CssNumeric? Number(IReadOnlyList<CssComponentValue> values)
        {
            var reader = new CssValueReader(values);
            return CssGrammar.Numeric(reader, static _ => true) is { } number && reader.AtEnd ? number : null;
        }
    }
}
