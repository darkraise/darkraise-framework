using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;
using System.Text;

namespace Darkraise.Remote.Ssh.Forwarding;

/// <summary>What a forward does: where it listens, and where the connections it takes lead.</summary>
/// <remarks>
/// <para>
/// Whoever reaches the address a forward listens on uses the forward, without any login. So it listens on
/// <see cref="SshForwardAddress.Loopback"/> unless others are meant to use it too, and then every program of every user of that
/// machine can still connect to it. A Unix socket can be kept to one user.
/// </para>
/// <para>SSH forwards TCP connections and Unix sockets. It has no way to forward UDP.</para>
/// </remarks>
[Experimental("DRREMOTE001")]
public sealed record SshForwardRequest
{
    // The longest path of any system that has Unix sockets. The path of a socket is far shorter, and the system that is given a
    // longer one says so; but one that fills a whole packet could not be sent to it.
    private const int MaxPathLength = 4_096;

    private SshForwardRequest(SshForwardKind kind, SshForwardAddress listen, SshForwardAddress? target)
    {
        Kind = kind;
        Listen = listen;
        Target = target;
    }

    /// <summary>Which side listens, and who names the target.</summary>
    public SshForwardKind Kind { get; }

    /// <summary>Where the forward listens: on the server for <see cref="SshForwardKind.Remote"/>, else on this machine.</summary>
    public SshForwardAddress Listen { get; }

    /// <summary>
    /// Where the connections lead, or null for <see cref="SshForwardKind.Dynamic"/>, where each program names its own target.
    /// </summary>
    public SshForwardAddress? Target { get; }

    /// <summary>
    /// Whether a forward that listens on a Unix socket of this machine first deletes the file at its path. Default false: a file
    /// that is there fails the start. It means nothing to a forward that listens on a port or on the server.
    /// </summary>
    /// <remarks>
    /// A program that ends without stopping its forward leaves the file of the socket behind, and nothing can listen on that path
    /// until the file is gone. Whatever file stands there is deleted, so set this only for a path that is the application's own.
    /// A forward that still listens on the path is stopped first: its end deletes the file that stands there then, and that
    /// would be the one of the forward that has taken its place.
    /// </remarks>
    public bool ReplaceSocketFile { get; init; }

    /// <summary>
    /// Listens on this machine. The server connects to the target for each connection and looks its name up, so the target is
    /// what the server can reach: <c>localhost</c> is the server itself.
    /// </summary>
    /// <param name="listen">The address on this machine. With port 0 the system chooses a free one.</param>
    /// <param name="target">The address as the server reaches it.</param>
    /// <returns>The request.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="listen"/> or <paramref name="target"/> is null.</exception>
    /// <exception cref="ArgumentException">
    /// <paramref name="target"/> is nothing to connect to: <see cref="SshForwardAddress.Any"/>, the port 0, or the path of a
    /// socket that is longer than 4,096 bytes in UTF-8.
    /// </exception>
    public static SshForwardRequest Local(SshForwardAddress listen, SshForwardAddress target) =>
        new(SshForwardKind.Local, Require(listen), RequireTarget(target));

    /// <summary>
    /// Asks the server to listen. This machine connects to the target for each connection and looks its name up, so the target
    /// is what this machine can reach: <c>localhost</c> is this machine itself.
    /// </summary>
    /// <remarks>
    /// The server may refuse, and it may listen on fewer addresses than it is asked to without saying so (see
    /// <see cref="SshForwardAddress.Any"/>).
    /// </remarks>
    /// <param name="listen">The address on the server. With port 0 the server chooses a free one.</param>
    /// <param name="target">The address as this machine reaches it.</param>
    /// <returns>The request.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="listen"/> or <paramref name="target"/> is null.</exception>
    /// <exception cref="ArgumentException">
    /// <paramref name="target"/> is nothing to connect to: <see cref="SshForwardAddress.Any"/> or the port 0. Or a path is longer
    /// than 4,096 bytes in UTF-8.
    /// </exception>
    public static SshForwardRequest Remote(SshForwardAddress listen, SshForwardAddress target) =>
        new(SshForwardKind.Remote, Require(listen), RequireTarget(target));

    /// <summary>
    /// Listens on this machine as a SOCKS5 proxy without a login. The server connects to the target each program asks for and
    /// looks its name up. SOCKS4, and the commands BIND and UDP ASSOCIATE, are not served.
    /// </summary>
    /// <param name="listen">The address on this machine. With port 0 the system chooses a free one.</param>
    /// <returns>The request.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="listen"/> is null.</exception>
    /// <exception cref="ArgumentException">
    /// <paramref name="listen"/> is the path of a socket that is longer than 4,096 bytes in UTF-8.
    /// </exception>
    public static SshForwardRequest Dynamic(SshForwardAddress listen) =>
        new(SshForwardKind.Dynamic, Require(listen), target: null);

    private static SshForwardAddress RequireTarget(
        SshForwardAddress target,
        [CallerArgumentExpression(nameof(target))] string? paramName = null
    )
    {
        Require(target, paramName);
        if (target is { Path: null } and ({ Host: "*" } or { Port: 0 }))
        {
            throw new ArgumentException(
                $"A forward cannot connect to {target}: it needs one host and a port above 0.",
                paramName
            );
        }

        return target;
    }

    private static SshForwardAddress Require(
        SshForwardAddress address,
        [CallerArgumentExpression(nameof(address))] string? paramName = null
    )
    {
        ArgumentNullException.ThrowIfNull(address, paramName);
        if (address.Path is { } path && Encoding.UTF8.GetByteCount(path) > MaxPathLength)
        {
            throw new ArgumentException("The path of a socket is at most 4,096 bytes long in UTF-8.", paramName);
        }

        return address;
    }
}
