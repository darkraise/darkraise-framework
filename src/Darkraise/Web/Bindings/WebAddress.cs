using System.Buffers;
using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Text;

namespace Darkraise.Web.Bindings;

/// <summary>
/// An address taken apart as the URL standard does it, for a link's href and its parts. <see cref="Uri"/> rewrites what the
/// standard leaves alone: it decodes escapes, turns IDN hosts back and finds hosts in mail addresses.
/// </summary>
internal sealed record WebAddress
{
    private const string ForQuery = " \"#<>";
    private const string ForPath = ForQuery + "?`{}^|";

    private static readonly SearchValues<char> InOpaquePath = Plain("");
    private static readonly SearchValues<char> ForProgram = Plain(" \"<>\\^`{|}");
    private static readonly SearchValues<char> InFragment = Plain(" \"<>`");
    private static readonly SearchValues<char> InQuery = Plain(ForQuery);
    private static readonly SearchValues<char> InSpecialQuery = Plain(ForQuery + "'");
    private static readonly SearchValues<char> InPath = Plain(ForPath);
    private static readonly SearchValues<char> InFileName = Plain(ForPath + ";\\");
    private static readonly SearchValues<char> InCredentials = Plain(ForPath + "/:;=@[\\]");
    private static readonly SearchValues<char> LineBreaks = SearchValues.Create("\t\n\r");
    private static readonly SearchValues<char> SchemeCharacters = SearchValues.Create(
        "abcdefghijklmnopqrstuvwxyzABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789+-."
    );
    private static readonly SearchValues<char> InNumericHost = SearchValues.Create("0123456789abcdefABCDEF:.");
    private static readonly SearchValues<char> NotInHost = SearchValues.Create([
        .. Enumerable.Range(0, 32).Select(c => (char)c),
        .. " #/:<>?@[\\]^|\u007f",
    ]);

    // In lower case, without the colon.
    public string Scheme { get; private init; } = "";

    public string Username { get; private init; } = "";

    public string Password { get; private init; } = "";

    // Null for an address without an authority.
    public string? Hostname { get; private init; }

    // Null for the scheme's own.
    public int? Port { get; private init; }

    public string Path { get; private init; } = "";

    // What follows the scheme of mailto: or data: is one text, not segments.
    public bool IsOpaque { get; private init; }

    // Without their marks; null for none, which is not the same address as an empty one.
    public string? Query { get; private init; }

    public string? Fragment { get; init; }

    public string Host => Port is { } port ? string.Create(CultureInfo.InvariantCulture, $"{Hostname}:{port}") : Hostname ?? "";

    public string Origin =>
        Scheme == "file" ? "file://"
        : IsSpecial(Scheme) ? $"{Scheme}://{Host}"
        : Scheme == "blob" && Parse(Path, null) is { Scheme: "http" or "https" } inner ? inner.Origin
        : "null";

    private bool HasCredentials => Username.Length > 0 || Password.Length > 0;

    private bool TakesPort => Hostname is { Length: > 0 } && Scheme != "file";

    /// <summary>Reads a text as an address, a relative one from another; null when it is none.</summary>
    public static WebAddress? Parse(string text, WebAddress? basis)
    {
        ReadOnlySpan<char> rest = Unbroken(text);
        string? fragment = null;
        if (rest.IndexOf('#') is >= 0 and var hash)
        {
            fragment = Encode(rest[(hash + 1)..], InFragment);
            rest = rest[..hash];
        }
        // As Chrome reads a path on Windows. One with a bar has no scheme, so that it is relative where there is a base.
        bool isDrive =
            OperatingSystem.IsWindows()
            && rest.Length > 2
            && StartsWithDrive(rest)
            && rest[2] is '/' or '\\'
            && (rest[1] == ':' || basis is null);
        if (isDrive || SchemeOf(rest) is not { } scheme)
        {
            if (isDrive)
                return File($"/{rest}", null, fragment);
            if (basis is null)
                return null;
            if (basis.IsOpaque)
                return rest.IsEmpty && fragment is not null ? basis with { Fragment = fragment } : null;
            return Relative(rest, basis, fragment);
        }
        rest = rest[(scheme.Length + 1)..];
        if (scheme == "file")
            return File(rest, basis is { Scheme: "file" } ? basis : null, fragment);
        bool special = IsSpecial(scheme);
        if (special && basis?.Scheme == scheme && !rest.StartsWith("//"))
            return Relative(rest, basis, fragment);
        string? query = CutQuery(ref rest, scheme);
        var address = new WebAddress
        {
            Scheme = scheme,
            Query = query,
            Fragment = fragment,
        };
        if (special)
            return address.WithAuthority(rest.TrimStart("/\\"));
        if (rest.StartsWith("//"))
            return address.WithAuthority(rest[2..]);
        return rest is ['/', ..]
            ? address with
            {
                Path = Segments(rest, "", scheme),
            }
            : address with
            {
                IsOpaque = true,
                Path = Encode(rest, InOpaquePath),
            };
    }

