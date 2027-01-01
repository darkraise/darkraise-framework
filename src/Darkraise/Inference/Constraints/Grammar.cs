using System.Runtime.InteropServices;

namespace Darkraise.Inference.Constraints;

/// <summary>A step of an alternative: one byte out of a set, another rule, or the alternative's end.</summary>
internal readonly record struct GrammarElement
{
    private const int ByteKind = -1;
    private const int EndKind = -2;

    private GrammarElement(int rule, ByteSet bytes) => (Rule, Bytes) = (rule, bytes);

    /// <summary>The rule, or a negative number when the element is none.</summary>
    internal int Rule { get; }

    /// <summary>The bytes of which one comes here; empty for an element of another kind.</summary>
    internal ByteSet Bytes { get; }

    internal bool IsByte => Rule == ByteKind;

    internal bool IsEnd => Rule == EndKind;

    internal static GrammarElement End { get; } = new(EndKind, default);

    internal static GrammarElement Of(int rule) => new(rule, default);

    internal static GrammarElement OneOf(ByteSet bytes) => new(ByteKind, bytes);
}

/// <summary>One of the forms that a rule can take.</summary>
/// <param name="Start">The position of its first element.</param>
/// <param name="Levels">The levels of containers that its shortest text opens, one inside the other.</param>
internal readonly record struct GrammarAlternative(int Start, int Levels);

/// <summary>
/// Rules over the bytes of a text in UTF-8. A rule has alternatives, and an alternative is a row of byte sets and rules. Immutable.
/// </summary>
internal sealed class Grammar
{
    internal const int MaxElements = 10_000;

    /// <summary>The containers that a text may open one inside the other. The JSON reader of .NET takes no more.</summary>
    internal const int MaxLevels = 64;

    private readonly GrammarElement[] _elements;
    private readonly bool[] _isInContainer;
    private readonly GrammarAlternative[][] _rules;

    internal Grammar(GrammarElement[] elements, bool[] isInContainer, GrammarAlternative[][] rules, int root)
    {
        _elements = elements;
        _isInContainer = isInContainer;
        _rules = rules;
        Root = root;
    }

    internal int Root { get; }

    /// <summary>The levels that the shortest text opens, which are more than <see cref="MaxLevels"/> when there is none.</summary>
    internal int Levels => _rules[Root].Select(alternative => alternative.Levels).DefaultIfEmpty(int.MaxValue).Min();

    /// <summary>Whether any text within <see cref="MaxLevels"/> follows the rules.</summary>
    internal bool HasText => Levels <= MaxLevels;

    internal GrammarElement this[int position] => _elements[position];

    internal ReadOnlySpan<GrammarAlternative> AlternativesOf(int rule) => _rules[rule];

    /// <summary>Whether the element belongs to a rule that is a container.</summary>
    internal bool IsInContainer(int position) => _isInContainer[position];
}

/// <summary>
/// Collects the rules of a <see cref="Grammar"/>. No rule may come back to itself before a byte with something behind it, as in
/// <c>a = a "b"</c>.
/// </summary>
internal sealed class GrammarBuilder
{
    private const int Endless = int.MaxValue / 2;

    private readonly List<(bool IsContainer, List<GrammarElement[]> Alternatives)> _rules = [];
    private int _elements;

    /// <summary>Adds a rule that has no alternative yet.</summary>
    /// <param name="isContainer">Whether it counts as a level; the last element of its alternatives has to be a byte.</param>
    internal int AddRule(bool isContainer = false)
    {
        _rules.Add((isContainer, []));
        return _rules.Count - 1;
    }

    /// <summary>Adds an alternative to a rule.</summary>
    /// <returns>False when the grammar would have more than <see cref="Grammar.MaxElements"/>.</returns>
    internal bool TryAdd(int rule, params ReadOnlySpan<GrammarElement> elements)
    {
        if (elements.Length > Grammar.MaxElements - _elements)
            return false;
        _elements += elements.Length;
        _rules[rule].Alternatives.Add(elements.ToArray());
        return true;
    }

    internal Grammar Build(int root)
    {
        int[] levels = CountLevels();
        List<GrammarElement> elements = [];
        List<bool> isInContainer = [];
        GrammarAlternative[][] rules = new GrammarAlternative[_rules.Count][];
        for (int rule = 0; rule < rules.Length; rule++)
        {
            (bool isContainer, List<GrammarElement[]> alternatives) = _rules[rule];
            rules[rule] = new GrammarAlternative[alternatives.Count];
            for (int i = 0; i < alternatives.Count; i++)
            {
                rules[rule][i] = new GrammarAlternative(elements.Count, LevelsOf(alternatives[i], isContainer, levels));
                elements.AddRange(alternatives[i]);
                elements.Add(GrammarElement.End);
                CollectionsMarshal.SetCount(isInContainer, elements.Count);
                CollectionsMarshal.AsSpan(isInContainer)[rules[rule][i].Start..].Fill(isContainer);
            }
        }

        return new Grammar([.. elements], [.. isInContainer], rules, root);
    }

    /// <summary>The levels that the shortest text of each rule opens; <see cref="Endless"/> for a rule without a finite text.</summary>
    private int[] CountLevels()
    {
        int[] levels = new int[_rules.Count];
        levels.AsSpan().Fill(Endless);
        bool hasChanged = true;
        while (hasChanged)
        {
            hasChanged = false;
            // A rule mostly leads to later ones, so this order needs few rounds.
            for (int rule = levels.Length - 1; rule >= 0; rule--)
            {
                (bool isContainer, List<GrammarElement[]> alternatives) = _rules[rule];
                int least = Endless;
                foreach (GrammarElement[] alternative in alternatives)
                    least = Math.Min(least, LevelsOf(alternative, isContainer, levels));
                hasChanged |= least != levels[rule];
                levels[rule] = least;
            }
        }

        return levels;
    }

    private static int LevelsOf(GrammarElement[] alternative, bool isContainer, int[] levels)
    {
        int most = 0;
        foreach (GrammarElement element in alternative)
        {
            if (element.Rule >= 0)
                most = Math.Max(most, levels[element.Rule]);
        }

        return Math.Min(isContainer ? most + 1 : most, Endless);
    }
}
