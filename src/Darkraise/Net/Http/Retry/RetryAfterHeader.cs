using System.Globalization;

namespace Darkraise.Net.Http.Retry;

/// <summary>Reads the wait that a <c>Retry-After</c> header asks for (RFC 9110, section 10.2.3).</summary>
internal static class RetryAfterHeader
{
    /// <summary>Reads a number of seconds or an HTTP date.</summary>
    /// <param name="value">The value of the header, or null when there is none.</param>
    /// <param name="now">The time that a date is compared with.</param>
    /// <returns>
    /// The wait: zero for a date that has passed, <see cref="TimeSpan.MaxValue"/> for more seconds than a time span holds; or null
    /// when the value is neither form.
    /// </returns>
    internal static TimeSpan? Parse(string? value, DateTimeOffset now)
    {
        value = value?.Trim();
        if (string.IsNullOrEmpty(value))
            return null;

        // Integer seconds form: "Retry-After: 120"
        if (value.All(char.IsAsciiDigit))
            return
                long.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var seconds)
                && seconds <= TimeSpan.MaxValue.Ticks / TimeSpan.TicksPerSecond
                ? TimeSpan.FromSeconds(seconds)
                : TimeSpan.MaxValue;

        // HTTP-date form: "Retry-After: Wed, 21 Oct 2015 07:28:00 GMT"
        if (
            !DateTimeOffset.TryParseExact(
                value,
                "ddd, dd MMM yyyy HH:mm:ss 'GMT'",
                CultureInfo.InvariantCulture,
                DateTimeStyles.AssumeUniversal,
                out var date
            )
        )
            return null;

        var remaining = date - now;
        return remaining > TimeSpan.Zero ? remaining : TimeSpan.Zero;
    }
}
