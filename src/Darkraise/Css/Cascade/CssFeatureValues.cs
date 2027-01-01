using Darkraise.Css.Syntax;

namespace Darkraise.Css.Cascade;

/// <summary>
/// The names that the <c>@font-feature-values</c> rules of one font family give to its alternate glyphs, for
/// <c>font-variant-alternates</c>.
/// </summary>
internal sealed class CssFeatureValues
{
    // More than a font needs: a style set or a character variant has two digits.
    private const int MaxNumbers = 99;

    private readonly List<CssAtRule> _rules = [];
    private Dictionary<(string Kind, string Name), int[]>? _numbers;

    internal void Add(CssAtRule rule) => _rules.Add(rule);

    internal bool IsSame(CssFeatureValues other) => _rules.SequenceEqual(other._rules);

    /// <summary>The numbers of a name, the last rule's; none for one that no rule has.</summary>
    /// <param name="kind">The function that names it, such as <c>styleset</c>.</param>
    /// <param name="name">The author's name, whose case counts.</param>
    internal int[] NumbersOf(string kind, string name) =>
        (_numbers ??= Read()).TryGetValue((kind, name), out int[]? numbers) ? numbers : [];

    private Dictionary<(string Kind, string Name), int[]> Read()
    {
        var found = new Dictionary<(string, string), int[]>();
        foreach (CssAtRule family in _rules)
        foreach (CssRule rule in family.Rules)
            if (rule is CssAtRule { HasBlock: true } block && NamesIn(block) is { } names)
                foreach ((string name, int[] numbers) in names)
                    found[(block.Name, name)] = numbers;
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