    public override string ToString()
    {
        var whole = new StringBuilder(Scheme).Append(':');
        if (Hostname is not null)
        {
            whole.Append("//").Append(Username);
            if (Password.Length > 0)
                whole.Append(':').Append(Password);
            if (HasCredentials)
                whole.Append('@');
            whole.Append(Host);
        }
        else if (!IsOpaque && Path.StartsWith("//", StringComparison.Ordinal))
            // Not to be read as an authority again.
            whole.Append("/.");
        whole.Append(Path);
        if (Query is not null)
            whole.Append('?').Append(Query);
        if (Fragment is not null)
            whole.Append('#').Append(Fragment);
        return whole.ToString();
    }

    /// <summary>
    /// The address as another program gets it, perhaps in a command line: everything is escaped there that an address need not
    /// have as it is, which the standard leaves in some parts, and a percent sign that begins no escape. Chrome does the same
    /// (<c>EscapeExternalHandlerValue</c>).
    /// </summary>
    public string ToProgramString()
    {
        string escaped = Encode(ToString(), ForProgram);
        if (!escaped.Contains('%'))
            return escaped;
        var whole = new StringBuilder(escaped.Length);
        for (int i = 0; i < escaped.Length; i++)
        {
            whole.Append(escaped[i]);
            if (
                escaped[i] == '%'
                && !(i + 2 < escaped.Length && char.IsAsciiHexDigit(escaped[i + 1]) && char.IsAsciiHexDigit(escaped[i + 2]))
            )
                whole.Append("25");
        }
        return whole.ToString();
    }

    /// <summary>The address with another part, by its name on a link; null when it does not take the value.</summary>
    public WebAddress? With(string part, string value)
    {
        ReadOnlySpan<char> text = Joined(value);
        switch (part)
        {
            case "protocol":
                return SchemeOf($"{text}:") is { } scheme ? WithScheme(scheme) : null;
            case "username":
                return TakesPort ? this with { Username = Encode(text, InCredentials) } : null;
            case "password":
                return TakesPort ? this with { Password = Encode(text, InCredentials) } : null;
            case "host":
                return WithHost(text, takesPort: true);
            case "hostname":
                return WithHost(text, takesPort: false);
            case "port":
                return !TakesPort ? null
                    : text.IsEmpty ? this with { Port = null }
                    : LeadingPort(text) is { } port ? this with { Port = PortOf(Scheme, port) }
                    : null;
            case "pathname":
                if (IsOpaque)
                    return null;
                string path = Segments(text, "", Scheme);
                return this with { Path = path.Length == 0 && Hostname is null ? "/" : path };
            case "search":
                text = text is ['?', ..] ? text[1..] : text;
                return this with { Query = text.IsEmpty ? null : Encode(text, QuerySet(Scheme)) };
            default:
                return this with { Fragment = text.IsEmpty ? null : Encode(text is ['#', ..] ? text[1..] : text, InFragment) };
        }
    }

    /// <summary>The address with a query that is escaped already, or null for none.</summary>
    public WebAddress WithQuery(string? query) => this with { Query = query };

    private WebAddress? WithScheme(string scheme)
    {
        if (
            IsSpecial(Scheme) && !IsSpecial(scheme)
            || IsSpecial(scheme) && scheme != "file" && Hostname is not { Length: > 0 }
            || scheme == "file" && (HasCredentials || Port is not null || Hostname is null)
        )
            return null;
        return Parse((this with { Scheme = scheme }).ToString(), null);
    }

