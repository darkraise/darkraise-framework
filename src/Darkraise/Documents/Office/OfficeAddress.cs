namespace Darkraise.Documents.Office;

internal static class OfficeAddress
{
    /// <summary>An address as a file may have it, or null for a text that is none: programs refuse a file with one.</summary>
    internal static string? Clean(string address)
    {
        if (address.StartsWith("file:", StringComparison.OrdinalIgnoreCase))
            address = address.Replace('\\', '/');
        if (address.Length > 2083 || !Uri.TryCreate(address, UriKind.RelativeOrAbsolute, out Uri? uri))
            return null;
        if (Uri.IsWellFormedUriString(address, UriKind.RelativeOrAbsolute))
            return address;
        return uri.IsAbsoluteUri ? uri.AbsoluteUri : Uri.EscapeDataString(address).Replace("%2F", "/", StringComparison.Ordinal);
    }
}
