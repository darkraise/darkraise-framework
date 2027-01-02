using System.Text;
using Darkraise.Inference.Tokenization;

namespace Darkraise.Tests.Inference.Running;

/// <summary>A vocabulary for the tiny models in which calls of tools can be written, also with tokens of several characters.</summary>
internal static class ToolLanguage
{
    internal const int CallStart = 92;

    private const int Rows = 96;
    private const int FirstCharacter = 3;
    private const string Characters = "\nabcdefghijklmnopqrstuvwxyz0123456789 \"{}:,_-.<>/|\\`?[]()='ABCDEFGHILMNOPRSTUVWY";

    private static readonly string[] Pieces = ["{\"", "\": ", "\"}", "}}", "}\n", "```"];

    private static readonly (string Text, char Sign, int Token, bool IsControl)[] Specials =
    [
        ("<s>", '^', 1, true),
        ("</s>", '$', 2, true),
        ("<|python_tag|>", '†', 91, true),
        ("<tool_call>", '«', CallStart, false),
        ("</tool_call>", '»', 93, false),
        ("<think>", '‹', 94, false),
        ("</think>", '›', 95, false),
    ];

    internal static TextTokenizer Tokenizer { get; } = Create(hasMarks: true);

    /// <summary>The texts of the tokens that are no text when the model writes them.</summary>
    internal static IEnumerable<string> Marks => Specials.Select(special => special.Text);

    /// <param name="hasMarks">Whether the marks of a call are tokens.</param>
    /// <param name="areBehindRows">Whether their numbers are behind the rows of the tiny models.</param>
    internal static TextTokenizer Create(bool hasMarks, bool areBehindRows = false)
    {
        byte[]?[] texts = new byte[areBehindRows ? Rows + 2 : Rows][];
        for (int i = 0; i < Characters.Length; i++)
            texts[FirstCharacter + i] = Encoding.UTF8.GetBytes(Characters[i..(i + 1)]);
        for (int i = 0; i < Pieces.Length; i++)
            texts[FirstCharacter + Characters.Length + i] = Encoding.UTF8.GetBytes(Pieces[i]);
        SpecialToken[] specials =
        [
            .. Specials.Select(special =>
                IsMark(special.Text) && areBehindRows
                    ? new SpecialToken(special.Text, special.Token - CallStart + Rows, IsControl: true)
                    : new SpecialToken(special.Text, special.Token, special.IsControl)
            ),
        ];
        foreach (SpecialToken special in specials)
        {
            Assert.Null(texts[special.Token]);
            texts[special.Token] = Encoding.UTF8.GetBytes(special.Text);
        }

        return new TextTokenizer(
            new TokenizerParts
            {
                Special = [.. specials.Where(special => hasMarks || !IsMark(special.Text))],
                Model = new CharacterModel(),
                Texts = texts,
            }
        );

        static bool IsMark(string text) => text.Contains("tool_call", StringComparison.Ordinal);
    }

    /// <summary>
    /// The tokens of an answer: <c>«»</c> are the marks of a call, <c>‹›</c> those of the reasoning, <c>†</c> is the one that Llama
    /// writes before a call, and <c>$</c> the end.
    /// </summary>
    internal static int[] Tokens(string text)
    {
        List<int> tokens = [];
        for (int i = 0; i < text.Length; )
        {
            int special = Array.FindIndex(Specials, special => special.Sign == text[i]);
            int piece = Array.FindIndex(Pieces, piece => text.AsSpan(i).StartsWith(piece));
            tokens.Add(
                special >= 0 ? Specials[special].Token
                : piece >= 0 ? FirstCharacter + Characters.Length + piece
                : TokenOf(text[i])
            );
            i += special < 0 && piece >= 0 ? Pieces[piece].Length : 1;
        }

        return [.. tokens];
    }

    private static int TokenOf(char character)
    {
        int place = Characters.IndexOf(character, StringComparison.Ordinal);
        Assert.True(place >= 0, $"The vocabulary has no token for U+{(int)character:X4}.");
        return FirstCharacter + place;
    }

    /// <summary>What it does not know becomes a question mark.</summary>
    private sealed class CharacterModel : TokenModel
    {
        internal override void Encode(ReadOnlySpan<byte> word, List<TokenPiece> pieces, CancellationToken cancellationToken)
        {
            foreach (byte value in word)
            {
                int place = Characters.IndexOf((char)value, StringComparison.Ordinal);
                pieces.Add(new TokenPiece(place < 0 ? TokenOf('?') : FirstCharacter + place, 1));
            }
        }
    }
}
