using System.Globalization;

namespace Darkraise.Web.Networking;

/// <summary>What the <c>Cache-Control</c> headers of a request or an answer say to a private cache (RFC 9111 §5.2).</summary>
/// <param name="NoStore">Whether nothing may be kept.</param>
/// <param name="NoCache">Whether the server is asked before each use; also for a <c>no-cache</c> that names headers.</param>
/// <param name="MaxAge">How long an answer is fresh; null when that is not said, zero when it is not readable.</param>
/// <param name="Immutable">Whether a fresh answer does not change (RFC 8246).</param>
internal readonly record struct CacheControl(bool NoStore, bool NoCache, TimeSpan? MaxAge, bool Immutable)
{
    /// <summary>Reads the headers.</summary>
    /// <param name="headers">All headers of the message.</param>
    /// <returns>What they say.</returns>
    public static CacheControl Of(IReadOnlyList<NetworkHeader> headers)
    {
        CacheControl control = default;
        bool isTold = false;
        bool hasPragma = false;
        foreach (NetworkHeader header in headers)
        {
            if (header.Name.Equals("Cache-Control", StringComparison.OrdinalIgnoreCase))
            {
                isTold = true;
                control = control.With(header.Value);
            }
            else if (header.Name.Equals("Pragma", StringComparison.OrdinalIgnoreCase))
                hasPragma |= header.Value.Contains("no-cache", StringComparison.OrdinalIgnoreCase);
        }
        return hasPragma && !isTold ? control with { NoCache = true } : control;
    }

    /// <summary>Reads a count of seconds, as <c>max-age</c> and <c>Age</c> have it.</summary>
    /// <param name="text">The text.</param>
    /// <returns>The time, a very long one when the count is larger than an <see cref="int"/>; null for no count.</returns>
    public static TimeSpan? Seconds(ReadOnlySpan<char> text)
    {
        if (text.IsEmpty || text.ContainsAnyExceptInRange('0', '9'))
            return null;
        return TimeSpan.FromSeconds(
            int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out int seconds) ? seconds : int.MaxValue
        );
    }

    private CacheControl With(ReadOnlySpan<char> text)
    {
        CacheControl control = this;
        while (!text.IsEmpty)
        {
            int end = EndOfDirective(text, ',');
            ReadOnlySpan<char> name = text[..end];
            ReadOnlySpan<char> value = default;
            if (name.IndexOf('=') is >= 0 and var split)
            {
                value = name[(split + 1)..].Trim(" \t").Trim('"');
                name = name[..split];
            }
            name = name.Trim(" \t");
            if (Is(name, "no-store"))
                control = control with { NoStore = true };
            else if (Is(name, "no-cache"))
                control = control with { NoCache = true };
            else if (Is(name, "immutable"))
                control = control with { Immutable = true };
            else if (Is(name, "max-age") && control.MaxAge is null)
                control = control with { MaxAge = Seconds(value) ?? TimeSpan.Zero };
            text = end == text.Length ? default : text[(end + 1)..];
        }
        return control;

        static bool Is(ReadOnlySpan<char> name, string known) => name.Equals(known, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Gets where the first directive of a text ends: at the mark between two, which counts as none in quotes.</summary>
    public static int EndOfDirective(ReadOnlySpan<char> text, char mark)
    {
        bool isQuoted = false;
        for (int i = 0; i < text.Length; i++)
        {
            if (text[i] == '"')
                isQuoted = !isQuoted;
            else if (text[i] == '\\' && isQuoted)
                i++;
            else if (text[i] == mark && !isQuoted)
                return i;
        }
        return text.Length;
    }
}
