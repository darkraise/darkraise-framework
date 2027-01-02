namespace Darkraise.IO;

/// <summary>Reads base64 as files have it, also where the last letter tells more bits than its bytes need.</summary>
/// <remarks>
/// Some programs write "QR==" where "QQ==" is right. The bits too many mean nothing, and browsers pass over them, but
/// <see cref="Convert"/> refuses such a text since .NET 11.
/// </remarks>
internal static class LenientBase64
{
    private const string Letters = "ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789+/";

    /// <summary>Decodes a text with its padding; white space in it is passed over.</summary>
    internal static bool TryDecode(ReadOnlySpan<char> text, Span<byte> bytes, out int count)
    {
        if (Convert.TryFromBase64Chars(text, bytes, out count))
            return true;

        int last = text.LastIndexOfAnyExcept("= \t\r\n");
        int padding = text[(last + 1)..].Count('=');
        if (last < 0 || padding is not (1 or 2))
            return false;
        int value = Letters.IndexOf(text[last]);
        int spare = padding == 1 ? 0b11 : 0b1111;
        if (value < 0 || (value & spare) == 0)
            return false;
        char[] exact = text.ToArray();
        exact[last] = Letters[value & ~spare];
        return Convert.TryFromBase64Chars(exact, bytes, out count);
    }
}
