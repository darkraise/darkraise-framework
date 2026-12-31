using System.Buffers;
using System.Globalization;
using System.Text;

namespace Darkraise.Browser.Model;

/// <summary>An address of another program, such as <c>mailto:</c>, which the system may be given once the user agreed.</summary>
/// <param name="Scheme">The scheme, in lower case and without its colon, to be named in the question.</param>
/// <param name="Address">The address to give to the system, with every quote, space, backslash, bracket and bar escaped.</param>
public sealed record ProgramAddress(string Scheme, string Address)
{
    // The system fails silently with a longer one.
    private const int MaxLength = 2048;

    // What the web itself reads, then what hands a part of the address to a command, opens a folder of another computer, or runs
    // code. All that begins with "ms-" or ends with "-ms" is Windows' own and stays out as well, but the few of Allowed.
    private static readonly HashSet<string> Refused = new(StringComparer.Ordinal)
    {
        "http",
        "https",
        "ws",
        "wss",
        "about",
        "blob",
        "data",
        "javascript",
        "vbscript",
        "livescript",
        "view-source",
        "filesystem",
        "file",
        "afp",
        "smb",
        "nfs",
        "disk",
        "disks",
        "hcp",
        "help",
        "ie.http",
        "its",
        "jar",
        "jnlp",
        "jnlps",
        "ldap",
        "ldaps",
        "local",
        "mhtml",
        "mk",
        "mmst",
        "nntp",
        "res",
        "rlogin",
        "search",
        "shell",
        "telnet",
        "tn3270",
        "vnd.ms.radio",
        "windowsdefender",
        "wais",
    };

    private static readonly HashSet<string> Allowed = new(StringComparer.Ordinal) { "ms-settings", "ms-windows-store" };

    private static readonly SearchValues<char> Escaped = SearchValues.Create(" \"'`\\<>[]{}|^");

    /// <summary>
    /// Reads where a page leads (<see cref="Darkraise.Web.WebNavigationEventArgs.Location"/> of an event without a
    /// <c>Navigation</c>).
    /// </summary>
    /// <param name="location">The address.</param>
    /// <returns>
    /// The address, or null for what the system must never get: a path, <c>file:</c>, a scheme of one letter, one that the
    /// browser or a page alone reads (http, https, about, blob, data, javascript), one known to start programs or commands with
    /// what the address says (<c>ms-msdt:</c>, <c>search-ms:</c>, <c>shell:</c> and the like), or a text with a character that
    /// an address does not have.
    /// </returns>
    public static ProgramAddress? Read(string location)
    {
        ArgumentNullException.ThrowIfNull(location);
        int colon = location.IndexOf(':');
        if (colon is < 2 or > 64 || location.Length > MaxLength || !char.IsAsciiLetter(location[0]))
            return null;
        string scheme = location[..colon].ToLowerInvariant();
        if (!scheme.All(letter => char.IsAsciiLetterOrDigit(letter) || letter is '+' or '-' or '.'))
            return null;
        bool isOfWindows = scheme.StartsWith("ms-", StringComparison.Ordinal) || scheme.EndsWith("-ms", StringComparison.Ordinal);
        if (Refused.Contains(scheme) || isOfWindows && !Allowed.Contains(scheme))
            return null;
        var address = new StringBuilder(scheme).Append(':');
        ReadOnlySpan<char> rest = location.AsSpan(colon + 1);
        Span<byte> bytes = stackalloc byte[4];
        for (int i = 0; i < rest.Length; )
        {
            if (Rune.DecodeFromUtf16(rest[i..], out Rune rune, out int length) != OperationStatus.Done || Rune.IsControl(rune))
                return null;
            bool isEscape =
                rune.Value == '%'
                && i + 2 < rest.Length
                && char.IsAsciiHexDigit(rest[i + 1])
                && char.IsAsciiHexDigit(rest[i + 2]);
            if (rune.IsAscii && !Escaped.Contains((char)rune.Value) && (rune.Value != '%' || isEscape))
                address.Append((char)rune.Value);
            else
                foreach (byte part in bytes[..rune.EncodeToUtf8(bytes)])
                    address.Append(CultureInfo.InvariantCulture, $"%{part:X2}");
            i += length;
        }
        return address.Length > MaxLength ? null : new ProgramAddress(scheme, address.ToString());
    }
}
