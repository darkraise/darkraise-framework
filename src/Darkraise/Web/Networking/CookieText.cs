using System.Buffers;
using System.Globalization;
using System.Text;

namespace Darkraise.Web.Networking;

/// <summary>A cookie as a <c>Set-Cookie</c> header or a script writes it (RFC 6265bis §5.6), before it is known who may set it.</summary>
/// <param name="Name">The name; may be empty.</param>
/// <param name="Value">The value.</param>
/// <param name="Domain">The domain in lower case, without a dot at its start; null when none is named.</param>
/// <param name="Path">The path; null when none is named that starts with a slash.</param>
/// <param name="Expires">When it ends, at most 400 days from now; null for the end of the session.</param>
/// <param name="IsSecure">Whether <c>Secure</c> is there.</param>
/// <param name="IsHttpOnly">Whether <c>HttpOnly</c> is there.</param>
/// <param name="SameSite">The <c>SameSite</c>.</param>
/// <param name="SaysSameSite">Whether one that is known was there.</param>
internal readonly record struct CookieText(
    string Name,
    string Value,
    string? Domain,
    string? Path,
    DateTimeOffset? Expires,
    bool IsSecure,
    bool IsHttpOnly,
    CookieSameSite SameSite,
    bool SaysSameSite
)
{
    /// <summary>The most bytes of a name and its value.</summary>
    public const int MaxBytes = 4096;

    /// <summary>The most characters of an attribute, and of a path that comes from the address.</summary>
    public const int MaxAttribute = 1024;

    private static readonly SearchValues<char> Controls = SearchValues.Create([
        .. Enumerable.Range(0, 32).Where(c => c != '\t').Select(c => (char)c),
        '\u007f',
    ]);

    /// <summary>The longest a cookie is kept.</summary>
    public static TimeSpan MaxLifetime { get; } = TimeSpan.FromDays(400);

    /// <summary>Reads a cookie and its attributes.</summary>
    /// <param name="text">The text.</param>
    /// <param name="now">The time a lifetime counts from.</param>
    /// <returns>The cookie; null for a text that is dropped.</returns>
    public static CookieText? Parse(string text, DateTimeOffset now)
    {
        if (HasControl(text))
            return null;
        ReadOnlySpan<char> rest = text;
        ReadOnlySpan<char> pair = Cut(ref rest, ';');
        ReadOnlySpan<char> value = pair;
        ReadOnlySpan<char> name = pair.Contains('=') ? Cut(ref value, '=') : default;
        name = Trim(name);
        value = Trim(value);
        if (name.IsEmpty && value.IsEmpty || !Fits(name, value))
            return null;
        string? domain = null;
        string? path = null;
        DateTimeOffset? expires = null;
        DateTimeOffset? ends = null;
        bool isSecure = false;
        bool isHttpOnly = false;
        CookieSameSite? sameSite = null;
        while (!rest.IsEmpty)
        {
            ReadOnlySpan<char> content = Cut(ref rest, ';');
            ReadOnlySpan<char> attribute = Trim(Cut(ref content, '='));
            content = Trim(content);
            if (content.Length > MaxAttribute)
                continue;
            if (Is(attribute, "expires"))
                expires = CookieDate.Parse(content) ?? expires;
            else if (Is(attribute, "max-age"))
                ends = EndOf(content, now) ?? ends;
            else if (Is(attribute, "domain"))
                domain = content.TrimStart('.').Length is 0
                    ? null
                    : (content[0] == '.' ? content[1..] : content).ToString().ToLowerInvariant();
            else if (Is(attribute, "path"))
                path = content.StartsWith('/') ? content.ToString() : null;
            else if (Is(attribute, "secure"))
                isSecure = true;
            else if (Is(attribute, "httponly"))
                isHttpOnly = true;
            else if (Is(attribute, "samesite"))
                sameSite =
                    Is(content, "none") ? CookieSameSite.None
                    : Is(content, "strict") ? CookieSameSite.Strict
                    : Is(content, "lax") ? CookieSameSite.Lax
                    : null;
        }
        expires = ends ?? expires;
        if (expires > now + MaxLifetime)
            expires = now + MaxLifetime;
        return new CookieText(
            name.ToString(),
            value.ToString(),
            domain,
            path,
            expires,
            isSecure,
            isHttpOnly,
            sameSite ?? CookieSameSite.Lax,
            sameSite is not null
        );
    }

    /// <summary>Gets whether a text has a character that would break a header.</summary>
    /// <param name="text">The text.</param>
    /// <returns>Whether it has one.</returns>
    public static bool HasControl(ReadOnlySpan<char> text) => text.ContainsAny(Controls);

    /// <summary>Gets whether a name and its value are within <see cref="MaxBytes"/>.</summary>
    /// <param name="name">The name.</param>
    /// <param name="value">The value.</param>
    /// <returns>Whether they are.</returns>
    public static bool Fits(ReadOnlySpan<char> name, ReadOnlySpan<char> value) =>
        name.Length + value.Length <= MaxBytes
        && Encoding.UTF8.GetByteCount(name) + Encoding.UTF8.GetByteCount(value) <= MaxBytes;

    private static DateTimeOffset? EndOf(ReadOnlySpan<char> seconds, DateTimeOffset now)
    {
        bool isPast = seconds.StartsWith('-');
        ReadOnlySpan<char> digits = isPast ? seconds[1..] : seconds;
        if (digits.IsEmpty || digits.ContainsAnyExceptInRange('0', '9'))
            return null;
        digits = digits.TrimStart('0');
        if (isPast || digits.IsEmpty)
            return DateTimeOffset.MinValue;
        // Nine digits are more than 400 days.
        return digits.Length > 8
            ? now + MaxLifetime
            : now.AddSeconds(int.Parse(digits, NumberStyles.None, CultureInfo.InvariantCulture));
    }

    // The text up to a mark, of which the rest then holds what follows the mark.
    private static ReadOnlySpan<char> Cut(ref ReadOnlySpan<char> rest, char mark)
    {
        int end = rest.IndexOf(mark);
        ReadOnlySpan<char> part = end < 0 ? rest : rest[..end];
        rest = end < 0 ? default : rest[(end + 1)..];
        return part;
    }

    private static ReadOnlySpan<char> Trim(ReadOnlySpan<char> text) => text.Trim(" \t");

    private static bool Is(ReadOnlySpan<char> text, string name) => text.Equals(name, StringComparison.OrdinalIgnoreCase);
}
