namespace Darkraise.Text.Matching;

/// <summary>A run of matched characters in a candidate string.</summary>
public readonly record struct MatchSpan(int Start, int Length);

/// <summary>A successful fuzzy match. Higher scores rank first; spans are merged and ordered.</summary>
public sealed record FuzzyMatch(int Score, IReadOnlyList<MatchSpan> Spans);

/// <summary>
/// Case-insensitive subsequence matching for command and file pickers. Every query character must
/// appear in order in the candidate; the score prefers exact matches, then prefixes, then matches that
/// start words, then consecutive runs, and penalises gaps and a late first match. The alignment with
/// the highest score wins, not the first greedy one.
/// </summary>
public static class FuzzyMatcher
{
    private const int CharScore = 16;
    private const int StartBonus = 30;
    private const int BoundaryBonus = 24;
    private const int ConsecutiveBonus = 20;
    private const int MaxLeadingPenalty = 10;
    private const int PrefixBonus = 500;
    private const int ExactBonus = 1000;
    private const int Unreachable = int.MinValue / 4;
    private const string Separators = " -_:/.";

    /// <summary>Matches <paramref name="query"/> against <paramref name="candidate"/>, or returns null.</summary>
    public static FuzzyMatch? Match(string query, string candidate)
    {
        ArgumentNullException.ThrowIfNull(query);
        ArgumentNullException.ThrowIfNull(candidate);

        int m = query.Length;
        int n = candidate.Length;
        if (m == 0)
            return new FuzzyMatch(0, []);
        if (m > n)
            return null;
        if (!IsSubsequence(query, candidate))
            return null;

        var score = new int[m * n];
        var from = new int[m * n];
        for (int i = 0; i < m; i++)
        {
            char q = char.ToLowerInvariant(query[i]);
            int runBest = Unreachable;
            int runArg = -1;
            for (int j = 0; j < n; j++)
            {
                int cell = i * n + j;
                score[cell] = Unreachable;
                from[cell] = -1;

                if (i > 0 && j >= 2)
                {
                    int k = j - 2;
                    int previous = score[(i - 1) * n + k];
                    if (previous > Unreachable && previous + k > runBest)
                    {
                        runBest = previous + k;
                        runArg = k;
                    }
                }

                if (char.ToLowerInvariant(candidate[j]) != q)
                    continue;

                int own =
                    CharScore
                    + (
                        j == 0 ? StartBonus
                        : IsBoundary(candidate, j) ? BoundaryBonus
                        : 0
                    );
                if (i == 0)
                {
                    score[cell] = own - Math.Min(j, MaxLeadingPenalty);
                    continue;
                }

                int best = Unreachable;
                int arg = -1;
                int diagonal = j >= 1 ? score[(i - 1) * n + j - 1] : Unreachable;
                if (diagonal > Unreachable)
                {
                    best = diagonal + ConsecutiveBonus;
                    arg = j - 1;
                }
                if (runArg >= 0)
                {
                    int gapped = runBest - j + 1;
                    if (gapped > best)
                    {
                        best = gapped;
                        arg = runArg;
                    }
                }
                if (arg < 0)
                    continue;
                score[cell] = best + own;
                from[cell] = arg;
            }
        }

        int end = -1;
        int top = Unreachable;
        for (int j = 0; j < n; j++)
        {
            int s = score[(m - 1) * n + j];
            if (s > top)
            {
                top = s;
                end = j;
            }
        }
        if (end < 0)
            return null;

        var positions = new int[m];
        int position = end;
        for (int i = m - 1; i >= 0; i--)
        {
            positions[i] = position;
            position = from[i * n + position];
        }

        var spans = new List<MatchSpan>();
        int start = positions[0];
        int length = 1;
        for (int i = 1; i < m; i++)
        {
            if (positions[i] == positions[i - 1] + 1)
            {
                length++;
                continue;
            }
            spans.Add(new MatchSpan(start, length));
            start = positions[i];
            length = 1;
        }
        spans.Add(new MatchSpan(start, length));

        bool prefix = candidate.StartsWith(query, StringComparison.OrdinalIgnoreCase);
        int total = top + (prefix ? PrefixBonus : 0) + (prefix && n == m ? ExactBonus : 0);
        return new FuzzyMatch(total, spans);
    }

    private static bool IsSubsequence(string query, string candidate)
    {
        int i = 0;
        for (int j = 0; j < candidate.Length && i < query.Length; j++)
        {
            if (char.ToLowerInvariant(candidate[j]) == char.ToLowerInvariant(query[i]))
                i++;
        }
        return i == query.Length;
    }

    private static bool IsBoundary(string text, int index)
    {
        char previous = text[index - 1];
        char current = text[index];
        return Separators.Contains(previous)
            || (char.IsLower(previous) && char.IsUpper(current))
            || (!char.IsLetterOrDigit(previous) && char.IsLetterOrDigit(current));
    }
}