    private WebAddress? WithHost(ReadOnlySpan<char> text, bool takesPort)
    {
        if (IsOpaque)
            return null;
        bool special = IsSpecial(Scheme);
        int end = text.IndexOfAny(special ? "/\\?#" : "/?#");
        if (end >= 0)
            text = text[..end];
        int colon = PortMark(text);
        if (colon >= 0 && !takesPort)
            return null;
        ReadOnlySpan<char> name = colon < 0 ? text : text[..colon];
        if (
            name.IsEmpty && (colon >= 0 || special && Scheme != "file" || HasCredentials || Port is not null)
            || HostOf(name, special) is not { } host
        )
            return null;
        if (Scheme == "file" && host == "localhost")
            host = "";
        int? port = colon < 0 || Scheme == "file" ? null : LeadingPort(text[(colon + 1)..]);
        return this with { Hostname = host, Port = port is { } given ? PortOf(Scheme, given) : Port };
    }

    private WebAddress? WithAuthority(ReadOnlySpan<char> rest)
    {
        bool special = IsSpecial(Scheme);
        int end = rest.IndexOfAny(special ? "/\\" : "/");
        ReadOnlySpan<char> authority = end < 0 ? rest : rest[..end];
        (string username, string password) = ("", "");
        if (authority.LastIndexOf('@') is >= 0 and var at)
        {
            ReadOnlySpan<char> credentials = authority[..at];
            int split = credentials.IndexOf(':');
            username = Encode(split < 0 ? credentials : credentials[..split], InCredentials);
            password = split < 0 ? "" : Encode(credentials[(split + 1)..], InCredentials);
            authority = authority[(at + 1)..];
            if (authority.IsEmpty)
                return null;
        }
        int? port = null;
        if (PortMark(authority) is >= 0 and var colon)
        {
            ReadOnlySpan<char> digits = authority[(colon + 1)..];
            if (!digits.IsEmpty && (digits.ContainsAnyExceptInRange('0', '9') || (port = LeadingPort(digits)) is null))
                return null;
            authority = authority[..colon];
            if (authority.IsEmpty)
                return null;
        }
        if (authority.IsEmpty && special || HostOf(authority, special) is not { } host)
            return null;
        return this with
        {
            Username = username,
            Password = password,
            Hostname = host,
            Port = port is { } given ? PortOf(Scheme, given) : null,
            Path = Segments(end < 0 ? "" : rest[end..], "", Scheme),
        };
    }

    // An address relative to one of segments.
    private static WebAddress? Relative(ReadOnlySpan<char> rest, WebAddress basis, string? fragment)
    {
        if (basis.Scheme == "file")
            return File(rest, basis, fragment);
        string? query = CutQuery(ref rest, basis.Scheme);
        ReadOnlySpan<char> marks = IsSpecial(basis.Scheme) ? "/\\" : "/";
        WebAddress address = basis with { Query = query, Fragment = fragment };
        if (rest.IsEmpty)
            return address with { Query = query ?? basis.Query };
        if (!marks.Contains(rest[0]))
            return address with { Path = Segments(rest, Shortened(basis.Path, basis.Scheme), basis.Scheme) };
        if (rest.Length == 1 || !marks.Contains(rest[1]))
            return address with { Path = Segments(rest, "", basis.Scheme) };
        return new WebAddress
        {
            Scheme = basis.Scheme,
            Query = query,
            Fragment = fragment,
        }.WithAuthority(IsSpecial(basis.Scheme) ? rest.TrimStart("/\\") : rest[2..]);
    }

