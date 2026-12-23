using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Text;

namespace Darkraise.Remote;

/// <summary>The host and port a remote connection is made to.</summary>
/// <remarks>
/// The host is checked here once and for all, because it is written into proxy requests, <c>known_hosts</c> lines, prompts
/// and log lines as it is. It is at most 255 bytes long in UTF-8 and does not start with <c>-</c>. It holds no white space,
/// no control character (bidirectional controls and zero-width characters count as such) and none of
/// <c>' ` " $ \ ; &amp; &lt; &gt; | ( ) { } , * ? ! # @ /</c>. A colon, a square bracket or a percent sign appears only in
/// an IPv6 literal, which may stand in one pair of brackets and may name a zone, as <c>[fe80::1%eth0]</c> does. A name beyond
/// US-ASCII is looked up, and handed to a proxy, as it is written. Its ASCII form, which starts with <c>xn--</c>, is understood
/// everywhere, and is the only one for a name with a zero-width joiner in it.
/// </remarks>
/// <param name="Host">The host name or address literal. It is neither null nor empty.</param>
/// <param name="Port">The port, from 1 to 65535.</param>
/// <exception cref="ArgumentNullException"><paramref name="Host"/> is null.</exception>
/// <exception cref="ArgumentException"><paramref name="Host"/> is empty, or breaks a rule above.</exception>
/// <exception cref="ArgumentOutOfRangeException"><paramref name="Port"/> is below 1 or above 65535.</exception>
[Experimental("DRREMOTE001")]
public sealed record RemoteEndpoint(string Host, int Port)
{
    private const int MaxHostLength = 255;

    // Each of these means something of its own to a shell, a URL, a list of patterns or a header.
    private const string RefusedCharacters = "'`\"$\\;&<>|(){},*?!#@/";

    /// <summary>The host name or address literal.</summary>
    public string Host { get; } = RequireHost(Host, nameof(Host));

    /// <summary>The port, from 1 to 65535.</summary>
    public int Port { get; } = RequirePort(Port);

    // The host as an address, without its brackets, or null when it is a name. A short form such as 127.1 is an address, as
    // it is to the resolvers of the systems.
    internal IPAddress? Address => ParseLiteral(Host);

    /// <summary>
    /// Formats the endpoint as <c>host:port</c>, with an IPv6 literal in square brackets. A host already written in
    /// brackets is left as it is.
    /// </summary>
    /// <returns>The text, such as <c>example.org:22</c> or <c>[::1]:22</c>.</returns>
    public override string ToString() =>
        !Host.StartsWith('[') && Address is { AddressFamily: AddressFamily.InterNetworkV6 }
            ? string.Create(CultureInfo.InvariantCulture, $"[{Host}]:{Port}")
            : string.Create(CultureInfo.InvariantCulture, $"{Host}:{Port}");

    private static string RequireHost(string host, string paramName)
    {
        ArgumentException.ThrowIfNullOrEmpty(host, paramName);
        if (Encoding.UTF8.GetByteCount(host) > MaxHostLength)
        {
            throw new ArgumentException("A host is at most 255 bytes long in UTF-8.", paramName);
        }

        if (host[0] == '-')
        {
            throw new ArgumentException("A host does not start with a hyphen, which would make an option of it.", paramName);
        }

        foreach (char c in host)
        {
            if (char.IsWhiteSpace(c) || RemoteText.IsEscaped(c) || RefusedCharacters.Contains(c))
            {
                throw new ArgumentException(
                    $"A host with white space, a control character or one of {RefusedCharacters} in it is refused.",
                    paramName
                );
            }
        }

        if (host.AsSpan().IndexOfAny(":[]%") >= 0 && ParseLiteral(host) is not { AddressFamily: AddressFamily.InterNetworkV6 })
        {
            throw new ArgumentException(
                "A host holds ':', '[', ']' or '%' only when it is an IPv6 literal, bare or in one pair of brackets.",
                paramName
            );
        }

        return host;
    }

    private static int RequirePort(int port)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(port, 1, nameof(Port));
        ArgumentOutOfRangeException.ThrowIfGreaterThan(port, IPEndPoint.MaxPort, nameof(Port));
        return port;
    }

    // IPAddress.TryParse alone takes more than a literal: a port behind the brackets, and anything at all behind a '%'.
    private static IPAddress? ParseLiteral(string host)
    {
        ReadOnlySpan<char> text = host;
        if (text is ['[', .., ']'])
        {
            text = text[1..^1];
        }

        int zone = text.IndexOf('%');
        return
            text.IndexOfAny('[', ']') < 0
            && (zone < 0 || (zone < text.Length - 1 && text[(zone + 1)..].IndexOfAny(':', '%') < 0))
            && IPAddress.TryParse(text, out IPAddress? address)
            ? address
            : null;
    }
}
