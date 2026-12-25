using System.Diagnostics.CodeAnalysis;
using Darkraise.Logging;
using Darkraise.Remote.Connections;

namespace Darkraise.Remote.Telnet;

/// <summary>Where <see cref="TcpTerminal.ConnectAsync"/> connects to, and how.</summary>
/// <remarks>
/// A connect copies the options and checks the copy before it does anything else. So one object serves any number of connects,
/// also at the same time, and changing it changes nothing about those that have begun. The properties themselves check nothing.
/// </remarks>
[Experimental("DRREMOTE001")]
public sealed class TcpTerminalOptions
{
    /// <summary>Creates options with the two values that have no default.</summary>
    /// <param name="host">The host, as <see cref="Host"/> has it.</param>
    /// <param name="port">The port, as <see cref="Port"/> has it.</param>
    /// <exception cref="ArgumentNullException"><paramref name="host"/> is null.</exception>
    public TcpTerminalOptions(string host, int port)
    {
        ArgumentNullException.ThrowIfNull(host);
        Host = host;
        Port = port;
    }

    /// <summary>The host to connect to: a name or an address literal, by the rules of <see cref="RemoteEndpoint"/>.</summary>
    public string Host { get; set; }

    /// <summary>The port, from 1 to 65535. There is no usual one: a console server often has one for each of its lines.</summary>
    public int Port { get; set; }

    /// <summary>
    /// The way to the host. The default is <see cref="ConnectionRoute.Direct"/>, a TCP connection to the host itself;
    /// <see cref="Socks5Route"/> and <see cref="HttpConnectRoute"/> go through a proxy. <c>SshJumpRoute</c> of
    /// <c>Darkraise.Remote.Ssh</c> leads through an SSH server, which encrypts the session as far as that server and not behind
    /// it.
    /// </summary>
    public ConnectionRoute Route { get; set; } = ConnectionRoute.Direct;

    /// <summary>
    /// How long it may take to reach the host. The default is 30 seconds. It is above zero and at most 4,294,967,294 milliseconds
    /// (about 49 days), or <see cref="Timeout.InfiniteTimeSpan"/> for no limit. The time in which a proxy's route asks the
    /// application for credentials does not count.
    /// </summary>
    public TimeSpan ConnectTimeout { get; set; } = TimeSpan.FromSeconds(30);

    /// <summary>
    /// How long the connection may be silent before the system asks the other end whether it is still there. The default is 30
    /// seconds. <see cref="TimeSpan.Zero"/> and <see cref="Timeout.InfiniteTimeSpan"/> turn the questions off; any other value is
    /// above zero and at most 4,294,967,294 milliseconds.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The questions are TCP's own, and nothing of them shows in the session. An end that is gone shows after four intervals, as
    /// long as nothing that was sent to it still waits to be acknowledged. Once a key was typed into the dead connection, the
    /// system's own limit for sending it again counts instead: Linux asks no question then and gives up after about 15 minutes.
    /// </para>
    /// <para>
    /// The session then fails with a transient <see cref="RemoteConnectionException"/>, and not with the
    /// <see cref="RemoteTimeoutException"/> of an SSH connection, because it is the system that notices.
    /// </para>
    /// <para>
    /// The system takes the interval in whole seconds, so it is rounded up, to 32,767 at most. The other end is that of the TCP
    /// connection, which with a proxy is the proxy. A route that leads through another connection, such as one of SSH, has the
    /// keep-alive of that connection, and nothing is set for it here.
    /// </para>
    /// </remarks>
    public TimeSpan KeepAliveInterval { get; set; } = TimeSpan.FromSeconds(30);

    /// <summary>
    /// The caps on what the other side may ask of this one. The default is <see cref="RemoteLimits.Default"/>. A session without
    /// a protocol asks for nothing, so only a proxy on the way is held to one: <see cref="RemoteLimits.MaxProxyResponseLength"/>.
    /// </summary>
    public RemoteLimits Limits { get; set; } = RemoteLimits.Default;

    /// <summary>
    /// The logger the session writes to, or null, the default, for none. No line holds anything that was typed or shown. It is
    /// called from the threads that serve the session, so it must not block.
    /// </summary>
    public ISimpleLogger? Logger { get; set; }

    /// <summary>
    /// Told of each phase as the connect enters it, or null, the default, for nobody. It is told nothing any more once
    /// <see cref="TcpTerminal.ConnectAsync"/> has returned or thrown. It is called from the threads that serve the connect, so it
    /// must not block.
    /// </summary>
    public IProgress<RemoteProgress>? Progress { get; set; }

    // The clock of every limit of the session. A test moves its own.
    internal TimeProvider Time { get; set; } = TimeProvider.System;

    // What a connect goes by: a copy, whose accessors check what the properties let pass, null included.
    internal TerminalDialer ToDialer() =>
        new()
        {
            Endpoint = TerminalDialer.EndpointOf(Host, Port),
            Protocol = "raw TCP",
            Route = Route,
            ConnectTimeout = ConnectTimeout,
            KeepAliveInterval = KeepAliveInterval,
            Limits = Limits,
            Time = Time,
            Logger = Logger,
            Progress = Progress,
        };
}