    // An address of a file, or one relative to it.
    private static WebAddress? File(ReadOnlySpan<char> rest, WebAddress? basis, string? fragment)
    {
        string? query = CutQuery(ref rest, "file");
        WebAddress address = (basis ?? new WebAddress { Scheme = "file", Hostname = "" }) with { Fragment = fragment };
        if (rest.IsEmpty)
            return address with { Query = query ?? address.Query, Path = basis is null ? "/" : address.Path };
        address = address with { Query = query };
        if (rest.Length > 1 && rest[0] is '/' or '\\' && rest[1] is '/' or '\\')
        {
            rest = rest[2..];
            int end = rest.IndexOfAny("/\\");
            ReadOnlySpan<char> name = end < 0 ? rest : rest[..end];
            if (name.Length == 2 && StartsWithDrive(name))
                return address with { Hostname = "", Path = Segments(rest, "", "file") };
            return HostOf(name, special: true) is not { } host
                ? null
                : address with
                {
                    Hostname = host,
                    Path = Segments(end < 0 ? "" : rest[end..], "", "file"),
                };
        }
        string drive = address.Path.Length > 2 && StartsWithDrive(address.Path.AsSpan(1)) ? address.Path[..3] : "";
        if (rest[0] is '/' or '\\')
            return address with { Path = Segments(rest, StartsWithDrive(rest[1..]) ? "" : drive, "file") };
        return address with { Path = Segments(rest, StartsWithDrive(rest) ? "" : Shortened(address.Path, "file"), "file") };
    }

    // The path's segments after those there are, with the dots followed.
    private static string Segments(ReadOnlySpan<char> text, string before, string scheme)
    {
        bool special = IsSpecial(scheme);
        ReadOnlySpan<char> marks = special ? "/\\" : "/";
        if (text.IsEmpty && !special)
            return before;
        if (!text.IsEmpty && marks.Contains(text[0]))
            text = text[1..];
        var path = new StringBuilder(before);
        while (true)
        {
            int end = text.IndexOfAny(marks);
            ReadOnlySpan<char> segment = end < 0 ? text : text[..end];
            bool isLast = end < 0;
            if (Dots(segment) is > 0 and var dots)
            {
                if (dots == 2)
                    path.Length = LastSegment(path, scheme);
                if (isLast)
                    path.Append('/');
            }
            else if (scheme == "file" && path.Length == 0 && segment.Length == 2 && StartsWithDrive(segment))
                path.Append('/').Append(segment[0]).Append(':');
            else
                path.Append('/').Append(Encode(segment, InPath));
            if (isLast)
                return path.ToString();
            text = text[(end + 1)..];
        }
    }

    // Where the last segment starts; a file's drive stays.
    private static int LastSegment(StringBuilder path, string scheme)
    {
        if (scheme == "file" && path.Length == 3 && path[2] == ':' && char.IsAsciiLetter(path[1]))
            return path.Length;
        int start = path.Length - 1;
        while (start > 0 && path[start] != '/')
            start--;
        return Math.Max(start, 0);
    }

    private static string Shortened(string path, string scheme)
    {
        var shortened = new StringBuilder(path);
        shortened.Length = LastSegment(shortened, scheme);
        return shortened.ToString();
    }

    // One for the segment that stays, two for the one that goes up, their dots perhaps escaped; none for others.
    private static int Dots(ReadOnlySpan<char> segment)
    {
        int dots = 0;
        while (!segment.IsEmpty && dots < 3)
        {
            if (segment[0] == '.')
                segment = segment[1..];
            else if (segment.StartsWith("%2e", StringComparison.OrdinalIgnoreCase))
                segment = segment[3..];
            else
                return 0;
            dots++;
        }
        return dots < 3 ? dots : 0;
    }

    private static string? HostOf(ReadOnlySpan<char> text, bool special)
    {
        if (text is ['[', .. var inner, ']'])
            return
                !inner.ContainsAnyExcept(InNumericHost)
                && IPAddress.TryParse(inner, out IPAddress? address)
                && address.AddressFamily == AddressFamily.InterNetworkV6
                ? $"[{Compressed(address.GetAddressBytes())}]"
                : null;
        if (!special)
            return text.ContainsAny(NotInHost) ? null : Encode(text, InOpaquePath);
        string name = text.Contains('%') ? Uri.UnescapeDataString(text) : text.ToString();
        if (!Ascii.IsValid(name))
        {
            try
            {
                name = new IdnMapping { AllowUnassigned = true }.GetAscii(name.ToLowerInvariant());
            }
            catch (ArgumentException)
            {
                return null;
            }
        }
        // Chrome escapes a space where the standard refuses the address.
        name = name.ToLowerInvariant().Replace(' ', '\u00a0');
        if (name.AsSpan().ContainsAny(NotInHost) || name.Contains('%'))
            return null;
        name = name.Replace("\u00a0", "%20", StringComparison.Ordinal);
        string[] parts = name.Split('.');
        if (parts.Length > 1 && parts[^1].Length == 0)
            parts = parts[..^1];
        bool isNumeric = parts[^1].Length > 0 && (parts[^1].All(char.IsAsciiDigit) || Number(parts[^1]) is not null);
        return isNumeric ? FromNumbers(parts) : name;
    }

