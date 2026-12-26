using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Net;
using Darkraise.Logging;
using Darkraise.Remote.Connections;
using Darkraise.Remote.Ssh.Authentication;
using Darkraise.Remote.Ssh.Keys;
using Darkraise.Remote.Ssh.Transport;

namespace Darkraise.Remote.Ssh;

/// <summary>
/// Where <see cref="SshConnection.ConnectAsync(SshConnectionOptions, CancellationToken)"/> connects to, as whom, and how.
/// </summary>
/// <remarks>
/// <para>
/// A connect copies the options and checks the copy before it does anything else. So one object serves any number of connects,
/// also at the same time, and changing it changes nothing about those that have begun. The options of the jump hosts on the way
/// are copied with it, as <see cref="SshJumpRoute"/> says. The properties themselves check nothing.
/// </para>
/// <para>
/// A time limit is above zero and at most 4,294,967,294 milliseconds (about 49 days), or
/// <see cref="Timeout.InfiniteTimeSpan"/> for none. The time that a callback of the application takes counts against none of
/// them. The server has a limit of its own, two minutes for the whole login with OpenSSH, and closes the connection then.
/// </para>
/// <para>
/// What the application puts into the options stays its own. The connect reads the keys, the secrets and the methods in it only
/// while it runs: once <see cref="SshConnection.ConnectAsync(SshConnectionOptions, CancellationToken)"/>
/// has returned or thrown they may be disposed. An <see cref="SshReconnectingConnection"/> uses them at every attempt: there
/// they may be disposed only once its <see cref="SshReconnectingConnection.Closed"/> has ended.
/// </para>
/// </remarks>
[Experimental("DRREMOTE001")]
public sealed class SshConnectionOptions
{
    private const long SmallestRekeyBytes = 1024 * 1024;

    // 2^32 blocks of 16 bytes, the most that AES may encrypt under one key (RFC 4344 section 3.2).
    private const long LargestRekeyBytes = 64L * 1024 * 1024 * 1024;

    // What a packet holds at most besides the data of a channel, with room to spare.
    private const int PacketRoom = 1_024;

    // The most a timer takes.
    private static readonly TimeSpan LongestTime = TimeSpan.FromMilliseconds(uint.MaxValue - 1);

    /// <summary>Creates options with the three values that have no default.</summary>
    /// <param name="host">The host, as <see cref="Host"/> has it.</param>
    /// <param name="userName">The user, as <see cref="UserName"/> has it.</param>
    /// <param name="hostKeyVerifier">What decides about the key of the host, as <see cref="HostKeyVerifier"/> has it.</param>
    /// <exception cref="ArgumentNullException">
    /// <paramref name="host"/>, <paramref name="userName"/> or <paramref name="hostKeyVerifier"/> is null.
    /// </exception>
    public SshConnectionOptions(string host, string userName, IHostKeyVerifier hostKeyVerifier)
    {
        ArgumentNullException.ThrowIfNull(host);
        ArgumentNullException.ThrowIfNull(userName);
        ArgumentNullException.ThrowIfNull(hostKeyVerifier);
        Host = host;
        UserName = userName;
        HostKeyVerifier = hostKeyVerifier;
    }

    /// <summary>
    /// The host to connect to: a name or an address literal, by the rules of <see cref="RemoteEndpoint"/>. Its key is looked up
    /// under this name.
    /// </summary>
    public string Host { get; set; }

    /// <summary>The port, from 1 to 65535. The default is 22.</summary>
    public int Port { get; set; } = 22;

    /// <summary>The name of the account on the host. It is not empty and does not hold the character U+0000.</summary>
    public string UserName { get; set; }

    /// <summary>
    /// Decides whether the key the host shows is the host's. It has no default, because there is no safe one, and a connect
    /// with options in which it was set to null is an <see cref="ArgumentException"/>. The module's own is
    /// <see cref="KnownHosts.KnownHostsVerifier"/>, of which an application makes one for all its connections.
    /// </summary>
    public IHostKeyVerifier HostKeyVerifier { get; set; }

    /// <summary>
    /// The ways to log in, in the order in which they are tried. Each is tried when the server accepts it. The default is an
    /// empty list, with which only a server that asks for nothing lets the user in; the
    /// <see cref="SshAuthenticationException"/> of any other names the methods it accepts.
    /// </summary>
    public IReadOnlyList<SshAuthenticationMethod> Authentication { get; set; } = [];

    /// <summary>
    /// The algorithms the connection may use. The default is <see cref="SshAlgorithms.Modern"/>.
    /// <see cref="SshAlgorithms.Legacy"/> is for an old server that ended a connect in an <see cref="SshAlgorithmException"/>,
    /// and only this property chooses it: the module has no switch for all connections, and never connects again with other
    /// algorithms by itself.
    /// </summary>
    public SshAlgorithms Algorithms { get; set; } = SshAlgorithms.Modern;

