using System.Buffers;
using System.Net.Http.Headers;

namespace Darkraise.Net.Http.Internal;

/// <summary>
/// Refuses header text that would leave its line. .NET writes a value that was added without validation as it stands, so a
/// line break in it would put a header, or a request, of somebody else's making on the wire.
/// </summary>
internal static class HeaderLines
{
    private static readonly SearchValues<char> Breaks = SearchValues.Create("\r\n\0");

    /// <summary>Checks every header of the request and of its body.</summary>
    /// <exception cref="ArgumentException">A name or value holds CR, LF or NUL.</exception>
    public static void ThrowIfBroken(HttpRequestMessage request, string paramName)
    {
        ThrowIfBroken(request.Headers, paramName);
        if (request.Content is { } content)
            ThrowIfBroken(content.Headers, paramName);
    }

    /// <summary>Checks one header. The message of the exception names the header and never holds its value.</summary>
    /// <exception cref="ArgumentException">The name or the value holds CR, LF or NUL.</exception>
    public static void ThrowIfBroken(string name, string? value, string paramName)
    {
        if (name.AsSpan().ContainsAny(Breaks) || value.AsSpan().ContainsAny(Breaks))
            throw new ArgumentException(
                $"The header '{Printable(name)}' holds a line break or a NUL character in its name or value.",
                paramName
            );
    }

    /// <summary>A header's name for a message: control characters become question marks.</summary>
    private static string Printable(string name) => string.Concat(name.Select(c => char.IsControl(c) ? '?' : c));

    private static void ThrowIfBroken(HttpHeaders headers, string paramName)
    {
        foreach (var (name, values) in headers.NonValidated)
        {
            foreach (var value in values)
                ThrowIfBroken(name, value, paramName);
        }
    }
}
