using System.Text;
using Darkraise.Inference.Tokenization;

namespace Darkraise.Proofreading;

/// <summary>Whole sentences of a passage, without the white space around them.</summary>
internal readonly record struct PassagePart(int Passage, int Start, string Text)
{
    /// <summary>Cuts a passage between sentences. What has no letter is left out, because there is nothing to correct in it.</summary>
    /// <param name="passage">The number of the passage.</param>
    /// <param name="text">The passage.</param>
    /// <param name="length">
    /// The length up to which sentences stay together; 0 for one sentence each. A longer sentence is a part of its own.
    /// </param>
    internal static IEnumerable<PassagePart> Cut(int passage, string text, int length)
    {
        int start = 0,
            end = 0;
        foreach (Range sentence in SentenceSplitter.Split(text))
        {
            if (end > 0 && sentence.End.Value - start > length)
            {
                if (HasLetter(text.AsSpan(start..end)))
                    yield return new PassagePart(passage, start, text[start..end]);
                start = end;
            }

            start = start == end ? sentence.Start.Value : start;
            end = sentence.End.Value;
        }

        if (HasLetter(text.AsSpan(start..end)))
            yield return new PassagePart(passage, start, text[start..end]);
    }

    internal static bool HasLetter(ReadOnlySpan<char> text)
    {
        foreach (Rune rune in text.EnumerateRunes())
        {
            if (Rune.IsLetter(rune))
                return true;
        }

        return false;
    }
}
