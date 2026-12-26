using System.Collections.ObjectModel;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using Darkraise.Logging;
using Darkraise.Remote.Connections;

namespace Darkraise.Remote.Telnet;

/// <summary>Where <see cref="TelnetTerminal.ConnectAsync"/> connects to, and how the session behaves.</summary>
/// <remarks>
/// A connect copies the options and checks the copy before it does anything else. So one object serves any number of connects,
/// also at the same time, and changing it changes nothing about those that have begun. The properties themselves check nothing.
/// </remarks>
[Experimental("DRREMOTE001")]
public sealed class TelnetTerminalOptions
{
    // RFC 1091 section 6.
    private const int LongestTerminalType = 40;

    /// <summary>Creates options with the one value that has no default.</summary>
    /// <param name="host">The host, as <see cref="Host"/> has it.</param>
    /// <exception cref="ArgumentNullException"><paramref name="host"/> is null.</exception>
    public TelnetTerminalOptions(string host)
    {
        ArgumentNullException.ThrowIfNull(host);
        Host = host;
    }

    /// <summary>The host to connect to: a name or an address literal, by the rules of <see cref="RemoteEndpoint"/>.</summary>
    public string Host { get; set; }

    /// <summary>The port, from 1 to 65535. The default is 23.</summary>
    public int Port { get; set; } = 23;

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
    /// The questions are TCP's own, which the session does not see. An end that is gone shows after four intervals, as long as
    /// nothing that was sent to it still waits to be acknowledged. Once a key was typed into the dead connection, the system's
    /// own limit for sending it again counts instead: Linux asks no question then and gives up after about 15 minutes.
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
    /// The kind of terminal the application shows, told to a server that asks, which usually puts it into the variable
    /// <c>TERM</c>. The default is <c>xterm-256color</c>. It has 1 to 40 characters from <c>!</c> to <c>~</c>, and is sent in
    /// upper case, as Telnet clients do.
    /// </summary>
    public string TerminalType { get; set; } = "xterm-256color";

    /// <summary>
    /// The size of the terminal at the start of the session; <see cref="TelnetTerminal.ResizeAsync"/> changes it. The default is
    /// 80 columns and 24 rows. Both are from 0 to 65,535, where 0 says that the number is not known. The pixels are not sent, and
    /// are not negative.
    /// </summary>
    public TerminalSize Size { get; set; } = new(80, 24);

    /// <summary>
    /// The variables that a server may ask for (RFC 1572), by their names, of which none is empty. The default is empty.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Any server that asks gets them all, and so does whoever listens on the way: a password has no place here. No other
    /// variable of this machine is ever sent.
    /// </para>
    /// <para>
    /// They are better few and short. A server may ask again and again without reading, and every answer that waits for it holds
    /// a copy of them: as many as <see cref="RemoteLimits.MaxPendingReplies"/> allows, and those to one more read of 16 KiB.
    /// </para>
    /// </remarks>
    public IReadOnlyDictionary<string, string> Environment { get; set; } = ReadOnlyDictionary<string, string>.Empty;

    /// <summary>
    /// Whether this side begins and offers what it can do as soon as it is connected. The default is true, because logins fail
    /// where each side waits for the other. False sends nothing until the server asks, for a service that does not speak Telnet
    /// and would take the offers for input.
    /// </summary>
    /// <remarks>
    /// A service that says its text and closes without reading the offers, as many a small one does, resets the connection by
    /// that. The session then ends as after a lost connection, behind the text or even without it.
    /// </remarks>
    public bool OfferOptions { get; set; } = true;

    /// <summary>
    /// Whether to ask the server for <c>BINARY</c> in both directions (RFC 856), in which every byte goes through as it is, line
    /// ends included. The default is false. It needs <see cref="OfferOptions"/>.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The server may refuse, in one direction or in both: <see cref="TelnetMode.BinaryToServer"/> and
    /// <see cref="TelnetMode.BinaryToClient"/> say what holds. Many Unix servers stop converting the line ends of the programs'
    /// output with it, so a terminal that shows such a session gets a line feed without a return.
    /// </para>
    /// <para>
    /// A server that agrees reads as binary whatever follows the offer, but this side learns of it only one round trip later, and
    /// until then sends a return as text, which such a server takes for two line ends. A program that writes a line on its own
    /// therefore waits until <see cref="TelnetMode.BinaryToServer"/> is true, and for a limited time, because a server that
    /// refuses changes no mode.
    /// </para>
    /// </remarks>
    public bool RequestBinary { get; set; }

    /// <summary>
    /// What goes out behind a return that no line feed follows in the same write: a line feed when true, the default, as RFC 1123
    /// wants it, and a zero byte when false, for a console server that hands the line feed on to a serial line. It means nothing
    /// while <see cref="TelnetMode.BinaryToServer"/> is true.
    /// </summary>
    public bool LineFeedAfterReturn { get; set; } = true;

