using System.Buffers;
using System.Runtime.InteropServices;
using System.Text;

namespace Darkraise.Inference.Tokenization;

/// <summary>A token that stands for its text as a whole, such as <c>&lt;|im_start|&gt;</c>.</summary>
/// <param name="Text">How it is written.</param>
/// <param name="Token">Its number.</param>
/// <param name="IsControl">Whether it steers the model and is no part of an answer's text.</param>
internal sealed record SpecialToken(string Text, int Token, bool IsControl)
{
    /// <summary>Whether white space before it belongs to it.</summary>
    internal bool TakesSpaceBefore { get; init; }

    /// <summary>Whether white space behind it belongs to it.</summary>
    internal bool TakesSpaceAfter { get; init; }

    /// <summary>Whether it is a word that was added to the vocabulary, and no sign for the model.</summary>
    internal bool IsWord { get; init; }

    /// <summary>Whether it is a piece of plain text, such as a few line breaks, that is found wherever a text has it.</summary>
    internal bool IsContent { get; init; }

    /// <summary>Whether a word is looked for after the normalizers changed the text, and its own text as well.</summary>
    internal bool IsNormalized { get; init; }
}

/// <summary>Finds special tokens in the parts of a text that may have them. Thread-safe.</summary>
internal sealed class SpecialTokenFinder
{
    private readonly Dictionary<int, SpecialToken> _tokens;
    private readonly ByteTrie _texts;
    private readonly SearchValues<char> _firstUnits;

    internal SpecialTokenFinder(IReadOnlyList<SpecialToken> tokens, CancellationToken cancellationToken)
    {
        _tokens = tokens.ToDictionary(token => token.Token);
        // The keys are the UTF-16 units as they lie in memory, so nothing of a text has to be encoded for a search.
        _texts = ByteTrie.Create(
            [.. tokens.Select(token => (MemoryMarshal.AsBytes(token.Text.AsSpan()).ToArray(), token.Token))],
            cancellationToken
        );
        _firstUnits = SearchValues.Create([.. tokens.Select(token => token.Text[0]).Distinct()]);
    }

    /// <summary>The next special token that lies in one of the ranges, the longest of those that begin at one place.</summary>
    /// <param name="text">The whole text.</param>
    /// <param name="from">Where to search from.</param>
    /// <param name="ranges">Where a token may be, in rising order.</param>
    /// <param name="range">The range that the search is in; it only rises.</param>
    /// <param name="start">Where the token begins.</param>
    internal SpecialToken? Next(ReadOnlySpan<char> text, int from, IReadOnlyList<Range> ranges, ref int range, out int start)
    {
        for (; range < ranges.Count; range++)
        {
            (int offset, int length) = ranges[range].GetOffsetAndLength(text.Length);
            ReadOnlySpan<char> part = text[..(offset + length)];
            start = Math.Max(from, offset);
            while (start < part.Length)
            {
                int found = part[start..].IndexOfAny(_firstUnits);
                if (found < 0)
                    break;
                start += found;
                if (_texts.LongestPrefix(MemoryMarshal.AsBytes(part[start..]), out int token) > 0)
                    return _tokens[token];
                start++;
            }
        }

        start = text.Length;
        return null;
    }
}