    /// <summary>
    /// The way to the host. The default is <see cref="ConnectionRoute.Direct"/>, a TCP connection to the host itself;
    /// <see cref="Socks5Route"/> and <see cref="HttpConnectRoute"/> go through a proxy, and <see cref="SshJumpRoute"/> through
    /// another SSH server.
    /// </summary>
    public ConnectionRoute Route { get; set; } = ConnectionRoute.Direct;

    /// <summary>
    /// The caps on what the server may ask of this side. The default is <see cref="RemoteLimits.Default"/>. The members about
    /// channels have to fit together, as <see cref="RemoteLimits"/> says.
    /// </summary>
    public RemoteLimits Limits { get; set; } = RemoteLimits.Default;

    /// <summary>
    /// How long it may take to reach the host, agree on keys and check the host's key. The default is 30 seconds.
    /// </summary>
    public TimeSpan ConnectTimeout { get; set; } = TimeSpan.FromSeconds(30);

    /// <summary>
    /// How long the server may take for each of its answers during the login. The default is 120 seconds, because a server may
    /// hold an answer until the user has approved the login on another device.
    /// </summary>
    public TimeSpan AuthenticationTimeout { get; set; } = TimeSpan.FromSeconds(120);

    /// <summary>
    /// How long the two sides may take to replace the keys of the open connection, which ends when they do not. The default is 60
    /// seconds.
    /// </summary>
    public TimeSpan RekeyTimeout { get; set; } = TimeSpan.FromSeconds(60);

    /// <summary>
    /// The age at which the keys of the open connection are replaced. The default is one hour. A few old servers ignore the
    /// request, which ends the connection after <see cref="RekeyTimeout"/>: they need <see cref="Timeout.InfiniteTimeSpan"/>
    /// here.
    /// </summary>
    public TimeSpan RekeyAfter { get; set; } = TimeSpan.FromHours(1);

    /// <summary>
    /// How many bytes one direction sends under the same keys before they are replaced, from 1 MiB to 64 GiB. The default is
    /// 1 GiB.
    /// </summary>
    public long RekeyAfterBytes { get; set; } = 1024 * 1024 * 1024;

    /// <summary>
    /// How long the open connection may be silent before the server is asked whether it is still there. The default is 30
    /// seconds; <see cref="TimeSpan.Zero"/> turns the questions off. Without them a call that waits for a host that is gone ends
    /// only when its token is cancelled.
    /// </summary>
    public TimeSpan KeepAliveInterval { get; set; } = TimeSpan.FromSeconds(30);

    /// <summary>
    /// How many of these questions in a row may stay unanswered. The last of them ends the connection with a
    /// <see cref="RemoteTimeoutException"/>. The default is 3, and the least is 1. With the defaults a host that is gone is
    /// noticed after two minutes: one interval of silence and one for each question.
    /// </summary>
    public int KeepAliveMaxUnanswered { get; set; } = 3;

    /// <summary>
    /// The logger the connection writes to, or null, the default, for none. No line holds a secret or the content of a session.
    /// It is called from the threads that serve the connection, so it must not block.
    /// </summary>
    public ISimpleLogger? Logger { get; set; }

    /// <summary>
    /// Told of each phase as the connect enters it, or null, the default, for nobody. It is told nothing any more once
    /// <see cref="SshConnection.ConnectAsync(SshConnectionOptions, CancellationToken)"/> has returned or thrown. It is
    /// called from the threads that serve the connection, so it must not block.
    /// </summary>
    public IProgress<RemoteProgress>? Progress { get; set; }

    /// <summary>
    /// Given each text that the server sends to be shown before the login, or null, the default, when nobody shows it.
    /// </summary>
    /// <remarks>
    /// <para>
    /// This is untrusted text as it came. <c>RemoteText.Escape(text, int.MaxValue, keepLineBreaks: true)</c> makes it fit to be
    /// shown in a terminal, line breaks and all. By default <see cref="RemoteText.Escape(string, int, bool)"/> keeps 256
    /// characters, which is less than most banners have; <see cref="RemoteLimits.MaxBannerLength"/> bounds them already.
    /// </para>
    /// <para>
    /// The callback runs on the flow of the connect, before the question that follows the text and on whatever thread that is,
    /// so an application with a user interface moves to its own thread. It returns at once. What it throws ends the connect and
    /// comes out of it unchanged.
    /// </para>
    /// </remarks>
    public Action<string>? Banner { get; set; }

    // The clock of every limit of the connection. A test moves its own.
    internal TimeProvider Time { get; set; } = TimeProvider.System;

