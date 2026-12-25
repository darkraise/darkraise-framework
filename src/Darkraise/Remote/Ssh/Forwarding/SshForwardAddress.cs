using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Net;

namespace Darkraise.Remote.Ssh.Forwarding;

/// <summary>One end of a forward: a host and a port, or a Unix socket.</summary>
/// <remarks>
/// <para>
/// A forward listens on one address and connects to another. Whoever reaches the first uses the forward without any login, so
/// <see cref="Loopback"/> is the one to listen on, unless other machines are meant to use the forward as well.
/// </para>
/// <para>
/// Two addresses are equal when their hosts, their ports and their paths are written alike, so the case of a letter and the form
/// of an address count.
/// </para>
/// </remarks>
[Experimental("DRREMOTE001")]
public sealed record SshForwardAddress
{
    private SshForwardAddress(string? host, int port, string? path)
    {
        Host = host;
        Port = port;
        Path = path;
    }

    /// <summary>
    /// The host name or address literal, an IPv6 one without brackets. It is <c>localhost</c> for <see cref="Loopback"/>,
    /// <c>*</c> for <see cref="Any"/>, and null for a Unix socket.
    /// </summary>
    public string? Host { get; }

    /// <summary>The port, from 0 to 65535. It is 0 for a Unix socket.</summary>
    public int Port { get; }

    /// <summary>The path of the Unix socket, or null when this is a host and a port.</summary>
    public string? Path { get; }

    /// <summary>
    /// The loopback addresses, IPv4 and IPv6, of the machine the forward listens on: only programs on that machine reach them.
    /// </summary>
    /// <param name="port">The port, from 0 to 65535. With 0 the system that listens chooses a free one.</param>
    /// <returns>The address, whose <see cref="Host"/> is <c>localhost</c>.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="port"/> is below 0 or above 65535.</exception>
    public static SshForwardAddress Loopback(int port) => new("localhost", RequirePort(port), path: null);

    /// <summary>
    /// Every address of the machine the forward listens on, so that whoever reaches that machine over a network uses the forward.
    /// </summary>
    /// <remarks>
    /// Where the forward listens on the server, the server decides what this means and does not say what it chose: OpenSSH's
    /// listens on the loopback addresses all the same, unless its option <c>GatewayPorts</c> allows more.
    /// </remarks>
    /// <param name="port">The port, from 0 to 65535. With 0 the system that listens chooses a free one.</param>
    /// <returns>The address, whose <see cref="Host"/> is <c>*</c>. A forward can listen on it, but not connect to it.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="port"/> is below 0 or above 65535.</exception>
    public static SshForwardAddress Any(int port) => new("*", RequirePort(port), path: null);

    /// <summary>One host and port. The side that listens on it, or connects to it, looks a name up.</summary>
    /// <param name="host">
    /// The host name or address literal. It keeps the rules of <see cref="RemoteEndpoint"/>, so an IPv6 literal may stand in
    /// brackets, and <c>*</c> is refused: that is <see cref="Any"/>.
    /// </param>
    /// <param name="port">
    /// The port, from 0 to 65535. With 0 the system that listens chooses a free one; a forward cannot connect to it.
    /// </param>
    /// <returns>The address.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="host"/> is null.</exception>
    /// <exception cref="ArgumentException"><paramref name="host"/> is empty, or breaks one of those rules.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="port"/> is below 0 or above 65535.</exception>
    public static SshForwardAddress Tcp(string host, int port)
    {
        ArgumentNullException.ThrowIfNull(host);

        // An endpoint has the rules for the host. It has no port 0, so the port is checked apart.
        string allowed = new RemoteEndpoint(host, IPEndPoint.MaxPort).Host;
        return new SshForwardAddress(allowed is ['[', .., ']'] ? allowed[1..^1] : allowed, RequirePort(port), path: null);
    }

    /// <summary>A Unix socket, by its path on the machine that has it.</summary>
    /// <remarks>
    /// OpenSSH's server leaves the file of a socket it listened on behind, when the forward stops as well as when the link is
    /// lost, and refuses to listen on that path again until somebody has deleted the file. It deletes the file itself only when
    /// it is configured with <c>StreamLocalBindUnlink yes</c>. So a forward that listens on the server takes a new path each
    /// time, or the application deletes the file first, with a command on the server.
    /// </remarks>
    /// <param name="path">
    /// The path. The other side is given it as it is. It may hold control characters: pass it through
    /// <see cref="RemoteText.Escape(string, int, bool)"/> before showing or logging it.
    /// </param>
    /// <returns>The address.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="path"/> is null.</exception>
    /// <exception cref="ArgumentException"><paramref name="path"/> is empty or holds the character U+0000.</exception>
    public static SshForwardAddress UnixSocket(string path)
    {
        ArgumentException.ThrowIfNullOrEmpty(path);
        if (path.Contains('\0'))
        {
            // A system ends a path there, so the socket would be another one than the text says.
            throw new ArgumentException("The path of a socket does not hold the character U+0000.", nameof(path));
        }

        return new SshForwardAddress(host: null, port: 0, path);
    }

    /// <summary>
    /// Formats the address as <c>host:port</c>, with an IPv6 literal in square brackets, or as the path of its socket.
    /// </summary>
    /// <returns>
    /// The text, such as <c>localhost:8080</c>, <c>*:8080</c>, <c>[::1]:80</c> or <c>/run/app.sock</c>.
    /// </returns>
    public override string ToString() =>
        Path
        ?? (
            Host?.Contains(':') == true
                ? string.Create(CultureInfo.InvariantCulture, $"[{Host}]:{Port}")
                : string.Create(CultureInfo.InvariantCulture, $"{Host}:{Port}")
        );

    private static int RequirePort(int port)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(port);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(port, IPEndPoint.MaxPort);
        return port;
    }
}
