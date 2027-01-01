using System.Runtime.InteropServices;

namespace Darkraise.Inference.Tokenization;

/// <summary>Cuts a word, at first the whole text, into smaller ones, and may drop or add characters. Thread-safe.</summary>
internal abstract class WordSplitter
{
    /// <summary>Adds the parts of a word, which is not empty.</summary>
    internal abstract void Split(ReadOnlySpan<PlacedCharacter> word, WordList parts, CancellationToken cancellationToken);
}

/// <summary>Makes a word of everything that a pattern matches, and of each run between two matches.</summary>
internal sealed class PatternSplitter(WordPattern pattern) : WordSplitter
{
    internal override void Split(ReadOnlySpan<PlacedCharacter> word, WordList parts, CancellationToken cancellationToken)
    {
        int unmatched = 0;
        int steps = 0;
        for (int at = 0; at < word.Length; )
        {
            if (++steps % 4096 == 0)
                cancellationToken.ThrowIfCancellationRequested();
            int length = pattern(word[at..]);
            if (length == 0)
            {
                at++;
                continue;
            }

            parts.Add(word[unmatched..at]);
            parts.Add(word.Slice(at, length));
            at += length;
            unmatched = at;
        }

        parts.Add(word[unmatched..]);
    }
}

/// <summary>Drops the white space, and makes a word of each punctuation mark if asked for, as BERT does.</summary>
internal sealed class SpaceSplitter(bool isolatesPunctuation) : WordSplitter
{
    internal override void Split(ReadOnlySpan<PlacedCharacter> word, WordList parts, CancellationToken cancellationToken)
    {
        int start = 0;
        for (int i = 0; i < word.Length; i++)
        {
            if (i % 4096 == 0)
                cancellationToken.ThrowIfCancellationRequested();
            CharacterKinds kind = CharacterKind.Of(word[i].CodePoint);
            // The symbols of ASCII, such as the plus, count as punctuation.
            bool isMark =
                isolatesPunctuation
                && (kind == CharacterKinds.Punctuation || (kind == CharacterKinds.Symbol && word[i].CodePoint < 0x80));
            if (!isMark && kind != CharacterKinds.Space)
                continue;
            parts.Add(word[start..i]);
            if (isMark)
                parts.Add(word.Slice(i, 1));
            start = i + 1;
        }

        parts.Add(word[start..]);
    }
}

/// <summary>Puts a space before a word that has none, as some models of the GPT-2 form are trained.</summary>
internal sealed class LeadingSpaceSplitter : WordSplitter
{
    internal override void Split(ReadOnlySpan<PlacedCharacter> word, WordList parts, CancellationToken cancellationToken) =>
        parts.Add(word[0].CodePoint == ' ' ? word : [new PlacedCharacter(' ', word[0].Start, word[0].Start), .. word]);
}

/// <summary>Where a <see cref="SpaceSignSplitter"/> puts a <c>▁</c> before a word that has none.</summary>
internal enum LeadingSign
{
    Always,

    /// <summary>Only at the beginning of the whole text.</summary>
    First,
    Never,
}

/// <summary>Writes a <c>▁</c> for each space, and begins a new word with each of them if asked for.</summary>
internal sealed class SpaceSignSplitter(LeadingSign leading, bool splits) : WordSplitter
{
    internal override void Split(ReadOnlySpan<PlacedCharacter> word, WordList parts, CancellationToken cancellationToken)
    {
        List<PlacedCharacter> signed = new(word.Length + 1);
        PlacedCharacter first = word[0];
        if (
            first.CodePoint is not (' ' or SentencePieceModel.Space)
            && (leading == LeadingSign.Always || (leading == LeadingSign.First && first.Start == 0))
        )
            signed.Add(new PlacedCharacter(SentencePieceModel.Space, first.Start, first.Start));
        foreach (PlacedCharacter character in word)
            signed.Add(character.CodePoint == ' ' ? character.Part(SentencePieceModel.Space) : character);

        ReadOnlySpan<PlacedCharacter> rest = CollectionsMarshal.AsSpan(signed);
        int start = 0;
        for (int i = 1; splits && i < rest.Length; i++)
        {
            if (i % 4096 == 0)
                cancellationToken.ThrowIfCancellationRequested();
            if (rest[i].CodePoint != SentencePieceModel.Space)
                continue;
            parts.Add(rest[start..i]);
            start = i;
        }

        parts.Add(rest[start..]);
    }
}
