using Darkraise.Web.Networking;

namespace Darkraise.Browser.Model;

/// <summary>Makes what comes from a page or from a file of the profile fit to be kept.</summary>
internal static class KeptText
{
    /// <summary>The most characters of an address that the user keeps: the longest that common servers take.</summary>
    public const int MaxAddress = 65_536;

    /// <summary>Gets a title as it is kept: one short line.</summary>
    public static string Title(string? title) => DisplayText.Line(title ?? "");

    /// <summary>
    /// Gets an address as it is kept, an http or https one without its user name and password, or the full path of a file; null
    /// for any other, which nothing opens again.
    /// </summary>
    public static string? Address(string? address, int maxLength = MaxAddress)
    {
        if (address is null || address.Length > maxLength || !IsText(address))
            return null;
        return LocalPath.Is(address) ? address : LocalPath.Of(address) ?? WebAddress(address);
    }

    /// <summary>Gets a web address without its user name and password; null for any other.</summary>
    public static string? WebAddress(string address)
    {
        WebOrigin origin = WebOrigin.Of(address);
        if (origin.IsOpaque || !address.StartsWith(origin.Scheme + ":", StringComparison.OrdinalIgnoreCase))
            return null;
        // Any number of slashes of either kind, and breaks between them, lead to the host.
        address = string.Concat(address.Split('\t', '\r', '\n'));
        string scheme = address[..(origin.Scheme.Length + 1)];
        ReadOnlySpan<char> rest = address.AsSpan(scheme.Length).TrimStart("/\\");
        int length = rest.IndexOfAny("/?#\\");
        int at = (length < 0 ? rest : rest[..length]).LastIndexOf('@');
        return $"{scheme}//{rest[(at + 1)..]}";
    }

    /// <summary>Gets whether two addresses stand for the same page or file.</summary>
    public static bool IsSame(string one, string other) =>
        string.Equals(one, other, LocalPath.Is(one) ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal);

    // Half a surrogate pair cannot be written to a file.
    private static bool IsText(string text)
    {
        for (int i = 0; i < text.Length; i++)
            if (char.IsControl(text[i]))
                return false;
            else if (char.IsSurrogate(text[i]) && !(i + 1 < text.Length && char.IsSurrogatePair(text[i], text[++i])))
                return false;
        return true;
    }
}
