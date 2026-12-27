using System.Text;

namespace Darkraise.Documents.Office;

internal static class OfficeAddress
{
    /// <summary>Longer ones are no addresses, and would be kept again for each text that leads there.</summary>
    internal const int MaxLength = 8192;

    /// <summary>An address as a file may have it, or null for a text that is none: programs refuse a file with one.</summary>
    internal static string? Clean(string address)
    {
        if (address.StartsWith("file:", StringComparison.OrdinalIgnoreCase))
            address = address.Replace('\\', '/');
        if (address.Length > 2083 || !Uri.TryCreate(address, UriKind.RelativeOrAbsolute, out Uri? uri))
            return null;
        if (Uri.IsWellFormedUriString(address, UriKind.RelativeOrAbsolute))
            return address;
        return uri.IsAbsoluteUri ? uri.AbsoluteUri : Escape(address);
    }

    // What an address may have stays, and so does what is escaped already.
    private static string Escape(string address)
    {
        var clean = new StringBuilder();
        bool hasPlace = false;
        for (int i = 0; i < address.Length; i++)
        {
            char letter = address[i];
            bool stays = letter switch
            {
                '%' => i + 2 < address.Length && char.IsAsciiHexDigit(address[i + 1]) && char.IsAsciiHexDigit(address[i + 2]),
                '#' => !hasPlace,
                _ => char.IsAsciiLetterOrDigit(letter) || "-._~!$&'()*+,;=:@/?".Contains(letter, StringComparison.Ordinal),
            };
            hasPlace |= letter == '#';
            if (stays)
            {
                clean.Append(letter);
                continue;
            }

            int length = char.IsHighSurrogate(letter) && i + 1 < address.Length && char.IsLowSurrogate(address[i + 1]) ? 2 : 1;
            clean.Append(Uri.EscapeDataString(address.AsSpan(i, length)));
            i += length - 1;
        }

        return clean.ToString();
    }
}
