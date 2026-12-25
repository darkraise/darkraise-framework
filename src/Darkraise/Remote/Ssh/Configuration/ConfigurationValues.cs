using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Net;
using System.Text;

namespace Darkraise.Remote.Ssh.Configuration;

// Readers of one value of a configuration each, for the evaluation and for whoever applies its result. False and null mean that
// OpenSSH would not take the value either. The words are read in any case.
[Experimental("DRREMOTE001")]
internal static class ConfigurationValues
{
    private const string UriScheme = "ssh://";

    // OpenSSH counts seconds in an int.
    private const long MaxSeconds = int.MaxValue;

    // `90`, `1m30s`, `2h`: numbers with a unit of s, m, h, d or w, the seconds' to be left out. `none` is infinite.
    public static bool TryReadTime(string text, out TimeSpan time)
    {
        time = default;
        if (IsWord(text, "none"))
        {
            time = Timeout.InfiniteTimeSpan;
            return true;
        }

        long seconds = 0;
        ReadOnlySpan<char> rest = text;
        do
        {
            int digits = rest.IndexOfAnyExceptInRange('0', '9');
            ReadOnlySpan<char> number = digits < 0 ? rest : rest[..digits];
            if (!long.TryParse(number, NumberStyles.None, CultureInfo.InvariantCulture, out long count) || count > MaxSeconds)
            {
                return false;
            }

            long unit = 1;
            if (digits >= 0)
            {
                unit = rest[digits] switch
                {
                    's' or 'S' => 1,
                    'm' or 'M' => 60,
                    'h' or 'H' => 60 * 60,
                    'd' or 'D' => 24 * 60 * 60,
                    'w' or 'W' => 7 * 24 * 60 * 60,
                    _ => 0,
                };
            }

            seconds += count * unit;
            if (unit == 0 || seconds > MaxSeconds)
            {
                return false;
            }

            rest = digits < 0 ? default : rest[(digits + 1)..];
        } while (!rest.IsEmpty);

        time = TimeSpan.FromSeconds(seconds);
        return true;
    }

    // `512M`, `1G`: a number with a unit of K, M or G, each 1,024 times the one before, or with none. `default` is 0.
    public static bool TryReadSize(string text, out long size)
    {
        size = 0;
        if (IsWord(text, "default"))
        {
            return true;
        }

        int shift = text switch
        {
            [.., 'k' or 'K'] => 10,
            [.., 'm' or 'M'] => 20,
            [.., 'g' or 'G'] => 30,
            _ => 0,
        };
        ReadOnlySpan<char> number = shift == 0 ? text : text.AsSpan(0, text.Length - 1);
        if (
            !long.TryParse(number, NumberStyles.None, CultureInfo.InvariantCulture, out long count)
            || count > long.MaxValue >> shift
        )
        {
            return false;
        }

        size = count << shift;
        return true;
    }

    public static bool TryReadFlag(string text, out bool flag)
    {
        flag = IsWord(text, "yes") || IsWord(text, "true");
        return flag || IsWord(text, "no") || IsWord(text, "false");
    }

