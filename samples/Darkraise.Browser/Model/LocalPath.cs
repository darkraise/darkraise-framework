using System.Buffers;
using System.Text;

namespace Darkraise.Browser.Model;

/// <summary>
/// The paths of this computer's files and their <c>file:</c> addresses. Asking for a file of another computer gives that one the
/// user's name and proof of the password, so such a path is none here.
/// </summary>
internal static class LocalPath
{
    private static readonly SearchValues<char> AfterPath = SearchValues.Create("?#");

    /// <summary>Gets whether a text is the full path of something on a disk of this computer.</summary>
    public static bool Is(string text) => text.Length < 32_768 && !text.Contains('\0') && (HasDrive(text) || IsOfUnix(text));

    /// <summary>Gets whether a text is the full path of a folder, which the user may well have on another computer.</summary>
    public static bool IsFolder(string text) =>
        Is(text) || text.Length < 32_768 && !text.Contains('\0') && text.StartsWith(@"\\", StringComparison.Ordinal);

    /// <summary>Gets the path of a <c>file:</c> address; null when it is of another computer, or no path.</summary>
    public static string? Of(string address)
    {
        if (!address.StartsWith("file:", StringComparison.OrdinalIgnoreCase))
            return null;
        ReadOnlySpan<char> rest = address.AsSpan(5);
        if (rest.IndexOfAny(AfterPath) is >= 0 and var end)
            rest = rest[..end];
        rest = rest.ToString().Replace('\\', '/');
        if (rest.StartsWith("//"))
        {
            rest = rest[2..];
            int slash = rest.IndexOf('/');
            ReadOnlySpan<char> host = slash < 0 ? rest : rest[..slash];
            // "file://C:/a" is how many people write it.
            if (!HasDrive(rest))
            {
                if (host.Length > 0 && !host.Equals("localhost", StringComparison.OrdinalIgnoreCase))
                    return null;
                rest = slash < 0 ? "" : rest[slash..];
            }
        }
        string path = Uri.UnescapeDataString(rest.ToString());
        if (path.Length > 1 && HasDrive(path.AsSpan(1)))
            path = path[1..];
        if (HasDrive(path))
            path = path.Replace('/', '\\');
        return Is(path) ? path : null;
    }

    /// <summary>Gets the <c>file:</c> address of a path.</summary>
    public static string ToAddress(string path)
    {
        var address = new StringBuilder("file://");
        if (HasDrive(path))
        {
            address.Append('/').Append(path, 0, 2);
            path = path[2..].Replace('\\', '/');
        }
        foreach (string part in path.Split('/'))
            address.Append(Uri.EscapeDataString(part)).Append('/');
        address.Length--;
        return address.ToString();
    }

    private static bool HasDrive(ReadOnlySpan<char> text) =>
        text.Length >= 3 && char.IsAsciiLetter(text[0]) && text[1] == ':' && text[2] is '\\' or '/';

    private static bool IsOfUnix(string text) =>
        !OperatingSystem.IsWindows()
        && text.StartsWith('/')
        && !text.StartsWith("//", StringComparison.Ordinal)
        && !text.Contains('\\');
}
