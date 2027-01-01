using Darkraise.Inference.Constraints;

namespace Darkraise.Tests.Inference.Constraints;

/// <summary>A small random grammar over the letters a, b and c, and a matcher that follows every way through it, letter by letter.</summary>
internal sealed class PlainGrammar
{
    // An element is a rule, or the letters of which one comes here.
    private readonly (int Rule, string Letters)[][][] _rules;
    private readonly bool[] _hasText;

    public PlainGrammar(Random random)
    {
        _rules = new (int, string)[random.Next(1, 6)][][];
        for (int rule = 0; rule < _rules.Length; rule++)
        {
            _rules[rule] = new (int, string)[random.Next(1, 4)][];
            for (int i = 0; i < _rules[rule].Length; i++)
            {
                _rules[rule][i] = new (int, string)[random.Next(0, 4)];
                // Before the first letter only later rules can come, so that no rule begins with itself.
                int first = rule + 1;
                for (int j = 0; j < _rules[rule][i].Length; j++)
                {
                    if (first < _rules.Length && random.Next(2) == 0)
                    {
                        _rules[rule][i][j] = (random.Next(first, _rules.Length), "");
                        continue;
                    }

                    int letters = random.Next(1, 8);
                    _rules[rule][i][j] = (-1, string.Concat("abc".Where((_, k) => (letters >> k & 1) != 0)));
                    first = 0;
                }
            }
        }

        _hasText = new bool[_rules.Length];
        for (int round = 0; round < _rules.Length; round++)
        {
            for (int rule = 0; rule < _rules.Length; rule++)
                _hasText[rule] |= Array.Exists(_rules[rule], HasText);
        }
    }

    public Grammar Build()
    {
        GrammarBuilder builder = new();
        foreach ((int, string)[][] _ in _rules)
            builder.AddRule();
        for (int rule = 0; rule < _rules.Length; rule++)
        {
            foreach ((int Rule, string Letters)[] alternative in _rules[rule])
                Assert.True(
                    builder.TryAdd(
                        rule,
                        [
                            .. alternative.Select(e =>
                                e.Rule >= 0 ? GrammarElement.Of(e.Rule) : GrammarElement.OneOf(SetOf(e.Letters))
                            ),
                        ]
                    )
                );
        }

        return builder.Build(0);
    }

    /// <summary>Whether a text can begin so, and whether it can be all of it.</summary>
    public (bool IsAllowed, bool IsComplete) Match(string text)
    {
        bool reachesEnd = false;
        Dictionary<(int Rule, int Start), HashSet<int>> known = [];
        HashSet<int> ends = Follow(0, 0);
        return (reachesEnd || ends.Contains(text.Length), ends.Contains(text.Length));

        HashSet<int> Follow(int rule, int start)
        {
            if (known.TryGetValue((rule, start), out HashSet<int>? found))
                return found;
            found = [];
            foreach ((int Rule, string Letters)[] alternative in _rules[rule].Where(HasText))
            {
                HashSet<int> places = [start];
                foreach ((int next, string letters) in alternative)
                {
                    if (next < 0)
                        reachesEnd |= places.Contains(text.Length);
                    places =
                        next >= 0
                            ? [.. places.SelectMany(place => Follow(next, place))]
                            : [.. places.Where(place => place < text.Length && letters.Contains(text[place])).Select(p => p + 1)];
                }

                found.UnionWith(places);
            }

            known.Add((rule, start), found);
            return found;
        }
    }

    private bool HasText((int Rule, string Letters)[] alternative) =>
        Array.TrueForAll(alternative, element => element.Rule < 0 || _hasText[element.Rule]);

    private static ByteSet SetOf(string letters) => letters.Aggregate(default(ByteSet), (set, letter) => set.With((byte)letter));
}