    // Digits alone, not the name of a service. 0 is read too, which only a forward the server listens for may ask for.
    public static bool TryReadPort(string text, out int port) =>
        int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out port) && port <= IPEndPoint.MaxPort;

    // One end of a forward: `[address:]port`, or the path of a socket, which has a `/` in it. Brackets keep an address or a path
    // with colons whole. The address is null when none was given, which is not the same as an empty one.
    public static bool TryReadForwardEnd(string text, out string? host, out int port, out string? path)
    {
        host = null;
        port = 0;
        path = null;
        bool isBracketed = text is ['[', .., ']'] && text.IndexOf(']') == text.Length - 1;
        if (text.Contains('/'))
        {
            path = isBracketed ? text[1..^1] : text;
            return true;
        }

        int colon = text.LastIndexOf(':');
        if (colon < 0)
        {
            return TryReadPort(text, out port);
        }

        string address = text[..colon];
        if (address is ['[', .., ']'])
        {
            address = address[1..^1];
        }
        else if (address.Contains(':'))
        {
            return false;
        }

        if (address.AsSpan().IndexOfAny('[', ']') >= 0 || !TryReadPort(text[(colon + 1)..], out port))
        {
            return false;
        }

        host = address;
        return true;
    }

    // The hosts of a ProxyJump other than `none`, in the order they are dialled, each `[user@]host[:port]` or in the form
    // `ssh://[user@]host[:port]`, whose user is percent-encoded. White space around a comma is dropped.
    public static IReadOnlyList<(string? User, string Host, int? Port)>? ReadJump(string text)
    {
        List<(string? User, string Host, int? Port)> hops = [];
        foreach (string part in text.Split(',', StringSplitOptions.TrimEntries))
        {
            bool isUri = part.StartsWith(UriScheme, StringComparison.OrdinalIgnoreCase);
            string hop = isUri ? part[UriScheme.Length..] : part;
            int at = hop.LastIndexOf('@');
            string? user = at < 0 ? null : hop[..at];
            if (isUri && user is not null)
            {
                user = DecodeUser(user);
                if (user is null)
                {
                    return null;
                }
            }

            if (
                user is ""
                || (user is not null && user.Any(static c => c != '\\' && RemoteText.IsEscaped(c)))
                || !TryReadHop(hop[(at + 1)..], out string host, out int? port)
            )
            {
                return null;
            }

            hops.Add((user, host, port));
        }

        return hops;
    }

    // Whether the text matches a list of patterns, which commas part. A pattern behind a `!` that matches outdoes the others.
    public static bool Matches(string text, string patternList, bool ignoreCase)
    {
        bool isMatched = false;
        foreach (Range part in patternList.AsSpan().Split(','))
        {
            ReadOnlySpan<char> pattern = patternList.AsSpan(part);
            bool isNegated = pattern is ['!', ..];
            if (RemotePattern.Matches(text, isNegated ? pattern[1..] : pattern, ignoreCase))
            {
                if (isNegated)
                {
                    return false;
                }

                isMatched = true;
            }
        }

        return isMatched;
    }

    // A list of algorithms as the options that take one mean it. A plain list replaces the defaults, `+` appends to them, `-`
    // takes away from them what its patterns match, and `^` puts its names in front of them. With `wildcards` an entry that holds
    // a `*` or a `?` stands for every name of `all` it matches, in that order. Names nobody knows are left in for the caller.
    public static IReadOnlyList<string> Assemble(
        string list,
        IReadOnlyList<string> defaults,
        IReadOnlyList<string> all,
        bool wildcards
    )
    {
        string names = list is ['+' or '-' or '^', ..] ? list[1..] : list;
        IEnumerable<string> own = names
            .Split(',', StringSplitOptions.RemoveEmptyEntries)
            .SelectMany(entry =>
                wildcards && entry.AsSpan().IndexOfAny('*', '?') >= 0
                    ? all.Where(name => RemotePattern.Matches(name, entry, ignoreCase: false))
                    : [entry]
            );
        IEnumerable<string> assembled = list switch
        {
            ['+', ..] => defaults.Concat(own),
            ['-', ..] => defaults.Where(name => !Matches(name, names, ignoreCase: false)),
            ['^', ..] => own.Concat(defaults),
            _ => own,
        };
        return [.. assembled.Distinct()];
    }

    internal static bool IsWord(string text, string word) => string.Equals(text, word, StringComparison.OrdinalIgnoreCase);

    // An address of IPv6 stands in brackets. An empty port is none, as in OpenSSH.
    private static bool TryReadHop(string text, out string host, out int? port)
    {
        host = text;
        port = null;
        string rest = "";
        int end = text.StartsWith('[') ? text.IndexOf(']') + 1 : text.IndexOf(':');
        if (end > 0)
        {
            host = text.StartsWith('[') ? text[1..(end - 1)] : text[..end];
            rest = text[end..];
        }

        if (
            end == 0
            || host.Length == 0
            || host.Any(static c => char.IsWhiteSpace(c) || c is '[' or ']' or '/')
            || rest is not ("" or [':', ..])
        )
        {
            return false;
        }

        if (rest.Length > 1)
        {
            if (!TryReadPort(rest[1..], out int number) || number == 0)
            {
                return false;
            }

            port = number;
        }

        return true;
    }

    // Null when a `%` is not followed by two hexadecimal digits or what they encode is not UTF-8.
    private static string? DecodeUser(string text)
    {
        if (!text.Contains('%'))
        {
            return text;
        }

        byte[] bytes = Encoding.UTF8.GetBytes(text);
        int length = 0;
        for (int i = 0; i < bytes.Length; i++)
        {
            byte value = bytes[i];
            if (value == '%')
            {
                if (
                    i + 2 >= bytes.Length
                    || !byte.TryParse(
                        bytes.AsSpan(i + 1, 2),
                        NumberStyles.AllowHexSpecifier,
                        CultureInfo.InvariantCulture,
                        out value
                    )
                )
                {
                    return null;
                }

                i += 2;
            }

            bytes[length++] = value;
        }

        try
        {
            return new UTF8Encoding(false, throwOnInvalidBytes: true).GetString(bytes, 0, length);
        }
        catch (DecoderFallbackException)
        {
            return null;
        }
    }
}
