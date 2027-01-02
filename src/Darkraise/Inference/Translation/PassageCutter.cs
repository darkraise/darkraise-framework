using Darkraise.Inference.Tokenization;

namespace Darkraise.Inference.Translation;

/// <summary>Cuts a passage where that harms its meaning least, never inside a token.</summary>
internal static class PassageCutter
{
    /// <summary>The ways to cut, from the best one to the last resort.</summary>
    internal static IReadOnlyList<Func<Passage, IEnumerable<Passage>>> Ways { get; } =
    [
        Sentences,
        static passage => CutAt(passage, IsBetweenClauses),
        static passage => CutAt(passage, static (text, place) => char.IsWhiteSpace(text[place])),
        static passage => CutAt(passage, static (text, place) => !char.IsLowSurrogate(text[place])),
    ];

    /// <summary>The sentences of a passage, without the white space between them.</summary>
    internal static IEnumerable<Passage> Sentences(Passage passage) =>
        SentenceSplitter
            .Split(passage.WithoutTokens())
            .Select(sentence => passage.Slice(passage.Start + sentence.Start.Value, passage.Start + sentence.End.Value));

    /// <summary>What stands between the tags of a passage, without the white space around it.</summary>
    internal static IEnumerable<Passage> BetweenTags(Passage passage)
    {
        int start = passage.Start;
        foreach (KeptToken tag in passage.Tokens.Where(token => token.IsTag))
        {
            if (tag.Start > start)
                yield return passage.Slice(start, tag.Start).Trim();
            start = tag.End;
        }

        if (passage.End > start)
            yield return passage.Slice(start, passage.End).Trim();
    }

    private static bool IsBetweenClauses(char[] text, int place) =>
        char.IsWhiteSpace(text[place])
        && (text[place - 1] is ',' or ';' or ':' || place + 1 < text.Length && text[place + 1] is '-' or '–' or '—');

    /// <param name="passage">The passage.</param>
    /// <param name="isEnd">Whether a part can end before a place of <see cref="Passage.WithoutTokens"/>.</param>
    private static IEnumerable<Passage> CutAt(Passage passage, Func<char[], int, bool> isEnd)
    {
        char[] text = passage.WithoutTokens();
        int start = passage.Start,
            token = 0;
        for (int place = passage.Start + 1; place <= passage.End; place++)
        {
            while (token < passage.Tokens.Length && passage.Tokens[token].End <= place)
                token++;
            bool isInside = token < passage.Tokens.Length && passage.Tokens[token].Start < place;
            if (isInside || place < passage.End && !isEnd(text, place - passage.Start))
                continue;
            Passage part = passage.Slice(start, place).Trim();
            if (part.End > part.Start)
                yield return part;
            start = place;
        }
    }
}