    // An IPv4 address from its one to four numbers, of which the last fills what is left.
    private static string? FromNumbers(string[] parts)
    {
        if (parts.Length > 4)
            return null;
        ulong address = 0;
        for (int i = 0; i < parts.Length; i++)
        {
            bool isLast = i == parts.Length - 1;
            if (Number(parts[i]) is not { } number || number >= (isLast ? 1ul << (8 * (4 - i)) : 256))
                return null;
            address += isLast ? number : number << (8 * (3 - i));
        }
        return string.Create(
            CultureInfo.InvariantCulture,
            $"{address >> 24}.{address >> 16 & 255}.{address >> 8 & 255}.{address & 255}"
        );
    }

    // In hexadecimal after 0x and in octal after 0.
    private static ulong? Number(string text)
    {
        (int radix, int start) =
            text.StartsWith("0x", StringComparison.Ordinal) ? (16, 2)
            : text is ['0', _, ..] ? (8, 1)
            : (10, 0);
        if (text.Length == 0)
            return null;
        ulong value = 0;
        foreach (char c in text.AsSpan(start))
        {
            int digit =
                char.IsAsciiDigit(c) ? c - '0'
                : char.IsAsciiHexDigitLower(c) ? c - 'a' + 10
                : radix;
            if (digit >= radix)
                return null;
            value = Math.Min((value * (ulong)radix) + (ulong)digit, uint.MaxValue + 1ul);
        }
        return value;
    }

    // An IPv6 address with its first longest run of zeros left out.
    private static string Compressed(byte[] bytes)
    {
        (int from, int length) = (-1, 1);
        for (int i = 0; i < 8; i++)
        {
            int zeros = 0;
            while (i + zeros < 8 && bytes[2 * (i + zeros)] == 0 && bytes[(2 * (i + zeros)) + 1] == 0)
                zeros++;
            if (zeros > length)
                (from, length) = (i, zeros);
        }
        var text = new StringBuilder();
        for (int i = 0; i < 8; i++)
        {
            if (i == from)
            {
                text.Append("::");
                i += length - 1;
                continue;
            }
            if (text.Length > 0 && text[^1] != ':')
                text.Append(':');
            text.Append(CultureInfo.InvariantCulture, $"{(bytes[2 * i] << 8) | bytes[(2 * i) + 1]:x}");
        }
        return text.ToString();
    }

    private static bool IsSpecial(string scheme) => scheme is "http" or "https" or "file" or "ws" or "wss" or "ftp";

    private static int? PortOf(string scheme, int port) =>
        (scheme, port) is ("http" or "ws", 80) or ("https" or "wss", 443) or ("ftp", 21) ? null : port;

    // The colon before a port, which those of an IPv6 address are not.
    private static int PortMark(ReadOnlySpan<char> authority)
    {
        int bracket = authority.LastIndexOf(']') + 1;
        int colon = authority[bracket..].IndexOf(':');
        return colon < 0 ? -1 : bracket + colon;
    }

    private static int? LeadingPort(ReadOnlySpan<char> text)
    {
        int end = text.IndexOfAnyExceptInRange('0', '9');
        ReadOnlySpan<char> digits = (end < 0 ? text : text[..end]).TrimStart('0');
        if (end == 0 || text.IsEmpty || digits.Length > 5)
            return null;
        return digits.IsEmpty ? 0
            : int.Parse(digits, NumberStyles.None, CultureInfo.InvariantCulture) is <= 65535 and var port ? port
            : null;
    }

