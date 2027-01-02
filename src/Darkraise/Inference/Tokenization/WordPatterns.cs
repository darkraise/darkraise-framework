namespace Darkraise.Inference.Tokenization;

/// <summary>The length of what a pattern matches at the beginning of a text that is not empty, or 0.</summary>
internal delegate int WordPattern(ReadOnlySpan<PlacedCharacter> text);

/// <summary>
/// The patterns by which published tokenizers cut a text, written by hand. They are known by their text alone: no pattern of a
/// file is ever compiled.
/// </summary>
internal static class WordPatterns
{
    private const string Words =
        @"(?i:'s|'t|'re|'ve|'m|'ll|'d)|[^\r\n\p{L}\p{N}]?\p{L}+|\p{N}@| ?[^\s\p{L}\p{N}]+[\r\n]*|\s*[\r\n]+|\s+(?!\S)|\s+";

    private const string WordsWithMarks =
        @"(?i:'s|'t|'re|'ve|'m|'ll|'d)|[^\r\n\p{L}\p{N}]?[\p{L}\p{M}]+|\p{N}| ?[^\s\p{L}\p{M}\p{N}]+[\r\n]*|\s*[\r\n]+|\s+(?!\S)|\s+";

    private const string HunyuanWords =
        "[!\"#$%&'()*+,\\-./:;<=>?@\\[\\\\\\]^_`{|}~][A-Za-z]+"
        + @"|[^\r\n\p{L}\p{P}\p{S}]?[\p{L}\p{M}]+| ?[\p{P}\p{S}]+[\r\n]*|\s*[\r\n]+|\s+(?!\S)|\s+";

    private const string Ideographs = "[一-龥\u3040-\u309F\u30A0-\u30FF]+";

    /// <summary><c>'s|'t|'re|'ve|'m|'ll|'d| ?\p{L}+| ?\p{N}+| ?[^\s\p{L}\p{N}]+|\s+(?!\S)|\s+</c></summary>
    internal static WordPattern Gpt2 { get; } = MatchGpt2;

    /// <summary>The pattern of Qwen 2 and 3: every digit is a word.</summary>
    internal static WordPattern Qwen2 { get; } = text => MatchWords(text, 1, CharacterKinds.Letter);

    /// <summary>The pattern of Qwen 3.5: that of Qwen 2, and the marks of a letter belong to its word.</summary>
    internal static WordPattern Qwen35 { get; } = text => MatchWords(text, 1, CharacterKinds.Letter | CharacterKinds.Mark);

    /// <summary>The pattern of Llama 3: up to three digits are a word.</summary>
    internal static WordPattern Llama3 { get; } = text => MatchWords(text, 3, CharacterKinds.Letter);

    /// <summary>The three patterns of HunYuan, one after the other.</summary>
    internal static IReadOnlyList<WordPattern> Hunyuan { get; } = [Numbers(3), MatchIdeographs, MatchHunyuan];

    /// <summary>Runs of numbers up to a length.</summary>
    internal static WordPattern Numbers(int most) => text => MatchNumbers(text, most);

    /// <summary>The pattern that a file writes so, or null for an unknown one.</summary>
    internal static WordPattern? Find(string regex) =>
        // HunYuan's file has the two characters themselves where the others have their signs.
        regex.Replace("\r", @"\r").Replace("\n", @"\n") switch
        {
            var text when text == Words.Replace("@", "") => Qwen2,
            var text when text == Words.Replace("@", "{1,3}") => Llama3,
            WordsWithMarks => Qwen35,
            @"\p{N}{1,3}" => Hunyuan[0],
            Ideographs => Hunyuan[1],
            HunyuanWords => Hunyuan[2],
            @"\p{N}" => Numbers(1),
            _ => null,
        };

    private static int MatchGpt2(ReadOnlySpan<PlacedCharacter> text)
    {
        int length = MatchContraction(text, ignoresCase: false);
        if (length > 0)
            return length;
        int start = text[0].CodePoint == ' ' && text.Length > 1 ? 1 : 0;
        CharacterKinds kind = CharacterKind.Of(text[start].CodePoint);
        return kind == CharacterKinds.Space
            ? MatchSpaces(text, endsAtNewline: false)
            : Run(
                text,
                start + 1,
                kind is CharacterKinds.Letter or CharacterKinds.Number
                    ? kind
                    : ~(CharacterKinds.Letter | CharacterKinds.Number | CharacterKinds.Space)
            );
    }

