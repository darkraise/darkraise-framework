namespace Darkraise.Inference.Running;

/// <summary>The tokens of a text and which of them belong to its words.</summary>
/// <param name="Tokens">The tokens, without those that frame a text.</param>
/// <param name="Words">For each word the place of its first token and the place behind its last one; equal without tokens.</param>
internal sealed record WordTokens(int[] Tokens, IReadOnlyList<(int First, int End)> Words)
{
    internal bool HasTokens(int word) => Words[word].First < Words[word].End;
}

/// <summary>A part of a text that a model reads at once.</summary>
/// <param name="FirstWord">The first word in it.</param>
/// <param name="EndWord">The word behind the last one.</param>
/// <param name="FirstToken">The first token.</param>
/// <param name="EndToken">The token behind the last one.</param>
internal readonly record struct TextWindow(int FirstWord, int EndWord, int FirstToken, int EndToken);

/// <summary>Cuts texts that are longer than a model can read into parts that share some words.</summary>
internal static class TextWindows
{
    private const int SharedWords = 32;

    /// <param name="text">The text.</param>
    /// <param name="mostTokens">The most tokens of a part.</param>
    /// <returns>The parts. Every word is in one of them; only of a word longer than a part the rest of its tokens is left out.</returns>
    internal static List<TextWindow> Cut(WordTokens text, int mostTokens)
    {
        IReadOnlyList<(int First, int End)> words = text.Words;
        if (text.Tokens.Length <= mostTokens)
            return [new TextWindow(0, words.Count, 0, text.Tokens.Length)];

        List<TextWindow> windows = [];
        int start = 0;
        while (start < words.Count)
        {
            int first = words[start].First,
                end = start,
                last = first;
            while (end < words.Count && words[end].End - first <= mostTokens)
                last = Math.Max(last, words[end++].End);
            if (end == start)
            {
                end++;
                last = first + mostTokens;
            }

            windows.Add(new TextWindow(start, end, first, last));
            if (end == words.Count)
                break;
            start = Math.Max(start + 1, end - Math.Min(SharedWords, (end - start) / 2));
        }

        return windows.Count > 0 ? windows : [new TextWindow(0, 0, 0, mostTokens)];
    }

    /// <summary>For each word the window that has the most words between it and the place of a cut; the first of two equal ones.</summary>
    internal static int[] Choose(IReadOnlyList<TextWindow> windows, int words)
    {
        int[] chosen = new int[words],
            distances = new int[words];
        Array.Fill(distances, -1);
        for (int i = 0; i < windows.Count; i++)
        {
            (int first, int end) = (windows[i].FirstWord, windows[i].EndWord);
            for (int word = first; word < end; word++)
            {
                int left = first == 0 ? int.MaxValue : word - first,
                    right = end == words ? int.MaxValue : end - 1 - word,
                    distance = Math.Min(left, right);
                if (distance > distances[word])
                    (chosen[word], distances[word]) = (i, distance);
            }
        }

        return chosen;
    }
}
