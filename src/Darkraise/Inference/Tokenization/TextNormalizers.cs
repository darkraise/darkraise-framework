using System.Runtime.InteropServices;
using System.Text;
using Darkraise.Text.Unicode;

namespace Darkraise.Inference.Tokenization;

/// <summary>Changes the characters of a text before it is cut. Every character keeps the place that it stands for. Thread-safe.</summary>
internal abstract class TextNormalizer
{
    /// <summary>The changed text; the list that was given may be changed and returned.</summary>
    internal abstract List<PlacedCharacter> Apply(List<PlacedCharacter> text, CancellationToken cancellationToken);

    private protected static void Check(int step, CancellationToken cancellationToken)
    {
        if (step % 4096 == 0)
            cancellationToken.ThrowIfCancellationRequested();
    }
}

/// <summary>The canonical forms NFC and NFD.</summary>
internal sealed class CanonicalNormalizer(bool composes) : TextNormalizer
{
    internal override List<PlacedCharacter> Apply(List<PlacedCharacter> text, CancellationToken cancellationToken)
    {
        int limit = composes ? Normalization.FirstMark : Normalization.FirstDecomposed;
        bool isNormal = true;
        foreach (PlacedCharacter character in text)
            isNormal &= character.CodePoint < limit;
        if (isNormal)
            return text;

        Watch watch = new(cancellationToken);
        List<PlacedCharacter> changed = new(text.Count);
        for (int i = 0; i < text.Count; i++)
        {
            watch.Pace(i);
            Normalization.Decompose(text[i], changed, watch);
        }

        Normalization.Order(changed, watch);
        if (composes)
            Normalization.Compose(changed, watch);
        return changed;
    }

    private readonly struct Watch(CancellationToken cancellationToken) : INormalizationWatch
    {
        public void Pace(int index) => Check(index, cancellationToken);

        public void Allocate(long bytes) { }
    }
}

/// <summary>Writes small letters, each character by itself.</summary>
internal sealed class LowercaseNormalizer : TextNormalizer
{
    internal override List<PlacedCharacter> Apply(List<PlacedCharacter> text, CancellationToken cancellationToken)
    {
        List<PlacedCharacter> changed = new(text.Count);
        for (int i = 0; i < text.Count; i++)
        {
            Check(i, cancellationToken);
            PlacedCharacter character = text[i];
            switch (character.CodePoint)
            {
                // The invariant mapping leaves these two alone.
                case 'İ':
                    changed.Add(character.Part('i'));
                    changed.Add(character.Part('\u0307'));
                    break;
                case '\u212A':
                    changed.Add(character.Part('k'));
                    break;
                default:
                    changed.Add(character.Part(Rune.ToLowerInvariant(new Rune(character.CodePoint)).Value));
                    break;
            }
        }

        return changed;
    }
}

/// <summary>Drops marks. The character before one takes its place in.</summary>
/// <param name="removesAll">Whether every mark is dropped, and not only those without a width of their own.</param>
internal sealed class MarkRemover(bool removesAll = false) : TextNormalizer
{
    internal override List<PlacedCharacter> Apply(List<PlacedCharacter> text, CancellationToken cancellationToken)
    {
        int write = 0;
        for (int i = 0; i < text.Count; i++)
        {
            Check(i, cancellationToken);
            PlacedCharacter character = text[i];
            GeneralCategory category = UnicodeProperties.GetGeneralCategory(character.CodePoint);
            bool isRemoved = removesAll
                ? category is >= GeneralCategory.Mc and <= GeneralCategory.Mn
                : category == GeneralCategory.Mn;
            if (!isRemoved)
                text[write++] = character;
            else if (write > 0)
                text[write - 1] = text[write - 1].Join(character, text[write - 1].CodePoint);
        }

        text.RemoveRange(write, text.Count - write);
        return text;
    }
}

/// <summary>Puts a text before one that is not empty.</summary>
internal sealed class PrefixNormalizer(string prefix) : TextNormalizer
{
    private readonly int[] _prefix = [.. prefix.EnumerateRunes().Select(rune => rune.Value)];

    internal override List<PlacedCharacter> Apply(List<PlacedCharacter> text, CancellationToken cancellationToken)
    {
        if (text.Count > 0)
        {
            int start = text[0].Start;
            text.InsertRange(0, _prefix.Select(codePoint => new PlacedCharacter(codePoint, start, start)));
        }

        return text;
    }
}

/// <summary>Writes a text wherever another one stands, or wherever that one stands several times in a row.</summary>
internal sealed class ReplacingNormalizer(string pattern, string content, bool replacesRuns = false) : TextNormalizer
{
    private readonly int[] _pattern = [.. pattern.EnumerateRunes().Select(rune => rune.Value)];

    /// <summary>Whether no space is left behind it.</summary>
    internal bool RemovesSpaces { get; } = pattern == " " && !replacesRuns && !content.Contains(' ', StringComparison.Ordinal);

    private readonly int[] _content = [.. content.EnumerateRunes().Select(rune => rune.Value)];

