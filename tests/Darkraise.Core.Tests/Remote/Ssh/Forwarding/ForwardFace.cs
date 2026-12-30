using System.Net;
using System.Net.Sockets;
using System.Threading.Channels;
using Darkraise.Logging;
using Darkraise.Remote;
using Darkraise.Remote.Ssh.Forwarding;
using Darkraise.Remote.Ssh.Transport;
using Darkraise.Tests.Remote.Ssh.Channels;

namespace Darkraise.Tests.Remote.Ssh.Forwarding;

// The forwards of a connection whose server the test plays, message by message, on a clock that the test moves. The programs and
// the targets are real sockets on this machine.
internal sealed class ForwardFace : IAsyncDisposable
{
    public const int Limit = ChannelServer.Limit;

    // What the client gives each channel that it opens or takes, as RemoteLimits has it by default.
    public const string Window = "2097152 32768";

    private readonly RemoteLimits? _limits;
    private bool _isDetached;

    public ForwardFace(RemoteLimits? limits = null, Func<int, TimeSpan>? retryDelay = null)
    {
        _limits = limits;
        Server = new ChannelServer(limits, Clock, Log);
        Forwards = new ForwardSet(Log, Clock, retryDelay);
        Forwards.Attach(Server.Client);
    }

    public ManualClock Clock { get; } = new();

    public SessionLog Log { get; } = new();

    // That of the current connection.
    public ChannelServer Server { get; private set; }

    public ForwardSet Forwards { get; }

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    // The fields of a message as ChannelServer.Describe shows those it does not know: a text as a string of the protocol, a number
    // as a uint32.
    public static string Fields(params object[] fields) => "+" + Convert.ToHexString(ChannelServer.Message(0, fields).AsSpan(1));

    // What a program that connected to a forward on this machine makes the client open.
    public static string OpenOf(Socket program, string host, int port, uint id = 0)
    {
        var from = (IPEndPoint)program.LocalEndPoint!;
        return $"OPEN direct-tcpip {id} {Window} {Fields(host, port, from.Address.ToString(), from.Port)}";
    }

    public static Task<Socket> DialAsync(SshForward forward) =>
        DialAsync(new IPEndPoint(IPAddress.Loopback, forward.BoundTo!.Port));

    public static async Task<Socket> DialAsync(EndPoint address)
    {
        bool isUnix = address is UnixDomainSocketEndPoint;
        var program = new Socket(address.AddressFamily, SocketType.Stream, isUnix ? ProtocolType.Unspecified : ProtocolType.Tcp);
        try
        {
            await program.ConnectAsync(address, Token);
            return program;
        }
        catch
        {
            program.Dispose();
            throw;
        }
    }

    // A listener of the test, on a port of 127.0.0.1 that nobody else has.
    public static Socket Listen() => Listen(new IPEndPoint(IPAddress.Loopback, 0));

    public static Socket Listen(EndPoint address)
    {
        bool isUnix = address is UnixDomainSocketEndPoint;
        var listener = new Socket(address.AddressFamily, SocketType.Stream, isUnix ? ProtocolType.Unspecified : ProtocolType.Tcp);
        try
        {
            listener.Bind(address);
            listener.Listen(8);
            return listener;
        }
        catch
        {
            listener.Dispose();
            throw;
        }
    }

    // A free port below those that a system gives to whoever asks for any. So nobody else gets it while a test leaves it free.
    public static int ChoosePort()
    {
        for (int i = 0; i < 100; i++)
        {
            int port = Random.Shared.Next(20_000, 32_000);
            try
            {
                using Socket free = Listen(new IPEndPoint(IPAddress.Loopback, port));
                return port;
            }
            catch (SocketException)
            {
                // Somebody has it, or the system keeps it for itself.
            }
        }

        throw new InvalidOperationException("None of a hundred ports was free.");
    }

    public static int PortOf(Socket socket) => ((IPEndPoint)socket.LocalEndPoint!).Port;

    // The address of a listener of the test, as the target of a forward on the server.
    public static SshForwardAddress TargetOf(Socket listener) => SshForwardAddress.Tcp("127.0.0.1", PortOf(listener));

    public static Task SayAsync(Socket socket, byte[] data) => socket.SendAsync(data, SocketFlags.None, Token).AsTask();

    public static async Task<byte[]> ReadAsync(Socket socket, int length)
    {
        byte[] data = new byte[length];
        int read = 0;
        while (read < length)
        {
            int count = await ReceiveAsync(socket, data.AsMemory(read));
            Assert.True(count > 0, $"The connection has ended after {read} of {length} bytes.");
            read += count;
        }

        return data;
    }

    // Everything up to the end, which has to be one in order.
    public static async Task<byte[]> ReadToEndAsync(Socket socket)
    {
        var data = new MemoryStream();
        byte[] buffer = new byte[4096];
        int count;
        while ((count = await ReceiveAsync(socket, buffer)) > 0)
        {
            data.Write(buffer, 0, count);
        }

        return data.ToArray();
    }

    // A receive that waits on a Unix socket of Windows misses the end of the other side now and then, with plain sockets as well as
    // here. The end is there all the same for whoever looks again.
    private static async Task<int> ReceiveAsync(Socket socket, Memory<byte> buffer)
    {
        if (socket.AddressFamily != AddressFamily.Unix || !OperatingSystem.IsWindows())
        {
            return await socket.ReceiveAsync(buffer, SocketFlags.None, Token);
        }

        await UntilAsync(() => socket.Poll(0, SelectMode.SelectRead));
        return socket.Receive(buffer.Span);
    }

