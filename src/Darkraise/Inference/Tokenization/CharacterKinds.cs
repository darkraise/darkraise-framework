using Darkraise.Text.Unicode;

namespace Darkraise.Inference.Tokenization;

/// <summary>The classes that the patterns of published tokenizers tell apart.</summary>
[Flags]
internal enum CharacterKinds
{
    /// <summary><c>\p{L}</c></summary>
    Letter = 1,

    /// <summary><c>\p{M}</c></summary>
    Mark = 2,

    /// <summary><c>\p{N}</c></summary>
    Number = 4,

    /// <summary><c>\s</c>, the property White_Space.</summary>
    Space = 8,

    /// <summary><c>\p{P}</c></summary>
    Punctuation = 16,

    /// <summary><c>\p{S}</c></summary>
    Symbol = 32,

    /// <summary>What is none of the others: controls and what has no character.</summary>
    Other = 64,
}

/// <summary>Tells the class of a character by Unicode 16.0, whatever the runtime knows.</summary>
internal static class CharacterKind
{
    internal static CharacterKinds Of(int codePoint) =>
        UnicodeProperties.GetGeneralCategory(codePoint) switch
        {
            >= GeneralCategory.Ll and <= GeneralCategory.Lu => CharacterKinds.Letter,
            >= GeneralCategory.Mc and <= GeneralCategory.Mn => CharacterKinds.Mark,
            >= GeneralCategory.Nd and <= GeneralCategory.No => CharacterKinds.Number,
            >= GeneralCategory.Pc and <= GeneralCategory.Ps => CharacterKinds.Punctuation,
            >= GeneralCategory.Sc and <= GeneralCategory.So => CharacterKinds.Symbol,
            >= GeneralCategory.Zl => CharacterKinds.Space,
            _ => codePoint is (>= '\t' and <= '\r') or 0x85 ? CharacterKinds.Space : CharacterKinds.Other,
        };

    internal static bool IsSpace(int codePoint) => Of(codePoint) == CharacterKinds.Space;

    internal static bool IsNewline(int codePoint) => codePoint is '\r' or '\n';
}
