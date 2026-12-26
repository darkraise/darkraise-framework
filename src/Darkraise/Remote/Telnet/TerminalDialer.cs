using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Runtime.CompilerServices;
using Darkraise.Logging;
using Darkraise.Remote.Connections;

namespace Darkraise.Remote.Telnet;

// What the options of either terminal come to: the values that a connect goes by, and the pump after it. The checks that both
// terminals share stand here, so that both say the same about a bad value: a message starts with the option and its value.
[Experimental("DRREMOTE001")]
internal sealed record TerminalDialer
{
    // The largest number of a size (RFC 1073).
    public const int LargestSize = ushort.MaxValue;

    // The most seconds that Linux takes for a keep-alive.
    private const int LongestKeepAlive = 32_767;

    // How many questions may stay unanswered. The far end is given up one interval after the last of them.
    private const int KeepAliveQuestions = 3;

    // The most a timer takes.
    private static readonly TimeSpan LongestTime = TimeSpan.FromMilliseconds(uint.MaxValue - 1);

    public required RemoteEndpoint Endpoint { get; init; }

    // "Telnet" or "raw TCP", for the log and for messages.
    public required string Protocol { get; init; }

    public required ConnectionRoute Route
    {
        get;
        init
        {
            RequireSet(nameof(Route), value);
            field = value;
        }
    }

    public required TimeSpan ConnectTimeout
    {
        get;
        init
        {
            RequireTime(nameof(ConnectTimeout), value, "Timeout.InfiniteTimeSpan");
            field = value;
        }
    }

    // Zero and Timeout.InfiniteTimeSpan are off.
    public required TimeSpan KeepAliveInterval
    {
        get;
        init
        {
            if (value != TimeSpan.Zero)
            {
                RequireTime(nameof(KeepAliveInterval), value, "TimeSpan.Zero");
            }

            field = value;
        }
    }

    public required RemoteLimits Limits
    {
        get;
        init
        {
            RequireSet(nameof(Limits), value);
            field = value;
        }
    }

    public required TimeProvider Time { get; init; }

    public ISimpleLogger? Logger { get; init; }

    public IProgress<RemoteProgress>? Progress { get; init; }

    // The endpoint of the options Host and Port.
    public static RemoteEndpoint EndpointOf(string host, int port)
    {
        if (port is < 1 or > IPEndPoint.MaxPort)
        {
            throw Invalid(nameof(RemoteEndpoint.Port), port, $"from 1 to {IPEndPoint.MaxPort}");
        }

        try
        {
            return new RemoteEndpoint(host, port);
        }
        catch (ArgumentException e)
        {
            throw Invalid(nameof(RemoteEndpoint.Host), Shown(host), "a host name or an address literal", e);
        }
    }

    // The sizes that a terminal may have. Only Telnet sends one, but both terminals refuse the others.
    public static bool TakesSize(TerminalSize size) =>
        size is { Columns: >= 0 and <= LargestSize, Rows: >= 0 and <= LargestSize, PixelWidth: >= 0, PixelHeight: >= 0 };

    // Every check of an option ends in this one form. `value` is never a secret, and text goes through Shown.
    public static ArgumentException Invalid(string property, object value, string rule, Exception? cause = null) =>
        new(string.Create(CultureInfo.InvariantCulture, $"{property} is {value}; it must be {rule}."), cause);

    public static string Shown(string? text) =>
        text is null ? "null"
        : text.Length == 0 ? "empty"
        : RemoteText.EscapeShort(text);

    // Opens the way to the endpoint. The connect is over when the stream is there, because neither protocol has a handshake to
    // wait for. Whatever this throws, nothing is left open.
    public async Task<Stream> OpenAsync(CancellationToken cancellationToken)
    {
        var request = new ConnectionRequest(Endpoint)
        {
            Limits = Limits,
            Logger = Logger,
            Progress = Progress,
            Time = Time,
        };

        // Until the route has said what it is doing, a timeout can name no more than this phase.
        using var deadline = new RemoteDeadline(ConnectTimeout, RemotePhase.Connecting, Endpoint, Time, cancellationToken);
        Stream stream = await ConnectionRouteOpener.OpenAsync(Route, request, deadline).ConfigureAwait(false);

        // Any other stream runs through a connection that has a keep-alive of its own.
        if (stream is NetworkStream tcp)
        {
            SetOptions(tcp.Socket);
        }

        TerminalLog.Connected(this);
        return stream;
    }

    private static void RequireSet(string property, [NotNull] object? value)
    {
        if (value is null)
        {
            throw Invalid(property, "null", "set");
        }
    }

    private static void RequireTime(string property, TimeSpan value, string none)
    {
        if (value != Timeout.InfiniteTimeSpan && (value <= TimeSpan.Zero || value > LongestTime))
        {
            throw Invalid(property, value, $"above zero and at most {LongestTime}, or {none} for none");
        }
    }

    private void SetOptions(Socket socket)
    {
        // After an interrupt a Telnet server sends IAC DM with one of its two bytes as urgent data. A system that takes that byte
        // out of the stream leaves half a command in it, which would be shown, or would swallow the byte behind it.
        Set(socket, SocketOptionLevel.Socket, SocketOptionName.OutOfBandInline, 1);
        if (KeepAliveInterval == TimeSpan.Zero || KeepAliveInterval == Timeout.InfiniteTimeSpan)
        {
            return;
        }

        int seconds = (int)Math.Min(Math.Ceiling(KeepAliveInterval.TotalSeconds), LongestKeepAlive);
        Set(socket, SocketOptionLevel.Tcp, SocketOptionName.TcpKeepAliveTime, seconds);
        Set(socket, SocketOptionLevel.Tcp, SocketOptionName.TcpKeepAliveInterval, seconds);
        Set(socket, SocketOptionLevel.Tcp, SocketOptionName.TcpKeepAliveRetryCount, KeepAliveQuestions);
        Set(socket, SocketOptionLevel.Socket, SocketOptionName.KeepAlive, 1);
    }

    // A session can do without any of the options, so none that the system refuses fails the connect. The name of an option is
    // the text of the argument, because several members of the enum have the same number and ToString may give another one's.
    private void Set(
        Socket socket,
        SocketOptionLevel level,
        SocketOptionName option,
        int value,
        [CallerArgumentExpression(nameof(option))] string name = ""
    )
    {
        try
        {
            socket.SetSocketOption(level, option, value);
        }
        catch (Exception e)
        {
            TerminalLog.OptionRefused(this, name, e);
        }
    }
}
