using System.Diagnostics.CodeAnalysis;
using System.Security.Cryptography;
using System.Text;

namespace Darkraise.Data.Metadata;

/// <summary>Fits a generated identifier into a provider's limit on identifier length, which counts UTF-8 bytes.</summary>
[Experimental("DRDATA001")]
internal static class IdentifierNames
{
    private const int HashDigits = 8;

    /// <summary>The length of <paramref name="name"/> in UTF-8 bytes.</summary>
    public static int ByteLength(string name) => Encoding.UTF8.GetByteCount(name);

    /// <summary>
    /// <paramref name="name"/> itself when it fits in <paramref name="maxBytes"/>; otherwise its longest prefix that ends on a
    /// character boundary and leaves room for <c>_</c> and the first 8 lower-case hex digits of the SHA-256 of the full
    /// name's UTF-8, followed by them. The same name always gives the same result.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="maxBytes"/> leaves no room for the suffix.</exception>
    public static string Shorten(string name, int maxBytes)
    {
        ArgumentNullException.ThrowIfNull(name);
        ArgumentOutOfRangeException.ThrowIfLessThan(maxBytes, HashDigits + 1);
        if (ByteLength(name) <= maxBytes)
            return name;

        int budget = maxBytes - HashDigits - 1;
        int used = 0;
        int end = 0;
        while (end < name.Length)
        {
            // A surrogate pair is one character: it is kept or cut whole.
            int width = char.IsHighSurrogate(name[end]) && end + 1 < name.Length && char.IsLowSurrogate(name[end + 1]) ? 2 : 1;
            int bytes = Encoding.UTF8.GetByteCount(name.AsSpan(end, width));
            if (used + bytes > budget)
                break;
            used += bytes;
            end += width;
        }

        string hash = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(name)))[..HashDigits];
        return string.Concat(name.AsSpan(0, end), "_", hash);
    }
}