    // What a connect goes by, and every attempt of a connection that comes back: nothing that somebody changes behind it is in
    // it, so the options of the jump hosts are copied too. A way that leads back to itself does so in the copy, where Validate
    // refuses it.
    internal SshConnectionOptions Copy()
    {
        SshConnectionOptions copy = CopyOwn();
        var copies = new Dictionary<SshConnectionOptions, SshConnectionOptions> { [this] = copy };
        SshConnectionOptions last = copy;
        while (JumpHostOn(last.Route) is { } options)
        {
            bool isBack = copies.TryGetValue(options, out SshConnectionOptions? jumpHost);
            jumpHost ??= options.CopyOwn();
            last.Route = WithJumpHost(last.Route, jumpHost);
            if (isBack)
            {
                break;
            }

            copies.Add(options, jumpHost);
            last = jumpHost;
        }

        return copy;
    }

    private SshConnectionOptions CopyOwn()
    {
        var copy = (SshConnectionOptions)MemberwiseClone();
        if (copy.Authentication is not null)
        {
            copy.Authentication = [.. copy.Authentication];
        }

        return copy;
    }

    // Checks what the properties let pass, null included, those of the jump hosts on the way too, and makes the endpoint of the
    // host and the port. A message starts with the property and its value. No value it shows can hold a secret.
    internal RemoteEndpoint Validate()
    {
        RemoteEndpoint endpoint = ValidateOwn();
        ValidateJumpHosts();
        return endpoint;
    }

    private RemoteEndpoint ValidateOwn()
    {
        RequireSet(nameof(HostKeyVerifier), HostKeyVerifier);
        if (Port is < 1 or > IPEndPoint.MaxPort)
        {
            throw Invalid(nameof(Port), Port, $"from 1 to {IPEndPoint.MaxPort}");
        }

        RemoteEndpoint endpoint;
        try
        {
            endpoint = new RemoteEndpoint(Host, Port);
        }
        catch (ArgumentException e)
        {
            throw Invalid(nameof(Host), Shown(Host), "a host name or an address literal", e);
        }

        // OpenSSH reads "root" with a U+0000 behind it as "root", which would get past an application that refuses that name.
        if (string.IsNullOrEmpty(UserName) || UserName.Contains('\0'))
        {
            throw Invalid(nameof(UserName), Shown(UserName), "the name of an account");
        }

        RequireSet(nameof(Authentication), Authentication);
        for (int i = 0; i < Authentication.Count; i++)
        {
            RequireSet(string.Create(CultureInfo.InvariantCulture, $"{nameof(Authentication)}[{i}]"), Authentication[i]);
        }

        RequireSet(nameof(Algorithms), Algorithms);
        RequireHostAlgorithm(Algorithms);
        RequireSet(nameof(Route), Route);
        RequireSet(nameof(Limits), Limits);
        RequireLimit(nameof(ConnectTimeout), ConnectTimeout);
        RequireLimit(nameof(AuthenticationTimeout), AuthenticationTimeout);
        RequireLimit(nameof(RekeyTimeout), RekeyTimeout);
        RequireLimit(nameof(RekeyAfter), RekeyAfter);
        if (KeepAliveInterval != TimeSpan.Zero)
        {
            RequireLimit(nameof(KeepAliveInterval), KeepAliveInterval, none: "TimeSpan.Zero");
        }

        if (KeepAliveMaxUnanswered < 1)
        {
            throw Invalid(nameof(KeepAliveMaxUnanswered), KeepAliveMaxUnanswered, "at least 1");
        }

        if (RekeyAfterBytes is < SmallestRekeyBytes or > LargestRekeyBytes)
        {
            throw Invalid(nameof(RekeyAfterBytes), RekeyAfterBytes, $"from {SmallestRekeyBytes} to {LargestRekeyBytes}");
        }

        RequireChannelsToFit(Limits);
        return endpoint;
    }

    // The options of the last jump host on a way, over the proxies behind it, for as long as the way is of the module's own
    // making. Null when there is none, when the connection to it is there already, and behind a route of the application's.
    private static SshConnectionOptions? JumpHostOn(ConnectionRoute route)
    {
        while (true)
        {
            switch (route)
            {
                case Socks5Route proxy:
                    route = proxy.Via;
                    break;
                case HttpConnectRoute proxy:
                    route = proxy.Via;
                    break;
                default:
                    return (route as SshJumpRoute)?.JumpHost;
            }
        }
    }

    // The same way with other options for the jump host that JumpHostOn finds on it.
    private static ConnectionRoute WithJumpHost(ConnectionRoute route, SshConnectionOptions jumpHost) =>
        route switch
        {
            Socks5Route proxy => proxy.With(WithJumpHost(proxy.Via, jumpHost)),
            HttpConnectRoute proxy => proxy.With(WithJumpHost(proxy.Via, jumpHost)),
            _ => new SshJumpRoute(jumpHost),
        };

