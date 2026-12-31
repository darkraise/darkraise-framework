using System.Globalization;

namespace Darkraise.Web.Bindings;

/// <summary>The one part of a file that a <c>Range</c> header names (Fetch's single range header value).</summary>
internal readonly record struct ByteRange(int Start, int Length)
{
    /// <summary>Reads a header for a file of so many bytes; null for one that names no part of it, or several.</summary>
    public static ByteRange? Of(string header, int whole)
    {
        ReadOnlySpan<char> text = header.AsSpan().Trim(" \t");
        if (!text.StartsWith("bytes", StringComparison.Ordinal))
            return null;
        text = text[5..].TrimStart(" \t");
        if (text.IsEmpty || text[0] != '=')
            return null;
        text = text[1..].TrimStart(" \t");
        int dash = text.IndexOf('-');
        if (dash < 0)
            return null;
        ReadOnlySpan<char> first = text[..dash].TrimEnd(" \t");
        ReadOnlySpan<char> last = text[(dash + 1)..].TrimStart(" \t");
        long? from = Number(first);
        long? to = Number(last);
        if (from is null && !first.IsEmpty || to is null && !last.IsEmpty || from is null && to is null || from > to)
            return null;
        // Only a number behind the dash: so many of the last bytes.
        long start = from ?? Math.Max(0, whole - to!.Value);
        long end = from is null || to is null ? whole : Math.Min(whole, to.Value + 1);
        return start < end ? new ByteRange((int)start, (int)(end - start)) : null;
    }

    private static long? Number(ReadOnlySpan<char> text) =>
        text.Length is > 0 and < 19 && long.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out long number)
            ? number
            : null;
}