    private static string? SchemeOf(ReadOnlySpan<char> text)
    {
        int colon = text.IndexOf(':');
        return colon > 0 && char.IsAsciiLetter(text[0]) && !text[..colon].ContainsAnyExcept(SchemeCharacters)
            ? text[..colon].ToString().ToLowerInvariant()
            : null;
    }

    private static bool StartsWithDrive(ReadOnlySpan<char> text) =>
        text.Length > 1 && char.IsAsciiLetter(text[0]) && text[1] is ':' or '|' && (text.Length == 2 || text[2] is '/' or '\\');

    private static SearchValues<char> QuerySet(string scheme) => IsSpecial(scheme) ? InSpecialQuery : InQuery;

    // The query, taken off the text.
    private static string? CutQuery(ref ReadOnlySpan<char> text, string scheme)
    {
        int mark = text.IndexOf('?');
        if (mark < 0)
            return null;
        string query = Encode(text[(mark + 1)..], QuerySet(scheme));
        text = text[..mark];
        return query;
    }

    /// <summary>Gets the characters that are no part of an address before and after it.</summary>
    public static ReadOnlySpan<char> Blanks =>
        "\0\u0001\u0002\u0003\u0004\u0005\u0006\a\b\t\n\v\f\r\u000e\u000f\u0010\u0011\u0012\u0013\u0014\u0015\u0016\u0017\u0018\u0019\u001a\u001b\u001c\u001d\u001e\u001f ";

    /// <summary>
    /// An address without the spaces and controls around it, and without the tabs and line breaks in it: they are not of it.
    /// Other spaces are, such as U+00A0. Chrome keeps the line breaks of data.
    /// </summary>
    public static string Unbroken(string text)
    {
        ReadOnlySpan<char> trimmed = text.AsSpan().Trim(Blanks);
        if (trimmed.Length < text.Length)
            text = trimmed.ToString();
        return text.StartsWith("data:", StringComparison.Ordinal) ? text : Joined(text);
    }

    private static string Joined(string text) =>
        text.AsSpan().ContainsAny(LineBreaks) ? string.Concat(text.Split('\t', '\n', '\r')) : text;

    // The characters that stand for themselves where these others are escaped.
    private static SearchValues<char> Plain(string escaped) =>
        SearchValues.Create([.. Enumerable.Range(' ', '~' - ' ' + 1).Select(c => (char)c).Except(escaped)]);

    private static string Encode(ReadOnlySpan<char> text, SearchValues<char> plain)
    {
        int next = text.IndexOfAnyExcept(plain);
        if (next < 0)
            return text.ToString();
        var encoded = new StringBuilder();
        Span<byte> bytes = stackalloc byte[4];
        while (next >= 0)
        {
            encoded.Append(text[..next]);
            Rune.DecodeFromUtf16(text[next..], out Rune rune, out int used);
            foreach (byte b in bytes[..rune.EncodeToUtf8(bytes)])
                encoded.Append(CultureInfo.InvariantCulture, $"%{b:X2}");
            text = text[(next + used)..];
            next = text.IndexOfAnyExcept(plain);
        }
        return encoded.Append(text).ToString();
    }

    /// <summary>
    /// The address of a file by its full path, as Chrome writes it. <see cref="Uri"/> would decode the <c>%20</c> of a name
    /// that also has a letter outside ASCII, which is then another file.
    /// </summary>
    public static string OfFile(string path)
    {
        bool hasDrive = StartsWithDrive(path);
        // \\server\share, from which a host's own loader may read.
        bool isShare = path.StartsWith(@"\\", StringComparison.Ordinal);
        string name = (hasDrive || isShare ? path.Replace('\\', '/') : path).Replace("%", "%25", StringComparison.Ordinal);
        string start =
            hasDrive ? "file:///"
            : isShare ? "file:"
            : "file://";
        return start + Encode(name, InFileName);
    }

    /// <summary>Whether a data: address reads as it is written.</summary>
    public static bool IsPlainData(string text) =>
        text.StartsWith("data:", StringComparison.Ordinal)
        && !text.AsSpan().ContainsAnyExcept(InOpaquePath)
        && !text.AsSpan().ContainsAny('?', '#');
}