    // Follows the way to the host backwards. Options can be changed after a route was made of them, so a way can lead back to
    // itself: that one is too long for any limit.
    private void ValidateJumpHosts()
    {
        ConnectionRoute route = Route;
        int count = 0;
        while (JumpHostOn(route) is { } jumpHost)
        {
            if (++count > Limits.MaxJumpHosts)
            {
                throw Invalid(
                    nameof(Route),
                    string.Create(
                        CultureInfo.InvariantCulture,
                        $"a way through more than {Limits.MaxJumpHosts} jump hosts, or in a circle"
                    ),
                    $"one through at most {nameof(Limits)}.{nameof(RemoteLimits.MaxJumpHosts)} of them"
                );
            }

            ValidateJumpHost(jumpHost);
            route = jumpHost.Route;
        }
    }

    // The exception says which host's options are meant.
    private static void ValidateJumpHost(SshConnectionOptions options)
    {
        try
        {
            options.ValidateOwn();
        }
        catch (ArgumentException e)
        {
            throw new ArgumentException(MessageFor(options, e), e);
        }

        static string MessageFor(SshConnectionOptions options, Exception e) =>
            $"{nameof(Route)} leads through the jump host {Shown(options.Host)}, whose {e.Message}";
    }

    // A window opens at its first size and holds at least one packet, a packet holds the data of a channel with room to spare,
    // and the sum has a packet's worth for every channel, so that a channel is never refused for want of window.
    private static void RequireChannelsToFit(RemoteLimits limits)
    {
        const string PacketLength = $"{nameof(Limits)}.{nameof(RemoteLimits.MaxChannelPacketLength)}";
        if (limits.MaxChannelPacketLength > limits.InitialChannelWindow)
        {
            throw Invalid(
                PacketLength,
                limits.MaxChannelPacketLength,
                $"at most {nameof(RemoteLimits.InitialChannelWindow)}, which is {limits.InitialChannelWindow}"
            );
        }

        int most = limits.MaxPacketLength - PacketRoom;
        if (limits.MaxChannelPacketLength > most)
        {
            throw Invalid(
                PacketLength,
                limits.MaxChannelPacketLength,
                $"at most {nameof(RemoteLimits.MaxPacketLength)} less {PacketRoom}, which is {most}"
            );
        }

        if (limits.InitialChannelWindow > limits.MaxChannelWindow)
        {
            throw Invalid(
                $"{nameof(Limits)}.{nameof(RemoteLimits.InitialChannelWindow)}",
                limits.InitialChannelWindow,
                $"at most {nameof(RemoteLimits.MaxChannelWindow)}, which is {limits.MaxChannelWindow}"
            );
        }

        long least = (long)limits.MaxChannels * limits.MaxChannelPacketLength;
        if (limits.MaxTotalWindow < least)
        {
            throw Invalid(
                $"{nameof(Limits)}.{nameof(RemoteLimits.MaxTotalWindow)}",
                limits.MaxTotalWindow,
                $"at least {nameof(RemoteLimits.MaxChannels)} times {nameof(RemoteLimits.MaxChannelPacketLength)},"
                    + $" which is {least}"
            );
        }
    }

    // The two lists are set one after the other, so neither can know that the other is empty too.
    private static void RequireHostAlgorithm(SshAlgorithms algorithms)
    {
        if (algorithms.HostKeys.Count == 0 && algorithms.HostCertificatesInEffect.Count == 0)
        {
            throw Invalid(
                nameof(Algorithms),
                "a policy without an algorithm for the host's key",
                $"one that names at least one, in {nameof(SshAlgorithms.HostKeys)} or {nameof(SshAlgorithms.HostCertificates)}"
            );
        }
    }

    private static void RequireLimit(string property, TimeSpan value, string none = "Timeout.InfiniteTimeSpan")
    {
        if (value != Timeout.InfiniteTimeSpan && (value <= TimeSpan.Zero || value > LongestTime))
        {
            throw Invalid(property, value, $"above zero and at most {LongestTime}, or {none} for none");
        }
    }

    private static void RequireSet(string property, [NotNull] object? value)
    {
        if (value is null)
        {
            throw Invalid(property, "null", "set");
        }
    }

    private static string Shown(string? text) =>
        text is null ? "null"
        : text.Length == 0 ? "empty"
        : RemoteText.Escape(text);

    private static ArgumentException Invalid(string property, object value, string rule, Exception? cause = null) =>
        new(string.Create(CultureInfo.InvariantCulture, $"{property} is {value}; it must be {rule}."), cause);
}
