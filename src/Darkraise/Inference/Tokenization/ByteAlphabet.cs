namespace Darkraise.Inference.Tokenization;

/// <summary>
/// The characters by which vocabularies of the GPT-2 form write bytes: those with a visible character of Latin-1 write it,
/// and the other 68 the characters from U+0100 on, so a space is <c>Ġ</c>.
/// </summary>
internal static class ByteAlphabet
{
    private const int FirstSubstitute = 0x100;

    private static readonly byte[] Substituted =
    [
        .. Enumerable.Range(0, 256).Select(value => (byte)value).Where(value => !IsVisible(value)),
    ];

    /// <summary>The bytes that a token writes; null when it has a character of no byte.</summary>
    internal static byte[]? Read(string token)
    {
        byte[] bytes = new byte[token.Length];
        for (int i = 0; i < bytes.Length; i++)
        {
            char character = token[i];
            if (character < FirstSubstitute && IsVisible((byte)character))
                bytes[i] = (byte)character;
            else if (character >= FirstSubstitute && character - FirstSubstitute < Substituted.Length)
                bytes[i] = Substituted[character - FirstSubstitute];
            else
                return null;
        }

        return bytes;
    }

    private static bool IsVisible(byte value) => value is (>= 0x21 and <= 0x7E) or (>= 0xA1 and <= 0xAC) or >= 0xAE;
}
