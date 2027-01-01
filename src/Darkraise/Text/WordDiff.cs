using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;

namespace Darkraise.Text;

/// <summary>A change of some words of a text.</summary>
/// <param name="Start">The first character that is replaced.</param>
/// <param name="Length">The number of characters that are replaced; 0 for words that are only added.</param>
/// <param name="Replacement">What stands there after the change.</param>
internal readonly record struct WordEdit(int Start, int Length, string Replacement);

/// <summary>How a text was changed.</summary>
/// <param name="Edits">The changes in their order in the text; they neither overlap nor touch.</param>
/// <param name="WordCount">The words of the text before the change. Punctuation is no word.</param>
/// <param name="ChangedWordCount">The words that were replaced, deleted or added; a replaced one counts once.</param>
internal sealed record WordChanges(IReadOnlyList<WordEdit> Edits, int WordCount, int ChangedWordCount);

/// <summary>Finds the words in which two versions of a text differ.</summary>
internal static class WordDiff
{
    // Texts that differ in more have nothing in common that is worth finding; the search takes the square of it.
    private const int MaxDifferences = 1000;
    private const int WhiteSpace = 0;

    /// <summary>
    /// Compares two versions of a text by words, single punctuation marks and white space. One kind of white space is as
    /// good as another, so a changed line break is no difference. No edit cuts a word or a surrogate pair.
    /// </summary>
    /// <param name="original">The text that the edits are for.</param>
    /// <param name="changed">The text that they make of it. When the two have little in common, one edit replaces all.</param>
    public static WordChanges Compare(string original, string changed)
    {
        var ids = new Dictionary<string, int>(StringComparer.Ordinal);
        List<Token> before = Split(original, ids),
            after = Split(changed, ids);
        ReadOnlySpan<Token> old = CollectionsMarshal.AsSpan(before),
            now = CollectionsMarshal.AsSpan(after);
        var edits = new List<WordEdit>();
        int changedWords = 0;
        foreach ((Range removedRange, Range addedRange) in JoinOverSpaces(FindChanges(old, now), old, now))
        {
            ReadOnlySpan<Token> removed = old[removedRange],
                added = now[addedRange];
            int at = removedRange.Start.Value,
                from = at < old.Length ? old[at].Start : original.Length;
            edits.Add(
                new(
                    from,
                    removed.IsEmpty ? 0 : removed[^1].End - from,
                    added.IsEmpty ? "" : changed[added[0].Start..added[^1].End]
                )
            );
            changedWords += Math.Max(CountWords(removed), CountWords(added));
        }

        return new WordChanges(edits, CountWords(old), changedWords);
    }

    /// <summary>
    /// Compares two lists of words that were cut from their texts already. When they have little in common, one change
    /// replaces all.
    /// </summary>
    /// <returns>The places of the words that are gone and of those that stand there now, in their order.</returns>
    public static List<(Range Removed, Range Added)> Compare(IReadOnlyList<string> original, IReadOnlyList<string> changed)
    {
        var ids = new Dictionary<string, int>(StringComparer.Ordinal);
        return FindChanges(Number(original), Number(changed));

        Token[] Number(IReadOnlyList<string> words)
        {
            var tokens = new Token[words.Count];
            for (int i = 0; i < tokens.Length; i++)
            {
                if (!ids.TryGetValue(words[i], out int id))
                    ids[words[i]] = id = ids.Count;
                tokens[i] = new(0, 0, id, true);
            }

            return tokens;
        }
    }

    // When two words became one, or one two, the space behind them can take the place of the one between them. The change would
    // then be in two parts, of which each alone makes no sense.
    private static List<(Range Removed, Range Added)> JoinOverSpaces(
        List<(Range Removed, Range Added)> changes,
        ReadOnlySpan<Token> old,
        ReadOnlySpan<Token> now
    )
    {
        var joined = new List<(Range Removed, Range Added)>(changes.Count);
        foreach ((Range removed, Range added) in changes)
        {
            if (joined.Count > 0)
            {
                (Range removedBefore, Range addedBefore) = joined[^1];
                int space = removedBefore.End.Value;
                if (removed.Start.Value == space + 1 && old[space].Id == WhiteSpace)
                {
                    if (IsOnlyOneSide(old[removed], now[added], out ReadOnlySpan<Token> side) && side[^1].Id == WhiteSpace)
                    {
                        joined[^1] = (removedBefore.Start..(removed.End.Value - 1), addedBefore.Start..(added.End.Value - 1));
                        continue;
                    }

                    if (IsOnlyOneSide(old[removedBefore], now[addedBefore], out side) && side[0].Id == WhiteSpace)
                    {
                        joined[^1] = ((removedBefore.Start.Value + 1)..removed.End, (addedBefore.Start.Value + 1)..added.End);
                        continue;
                    }
                }
            }

            joined.Add((removed, added));
        }

        return joined;

        static bool IsOnlyOneSide(ReadOnlySpan<Token> removed, ReadOnlySpan<Token> added, out ReadOnlySpan<Token> side)
        {
            side = removed.IsEmpty ? added : removed;
            return removed.IsEmpty || added.IsEmpty;
        }
    }