    private static int MatchWords(ReadOnlySpan<PlacedCharacter> text, int digits, CharacterKinds letters)
    {
        int length = MatchContraction(text, ignoresCase: true);
        if (length > 0)
            return length;
        int first = text[0].CodePoint;
        CharacterKinds kind = CharacterKind.Of(first);
        if ((kind & letters) != 0)
            return Run(text, 1, letters);
        if (kind == CharacterKinds.Number)
            return MatchNumbers(text, digits);
        if (!CharacterKind.IsNewline(first) && Is(text, 1, letters))
            return Run(text, 2, letters);
        length = MatchSigns(text, ~(letters | CharacterKinds.Number | CharacterKinds.Space));
        return length > 0 ? length : MatchSpaces(text, endsAtNewline: true);
    }

    private static int MatchHunyuan(ReadOnlySpan<PlacedCharacter> text)
    {
        const CharacterKinds letters = CharacterKinds.Letter | CharacterKinds.Mark;
        const CharacterKinds signs = CharacterKinds.Punctuation | CharacterKinds.Symbol;
        int first = text[0].CodePoint;
        CharacterKinds kind = CharacterKind.Of(first);
        if (first < 0x80 && (kind & signs) != 0 && text.Length > 1 && IsAsciiLetter(text[1].CodePoint))
        {
            int end = 2;
            while (end < text.Length && IsAsciiLetter(text[end].CodePoint))
                end++;
            return end;
        }

        if ((kind & letters) != 0)
            return Run(text, 1, letters);
        if ((kind & signs) == 0 && !CharacterKind.IsNewline(first) && Is(text, 1, letters))
            return Run(text, 2, letters);
        int length = MatchSigns(text, signs);
        if (length > 0)
            return length;
        return kind == CharacterKinds.Space ? MatchSpaces(text, endsAtNewline: true) : 0;
    }

    private static int MatchIdeographs(ReadOnlySpan<PlacedCharacter> text)
    {
        int end = 0;
        while (end < text.Length && text[end].CodePoint is (>= 0x4E00 and <= 0x9FA5) or (>= 0x3040 and <= 0x30FF))
            end++;
        return end;
    }

    private static int MatchNumbers(ReadOnlySpan<PlacedCharacter> text, int most) =>
        Run(text[..Math.Min(text.Length, most)], 0, CharacterKinds.Number);

    /// <summary>Signs with one space before them and the ends of lines behind them.</summary>
    private static int MatchSigns(ReadOnlySpan<PlacedCharacter> text, CharacterKinds signs)
    {
        int start = text[0].CodePoint == ' ' ? 1 : 0;
        if (!Is(text, start, signs))
            return 0;
        int end = Run(text, start + 1, signs);
        while (end < text.Length && CharacterKind.IsNewline(text[end].CodePoint))
            end++;
        return end;
    }

    /// <summary>
    /// <c>\s*[\r\n]+</c> if asked for, then <c>\s+(?!\S)|\s+</c>: the last space before a word is left to the word.
    /// </summary>
    private static int MatchSpaces(ReadOnlySpan<PlacedCharacter> text, bool endsAtNewline)
    {
        int end = Run(text, 1, CharacterKinds.Space);
        for (int i = end; endsAtNewline && i > 0; i--)
        {
            if (CharacterKind.IsNewline(text[i - 1].CodePoint))
                return i;
        }

        return end == text.Length || end == 1 ? end : end - 1;
    }

    private static int MatchContraction(ReadOnlySpan<PlacedCharacter> text, bool ignoresCase)
    {
        if (text[0].CodePoint != '\'' || text.Length < 2)
            return 0;
        int first = Fold(text[1].CodePoint);
        if (first is 's' or 't' or 'm' or 'd')
            return 2;
        int second = text.Length > 2 ? Fold(text[2].CodePoint) : 0;
        return (first, second) is ('r' or 'v', 'e') or ('l', 'l') ? 3 : 0;

        // The long s is the only other character that a regular expression reads as one of these letters.
        int Fold(int codePoint) =>
            !ignoresCase ? codePoint
            : codePoint is >= 'A' and <= 'Z' ? codePoint | 0x20
            : codePoint == 'ſ' ? 's'
            : codePoint;
    }

    private static bool IsAsciiLetter(int codePoint) => (codePoint | 0x20) is >= 'a' and <= 'z';

    private static bool Is(ReadOnlySpan<PlacedCharacter> text, int place, CharacterKinds kinds) =>
        place < text.Length && (CharacterKind.Of(text[place].CodePoint) & kinds) != 0;

    private static int Run(ReadOnlySpan<PlacedCharacter> text, int from, CharacterKinds kinds)
    {
        while (Is(text, from, kinds))
            from++;
        return from;
    }
}