    /// <summary>
    /// Told of each new <see cref="TelnetTerminal.Mode"/>, or null, the default, for nobody.
    /// </summary>
    /// <remarks>
    /// It is called on the loop that receives the output, so it must return at once, and an application with a user interface
    /// moves to its own thread. A call comes when the output that arrived with the new mode can be read, one for all the changes
    /// that arrived together. The first may come before <see cref="TelnetTerminal.ConnectAsync"/> has returned, and none comes
    /// after <see cref="TelnetTerminal.DisposeAsync"/> has. What the callback throws is logged as a warning, and the session goes
    /// on.
    /// </remarks>
    public Action<TelnetMode>? ModeChanged { get; set; }

    /// <summary>
    /// The caps on what the server may ask of this side. The default is <see cref="RemoteLimits.Default"/>. A session is held to
    /// <see cref="RemoteLimits.MaxSubnegotiationLength"/> and <see cref="RemoteLimits.MaxPendingReplies"/>, a proxy on the way to
    /// <see cref="RemoteLimits.MaxProxyResponseLength"/>.
    /// </summary>
    public RemoteLimits Limits { get; set; } = RemoteLimits.Default;

    /// <summary>
    /// The logger the session writes to, or null, the default, for none. No line holds anything that was typed or shown, nor a
    /// variable of <see cref="Environment"/>. It is called from the threads that serve the session, so it must not block.
    /// </summary>
    public ISimpleLogger? Logger { get; set; }

    /// <summary>
    /// Told of each phase as the connect enters it, or null, the default, for nobody. It is told nothing any more once
    /// <see cref="TelnetTerminal.ConnectAsync"/> has returned or thrown. It is called from the threads that serve the connect, so
    /// it must not block.
    /// </summary>
    public IProgress<RemoteProgress>? Progress { get; set; }

    // The clock of every limit of the session. A test moves its own.
    internal TimeProvider Time { get; set; } = TimeProvider.System;

    // What a connect goes by. The variables are the only part of the options that somebody could change behind it.
    internal TelnetTerminalOptions Copy()
    {
        var copy = (TelnetTerminalOptions)MemberwiseClone();
        if (copy.Environment is not null)
        {
            copy.Environment = new Dictionary<string, string>(copy.Environment, StringComparer.Ordinal);
        }

        return copy;
    }

    // These two check what the properties let pass, null included. A message starts with the property and its value, and none
    // shows the value of a variable. What both terminals have in common the dialer checks, so that both say the same.
    internal TerminalDialer ToDialer() =>
        new()
        {
            Endpoint = TerminalDialer.EndpointOf(Host, Port),
            Protocol = "Telnet",
            Route = Route,
            ConnectTimeout = ConnectTimeout,
            KeepAliveInterval = KeepAliveInterval,
            Limits = Limits,
            Time = Time,
            Logger = Logger,
            Progress = Progress,
        };

    internal TelnetSettings ToSettings(TerminalDialer dialer)
    {
        if (
            string.IsNullOrEmpty(TerminalType)
            || TerminalType.Length > LongestTerminalType
            || TerminalType.AsSpan().ContainsAnyExceptInRange('!', '~')
        )
        {
            string type = TerminalDialer.Shown(TerminalType);
            throw TerminalDialer.Invalid(nameof(TerminalType), type, $"1 to {LongestTerminalType} characters from ! to ~");
        }

        if (!TerminalDialer.TakesSize(Size))
        {
            string size = string.Create(
                CultureInfo.InvariantCulture,
                $"{Size.Columns} x {Size.Rows}, {Size.PixelWidth} x {Size.PixelHeight} pixels"
            );
            string rule = $"from 0 to {TerminalDialer.LargestSize} in columns and rows, and not negative in pixels";
            throw TerminalDialer.Invalid(nameof(Size), size, rule);
        }

        RequireVariables();
        if (RequestBinary && !OfferOptions)
        {
            throw TerminalDialer.Invalid(nameof(RequestBinary), RequestBinary, $"false while {nameof(OfferOptions)} is false");
        }

        return new TelnetSettings
        {
            Endpoint = dialer.Endpoint,
            TerminalType = TerminalType,
            Size = Size,
            Environment = Environment,
            OfferOptions = OfferOptions,
            RequestBinary = RequestBinary,
            LineFeedAfterReturn = LineFeedAfterReturn,
            MaxSubnegotiationLength = dialer.Limits.MaxSubnegotiationLength,
        };
    }

    private void RequireVariables()
    {
        if (Environment is null)
        {
            throw TerminalDialer.Invalid(nameof(Environment), "null", "set");
        }

        foreach ((string name, string value) in Environment)
        {
            if (string.IsNullOrEmpty(name))
            {
                throw new ArgumentException($"{nameof(Environment)} holds an empty name, which no variable has.");
            }

            if (value is null)
            {
                throw TerminalDialer.Invalid($"{nameof(Environment)}[{RemoteText.EscapeShort(name)}]", "null", "set");
            }
        }
    }
}