    private static List<(Range Removed, Range Added)> FindChanges(ReadOnlySpan<Token> old, ReadOnlySpan<Token> now)
    {
        int start = 0;
        while (start < old.Length && start < now.Length && old[start].Id == now[start].Id)
            start++;
        int end = 0;
        while (end < old.Length - start && end < now.Length - start && old[^(end + 1)].Id == now[^(end + 1)].Id)
            end++;

        var changes = new List<(Range, Range)>();
        int oldAt = start,
            nowAt = start;
        foreach (Match match in FindMatches(old[start..^end], now[start..^end]))
        {
            Add(start + match.Old, start + match.New);
            (oldAt, nowAt) = (start + match.Old + match.Length, start + match.New + match.Length);
        }
        Add(old.Length - end, now.Length - end);
        return changes;

        void Add(int oldEnd, int nowEnd)
        {
            if (oldAt < oldEnd || nowAt < nowEnd)
                changes.Add((oldAt..oldEnd, nowAt..nowEnd));
        }
    }

    // The search of Myers, "An O(ND) Difference Algorithm and Its Variations" (1986): reached[k] is how far the text
    // before the change can be read on the diagonal k with so many differences.
    private static List<Match> FindMatches(ReadOnlySpan<Token> old, ReadOnlySpan<Token> now)
    {
        if (old.IsEmpty || now.IsEmpty)
            return [];
        int limit = Math.Min(old.Length + now.Length, MaxDifferences);
        int[] reached = new int[(2 * limit) + 3];
        int zero = limit + 1;
        var steps = new List<int[]>();
        for (int differences = 0; differences <= limit; differences++)
        {
            for (int diagonal = -differences; diagonal <= differences; diagonal += 2)
            {
                int at = GetStart(reached, zero, differences, diagonal);
                while (at < old.Length && at - diagonal < now.Length && old[at].Id == now[at - diagonal].Id)
                    at++;
                reached[zero + diagonal] = at;
                if (at >= old.Length && at - diagonal >= now.Length)
                    return Follow(steps, old.Length, now.Length);
            }

            steps.Add(reached[(zero - differences)..(zero + differences + 1)]);
        }

        return [];
    }

    private static int GetStart(ReadOnlySpan<int> reached, int zero, int differences, int diagonal) =>
        IsAddition(reached, zero, differences, diagonal) ? reached[zero + diagonal + 1] : reached[zero + diagonal - 1] + 1;

    private static bool IsAddition(ReadOnlySpan<int> reached, int zero, int differences, int diagonal) =>
        diagonal == -differences || (diagonal != differences && reached[zero + diagonal - 1] < reached[zero + diagonal + 1]);

    private static List<Match> Follow(List<int[]> steps, int old, int now)
    {
        var matches = new List<Match>();
        for (int differences = steps.Count; differences > 0; differences--)
        {
            int[] reached = steps[differences - 1];
            int zero = differences - 1;
            int diagonal = old - now;
            bool isAddition = IsAddition(reached, zero, differences, diagonal);
            int start = GetStart(reached, zero, differences, diagonal);
            if (old > start)
                matches.Add(new(start, start - diagonal, old - start));
            (old, now) = isAddition ? (start, start - diagonal - 1) : (start - 1, start - diagonal);
        }

        if (old > 0)
            matches.Add(new(0, 0, old));
        matches.Reverse();
        return matches;
    }

    private static int CountWords(ReadOnlySpan<Token> tokens)
    {
        int count = 0;
        foreach (Token token in tokens)
            count += token.IsWord ? 1 : 0;
        return count;
    }

    private static List<Token> Split(string text, Dictionary<string, int> ids)
    {
        var known = ids.GetAlternateLookup<ReadOnlySpan<char>>();
        var tokens = new List<Token>();
        for (int start = 0, end; start < text.Length; start = end)
        {
            end = start;
            if (char.IsWhiteSpace(text[start]))
            {
                while (end < text.Length && char.IsWhiteSpace(text[end]))
                    end++;
                tokens.Add(new(start, end - start, WhiteSpace, false));
                continue;
            }

            bool isWord = TryReadWordCharacter(text, ref end);
            if (isWord)
            {
                while (end < text.Length)
                {
                    int next = end + (text[end] is '\'' or '\u2019' ? 1 : 0);
                    if (!TryReadWordCharacter(text, ref next))
                        break;
                    end = next;
                }
            }

            ReadOnlySpan<char> token = text.AsSpan(start, end - start);
            if (!known.TryGetValue(token, out int id))
                known[token] = id = ids.Count + 1;
            tokens.Add(new(start, end - start, id, isWord));
        }

        return tokens;
    }

    // Leaves the position behind the character when it is one of a word, and at the least behind the first one.
    private static bool TryReadWordCharacter(string text, ref int position)
    {
        if (position >= text.Length)
            return false;
        Rune.DecodeFromUtf16(text.AsSpan(position), out Rune rune, out int length);
        position += length;
        return Rune.IsLetterOrDigit(rune)
            || Rune.GetUnicodeCategory(rune)
                is UnicodeCategory.NonSpacingMark
                    or UnicodeCategory.SpacingCombiningMark
                    or UnicodeCategory.EnclosingMark
                    or UnicodeCategory.ConnectorPunctuation;
    }

    private readonly record struct Token(int Start, int Length, int Id, bool IsWord)
    {
        internal int End => Start + Length;
    }

    private readonly record struct Match(int Old, int New, int Length);
}
