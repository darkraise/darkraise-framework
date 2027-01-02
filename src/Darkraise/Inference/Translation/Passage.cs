using System.Text;

namespace Darkraise.Inference.Translation;

/// <summary>What a token is, by the markers that models are trained with. Of two at the same place the first kind counts.</summary>
internal enum TokenKind
{
    /// <summary>A tag of the text's form, which keeps its order.</summary>
    Tag,

    /// <summary>A value that is computed.</summary>
    Formula,

    /// <summary>A value.</summary>
    Value,
}

/// <summary>A place in a text that the model does not translate.</summary>
/// <param name="Start">Its first character.</param>
/// <param name="Length">Its characters, at least one.</param>
/// <param name="Kind">What it is.</param>
/// <param name="Translation">What the translation has for it; null for the same characters.</param>
internal readonly record struct KeptToken(int Start, int Length, TokenKind Kind, string? Translation = null)
{
    internal int End => Start + Length;

    internal bool IsTag => Kind == TokenKind.Tag;
}

/// <summary>A stretch of a text with the tokens in it. It never begins or ends inside a token.</summary>
/// <param name="text">The whole text.</param>
/// <param name="start">Its first character.</param>
/// <param name="end">The place after its last one.</param>
/// <param name="tokens">The tokens in the stretch, by their places in the whole text and in their order.</param>
internal sealed class Passage(string text, int start, int end, KeptToken[] tokens)
{
    // The sentence splitter lets a sentence begin with the first of the two, and neither is a letter or ends a sentence.
    private const char TokenStart = '⦃';
    private const char TokenRest = '⦄';

    internal string Text { get; } = text;

    internal int Start { get; } = start;

    internal int End { get; } = end;

    internal KeptToken[] Tokens { get; } = tokens;

    /// <summary>The stretches before, between and after the tokens, also the empty ones.</summary>
    internal IEnumerable<(int Start, int End)> Gaps
    {
        get
        {
            int from = Start;
            foreach (KeptToken token in Tokens)
            {
                yield return (from, token.Start);
                from = token.End;
            }

            yield return (from, End);
        }
    }

    /// <summary>Whether there is a letter outside the tokens.</summary>
    internal bool HasLetters
    {
        get
        {
            foreach ((int from, int to) in Gaps)
            {
                foreach (Rune rune in Text.AsSpan(from, to - from).EnumerateRunes())
                {
                    if (Rune.IsLetter(rune))
                        return true;
                }
            }

            return false;
        }
    }

    /// <summary>A part of it, by places in the whole text.</summary>
    internal Passage Slice(int from, int to)
    {
        int first = FirstTokenFrom(from);
        return new Passage(Text, from, to, Tokens[first..Math.Max(first, FirstTokenFrom(to))]);
    }

    /// <summary>It without the white space at its ends that is not a part of a token.</summary>
    internal Passage Trim()
    {
        int from = Start,
            to = End;
        int first = Tokens.Length > 0 ? Tokens[0].Start : to,
            last = Tokens.Length > 0 ? Tokens[^1].End : from;
        while (from < first && char.IsWhiteSpace(Text[from]))
            from++;
        while (to > Math.Max(last, from) && char.IsWhiteSpace(Text[to - 1]))
            to--;
        return new Passage(Text, from, to, Tokens);
    }

    /// <summary>Its characters, with signs that belong to no word in place of the tokens' own.</summary>
    internal char[] WithoutTokens()
    {
        char[] characters = Text.AsSpan(Start, End - Start).ToArray();
        foreach (KeptToken token in Tokens)
        {
            characters.AsSpan(token.Start - Start, token.Length).Fill(TokenRest);
            characters[token.Start - Start] = TokenStart;
        }

        return characters;
    }

    public override string ToString() => Text[Start..End];

    private int FirstTokenFrom(int place)
    {
        int low = 0,
            high = Tokens.Length;
        while (low < high)
        {
            int middle = (low + high) / 2;
            if (Tokens[middle].Start < place)
                low = middle + 1;
            else
                high = middle;
        }

        return low;
    }
}
