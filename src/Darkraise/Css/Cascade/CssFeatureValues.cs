using Darkraise.Css.Syntax;

namespace Darkraise.Css.Cascade;

/// <summary>
/// The names that the <c>@font-feature-values</c> rules of one font family give to its alternate glyphs, for
/// <c>font-variant-alternates</c>.
/// </summary>
internal sealed class CssFeatureValues
{
    private readonly List<CssFeatureRule> _rules = [];
    private Dictionary<(string Kind, string Name), int[]>? _numbers;

    // Weak: values that are made again and again would each keep those before them.
    private readonly WeakReference<CssFeatureValues?> _compared = new(null);
    private bool _wasSame;

    internal void Add(CssFeatureRule rule) => _rules.Add(rule);

    // All faces of a family have the same values, so the last answer is the next one's too.
    internal bool IsSame(CssFeatureValues other)
    {
        if (ReferenceEquals(this, other))
            return true;
        if (!_compared.TryGetTarget(out CssFeatureValues? known) || !ReferenceEquals(known, other))
        {
            _wasSame = _rules.Select(rule => rule.Rule).SequenceEqual(other._rules.Select(rule => rule.Rule));
            _compared.SetTarget(other);
        }
        return _wasSame;
    }

    /// <summary>The numbers of a name, the last rule's; none for one that no rule has.</summary>
    /// <param name="kind">The function that names it, such as <c>styleset</c>.</param>
    /// <param name="name">The author's name, whose case counts.</param>
    internal int[] NumbersOf(string kind, string name) =>
        (_numbers ??= Read()).TryGetValue((kind, name), out int[]? numbers) ? numbers : [];

    private Dictionary<(string Kind, string Name), int[]> Read()
    {
        var found = new Dictionary<(string, string), int[]>();
        foreach (CssFeatureRule rule in _rules)
        foreach ((string kind, string name, int[] numbers) in rule.Names)
            found[(kind, name)] = numbers;
        return found;
    }
}

/// <summary>One <c>@font-feature-values</c> rule, read once for all the families that it is for.</summary>
internal sealed class CssFeatureRule(CssAtRule rule)
{
    // More than a font needs: a style set or a character variant has two digits.
    private const int MaxNumbers = 99;

    private List<(string Kind, string Name, int[] Numbers)>? _names;

    internal CssAtRule Rule => rule;

    internal List<(string Kind, string Name, int[] Numbers)> Names => _names ??= Read();

    private List<(string Kind, string Name, int[] Numbers)> Read()
    {
        var found = new List<(string, string, int[])>();
        foreach (CssRule inner in rule.Rules)
            if (inner is CssAtRule { HasBlock: true } block && NamesIn(block) is { } names)
                foreach ((string name, int[] numbers) in names)
                    found.Add((block.Name, name, numbers));
        return found;
    }

    // Null for a block with anything in it that is wrong, which counts for nothing (Chrome).
    private static List<(string Name, int[] Numbers)>? NamesIn(CssAtRule block)
    {
        int most = block.Name switch
        {
            "styleset" => MaxNumbers,
            "character-variant" => 2,
            _ => 1,
        };
        var names = new List<(string, int[])>();
        foreach (CssDeclaration declaration in block.Declarations)
        {
            var numbers = new List<int>();
            foreach (CssComponentValue part in declaration.Value)
            {
                if (part is CssToken { Kind: CssTokenKind.Whitespace })
                    continue;
                if (
                    numbers.Count == most
                    || part is not CssToken { Kind: CssTokenKind.Number, IsInteger: true, NumericValue: >= 0 } number
                )
                    return null;
                numbers.Add((int)Math.Min(number.NumericValue, ushort.MaxValue));
            }
            if (numbers.Count == 0 || declaration.Important)
                return null;
            names.Add((declaration.Name, [.. numbers]));
        }
        return names;
    }
}