    internal override List<PlacedCharacter> Apply(List<PlacedCharacter> text, CancellationToken cancellationToken)
    {
        List<PlacedCharacter> changed = new(text.Count);
        ReadOnlySpan<PlacedCharacter> rest = CollectionsMarshal.AsSpan(text);
        for (int step = 0; !rest.IsEmpty; step++)
        {
            Check(step, cancellationToken);
            int length = 0;
            if (replacesRuns)
            {
                while (IsPattern(rest[length..]))
                    length += _pattern.Length;
                if (length == _pattern.Length)
                    length = 0;
            }
            else if (IsPattern(rest))
                length = _pattern.Length;

            if (length == 0)
            {
                changed.Add(rest[0]);
                rest = rest[1..];
                continue;
            }

            foreach (int codePoint in _content)
                changed.Add(rest[0].Join(rest[length - 1], codePoint));
            rest = rest[length..];
        }

        return changed;
    }

    private bool IsPattern(ReadOnlySpan<PlacedCharacter> text)
    {
        if (text.Length < _pattern.Length)
            return false;
        for (int i = 0; i < _pattern.Length; i++)
        {
            if (text[i].CodePoint != _pattern[i])
                return false;
        }

        return true;
    }
}

/// <summary>Drops the white space at the ends.</summary>
internal sealed class TrimmingNormalizer(bool atStart, bool atEnd) : TextNormalizer
{
    internal override List<PlacedCharacter> Apply(List<PlacedCharacter> text, CancellationToken cancellationToken)
    {
        int start = 0;
        int end = text.Count;
        while (atEnd && end > 0 && CharacterKind.IsSpace(text[end - 1].CodePoint))
            end--;
        while (atStart && start < end && CharacterKind.IsSpace(text[start].CodePoint))
            start++;
        text.RemoveRange(end, text.Count - end);
        text.RemoveRange(0, start);
        return text;
    }
}

/// <summary>Drops what cannot be seen, writes plain spaces, and puts spaces around ideographs if asked for, as BERT does.</summary>
internal sealed class BertNormalizer(bool cleans, bool isolatesIdeographs) : TextNormalizer
{
    internal override List<PlacedCharacter> Apply(List<PlacedCharacter> text, CancellationToken cancellationToken)
    {
        List<PlacedCharacter> changed = new(text.Count);
        for (int i = 0; i < text.Count; i++)
        {
            Check(i, cancellationToken);
            PlacedCharacter character = text[i];
            int codePoint = character.CodePoint;
            if (cleans)
            {
                if (CharacterKind.IsSpace(codePoint) && codePoint is not ('\v' or '\f' or 0x85))
                    character = character.Part(' ');
                else if (
                    codePoint == Rune.ReplacementChar.Value
                    || UnicodeProperties.GetGeneralCategory(codePoint)
                        is GeneralCategory.Cc
                            or GeneralCategory.Cf
                            or GeneralCategory.Co
                )
                    continue;
            }

            if (!isolatesIdeographs || !IsIdeograph(codePoint))
            {
                changed.Add(character);
                continue;
            }

            changed.Add(new PlacedCharacter(' ', character.Start, character.Start));
            changed.Add(character);
            changed.Add(new PlacedCharacter(' ', character.End, character.End));
        }

        return changed;
    }

    private static bool IsIdeograph(int codePoint) =>
        codePoint
            is (>= 0x4E00 and <= 0x9FFF)
                or (>= 0x3400 and <= 0x4DBF)
                or (>= 0x20000 and <= 0x2A6DF)
                or (>= 0x2A700 and <= 0x2B73F)
                or (>= 0x2B740 and <= 0x2B81F)
                or (>= 0x2B920 and <= 0x2CEAF)
                or (>= 0xF900 and <= 0xFAFF)
                or (>= 0x2F800 and <= 0x2FA1F);
}

/// <summary>
/// The character map of a SentencePiece model as the library <c>tokenizers</c> applies it, which is not as SentencePiece does:
/// what a reader sees as one character is replaced as a whole if it is short, and else each of its characters alone.
/// </summary>
internal sealed class CharacterMapNormalizer(CharacterMap map) : TextNormalizer
{
    private const int MostBytesOfAWhole = 5;

    internal override List<PlacedCharacter> Apply(List<PlacedCharacter> text, CancellationToken cancellationToken)
    {
        List<PlacedCharacter> changed = new(text.Count);
        ReadOnlySpan<PlacedCharacter> rest = CollectionsMarshal.AsSpan(text);
        Span<byte> bytes = stackalloc byte[MostBytesOfAWhole + 4];
        foreach (TextRange whole in Graphemes.Enumerate(PlacedCharacter.Write(text), cancellationToken))
        {
            int count = 0;
            int length = 0;
            for (int unit = 0; unit < whole.Length; count++)
            {
                Rune rune = new(rest[count].CodePoint);
                unit += rune.Utf16SequenceLength;
                if (length <= MostBytesOfAWhole)
                    length += rune.EncodeToUtf8(bytes[length..]);
            }

            if (length > MostBytesOfAWhole || !Replace(bytes[..length], rest[0].Join(rest[count - 1], 0), changed))
            {
                foreach (PlacedCharacter character in rest[..count])
                {
                    length = new Rune(character.CodePoint).EncodeToUtf8(bytes);
                    if (!Replace(bytes[..length], character, changed))
                        changed.Add(character);
                }
            }

            rest = rest[count..];
        }

        return changed;
    }

    private bool Replace(ReadOnlySpan<byte> text, PlacedCharacter place, List<PlacedCharacter> changed)
    {
        if (!map.StartsWithRule(text, out ReadOnlySpan<byte> replacement))
            return false;
        while (!replacement.IsEmpty)
        {
            Rune.DecodeFromUtf8(replacement, out Rune rune, out int length);
            changed.Add(place.Part(rune.Value));
            replacement = replacement[length..];
        }

        return true;
    }
}