    // The connection was cut: its end is an error and not the end of the data.
    public static async Task ExpectResetAsync(Socket socket)
    {
        SocketException error = await Assert.ThrowsAsync<SocketException>(() => ReadToEndAsync(socket));
        Assert.Equal(SocketError.ConnectionReset, error.SocketErrorCode);
    }

    // For what follows on another thread shortly after something that the test sees.
    public static async Task UntilAsync(Func<bool> condition)
    {
        while (!condition())
        {
            await Task.Delay(1, Token);
        }
    }

    // A forward that listens. For one on the server, answer its request instead.
    public async Task<SshForward> StartAsync(SshForwardRequest request)
    {
        SshForward forward = Forwards.Add(request);
        await forward.StartAsync(Token);
        return forward;
    }

    // The same with its events, of which those of the start are gone.
    public async Task<(SshForward Forward, ForwardEvents Events)> WatchAsync(SshForwardRequest request)
    {
        SshForward forward = Forwards.Add(request);
        var events = new ForwardEvents(forward);
        await forward.StartAsync(Token);
        await events.ExpectAsync("Starting", $"Listening {forward.BoundTo}");
        return (forward, events);
    }

    // One on the server, which says yes. With port 0 it takes `port`.
    public async Task<SshForward> StartRemoteAsync(SshForwardRequest request, int? port = null)
    {
        SshForward forward = Forwards.Add(request);
        await StartRemoteAsync(forward, port);
        return forward;
    }

    public async Task StartRemoteAsync(SshForward forward, int? port = null)
    {
        Task starting = forward.StartAsync(Token);
        Assert.Equal(SshMessage.GlobalRequest, (await Server.ReceiveAsync())[0]);
        Grant(port);
        await starting;
    }

    public void Grant(int? port = null)
    {
        if (port is { } chosen)
        {
            Server.Send(SshMessage.RequestSuccess, chosen);
        }
        else
        {
            Server.Send(SshMessage.RequestSuccess);
        }
    }

    // The client opens a channel, which has to be this one, and the server confirms it. Returns the client's number for it.
    public async Task<uint> ConfirmAsync(string open)
    {
        byte[] payload = await Server.ReceiveAsync();
        Assert.Equal(open, ChannelServer.Describe(payload));
        return Server.Confirm(payload);
    }

    // The lines of this level, up to now.
    public string[] LinesOf(LogLevel level) =>
        [.. Log.Lines.Where(line => line.Level == level).Select(static line => line.Message)];

    // The connection is lost, and nothing else is there yet.
    public RemoteConnectionException Lose()
    {
        var cause = new RemoteConnectionException("The link was cut.", isTransient: true, Server.Link.Endpoint);
        _isDetached = true;
        Server.Link.Abort(cause);
        Forwards.Detach(cause);
        return cause;
    }

    // The next connection is there.
    public async Task ComeBackAsync()
    {
        await Server.DisposeAsync();

        // What asked the server for something has heard by now that no answer comes. A forward that is ending may set its timer for
        // that only later, so the end itself is waited for.
        await UntilAsync(() => Forwards.Snapshot().All(static forward => forward.RunsForTests.Count == 0) && Clock.Armed == 0);
        Server = new ChannelServer(_limits, Clock, Log);
        _isDetached = false;
        Forwards.Attach(Server.Client);
    }

    // As a connection ends. After the link has closed nobody waits for an answer of the server any more.
    public async ValueTask DisposeAsync()
    {
        await Server.DisposeAsync();
        var cause = new RemoteConnectionException("The test is over.", isTransient: false);
        if (!_isDetached)
        {
            Forwards.Detach(cause);
        }

        Forwards.End(cause);
        foreach (SshForward forward in Forwards.Snapshot())
        {
            await forward.DisposeAsync();
        }
    }
}

// What a forward tells its handlers, in one line each: the states with where it listens, and the connections that failed.
internal sealed class ForwardEvents
{
    private readonly Channel<(string Line, EventArgs Told)> _events = Channel.CreateUnbounded<(string Line, EventArgs Told)>();

    public ForwardEvents(SshForward forward)
    {
        forward.StateChanged += (_, change) =>
        {
            // A failed state always has its reason, and no other one has any.
            bool isWrong = change.State == SshForwardState.Failed == change.Failure is null;
            string line = change.BoundTo is null ? $"{change.State}" : $"{change.State} {change.BoundTo}";
            _events.Writer.TryWrite((isWrong ? $"{line} with the failure {change.Failure?.Message ?? "none"}" : line, change));
        };
        forward.ConnectionFailed += (_, failed) =>
            _events.Writer.TryWrite(($"a connection failed: {failed.Failure.GetType().Name}", failed));
    }

    // Whether everything that has come was looked at.
    public bool IsEmpty => _events.Reader.Count == 0;

    public async Task<string> NextAsync() => (await _events.Reader.ReadAsync(TestContext.Current.CancellationToken)).Line;

    public async Task ExpectAsync(params string[] lines)
    {
        foreach (string line in lines)
        {
            Assert.Equal(line, await NextAsync());
        }
    }

    // The next one, which has to be a connection that failed.
    public async Task<SshForwardConnectionFailedEventArgs> FailureAsync()
    {
        (string line, EventArgs told) = await _events.Reader.ReadAsync(TestContext.Current.CancellationToken);
        Assert.True(told is SshForwardConnectionFailedEventArgs, line);
        return (SshForwardConnectionFailedEventArgs)told;
    }

    // The next one, which has to be the end of the forward itself. Returns the reason.
    public async Task<RemoteException> EndAsync()
    {
        (string line, EventArgs told) = await _events.Reader.ReadAsync(TestContext.Current.CancellationToken);
        Assert.Equal("Failed", line);
        return Assert.IsType<SshForwardStateEventArgs>(told).Failure!;
    }
}
