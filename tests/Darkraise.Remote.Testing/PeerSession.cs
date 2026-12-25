using System.Diagnostics.CodeAnalysis;

namespace Darkraise.Remote.Testing;

// A channel as the program on it sees it: what the client asked for, the program's three streams and how it ends. The program
// runs on the thread pool, with one read of the input and one write of each output at a time. When it returns, the outputs
// end and the channel closes. What it throws ends the connection as the server's own error; a stream that failed because the
// client closed the channel is none.
[Experimental("DRREMOTE001")]
internal sealed class PeerSession
{
    private readonly PeerChannel _channel;

    // The client may ask for more while the program runs, so a read of these gets what they are at that moment.
    private readonly Lock _gate = new();
    private readonly Dictionary<string, string> _environment = [];
    private readonly List<string> _signals = [];
    private TerminalSize? _size;
    private string? _terminalType;

    internal PeerSession(PeerChannel channel, string channelType, RemoteEndpoint? target)
    {
        _channel = channel;
        ChannelType = channelType;
        Target = target;
        Input = new PeerInputStream(channel.Input);
        Output = new PeerOutputStream(channel, type: null);
        Error = new PeerOutputStream(channel, type: 1);
    }

    // "session" or "direct-tcpip", or the type of a channel that the server has opened (SshServerPeer.OpenAsync).
    public string ChannelType { get; }

    // What started the program of a session: shell, exec or subsystem. Null on any other channel, whose program starts with it.
    public string? Start { get; private set; }

    // The command of exec, the name of a subsystem, else "".
    public string Argument { get; private set; } = "";

    // Where a direct-tcpip channel leads, else null.
    public RemoteEndpoint? Target { get; }

    // Of the last pty-req or window-change.
    public TerminalSize? Size
    {
        get
        {
            lock (_gate)
            {
                return _size;
            }
        }
    }

    public string? TerminalType
    {
        get
        {
            lock (_gate)
            {
                return _terminalType;
            }
        }
    }

    public IReadOnlyDictionary<string, string> Environment
    {
        get
        {
            lock (_gate)
            {
                return new Dictionary<string, string>(_environment);
            }
        }
    }

    // The names without SIG, in the order they came.
    public IReadOnlyList<string> Signals
    {
        get
        {
            lock (_gate)
            {
                return [.. _signals];
            }
        }
    }

    // Reads 0 behind the client's EOF, and when the channel or the connection has gone.
    public Stream Input { get; }

    // A write is done when its bytes are in packets, which waits for the client's window. It throws an IOException once the
    // client has closed the channel. Disposing Output sends EOF, and the client may still write.
    public Stream Output { get; }

    // Extended data of type 1.
    public Stream Error { get; }

    // Reports how the program ended. The channel closes when the program returns.
    public Task ExitAsync(uint status)
    {
        using var exit = new WireBuffer();
        exit.WriteUInt32(status);
        _channel.SendRequest("exit-status", exit.Span);
        return Task.CompletedTask;
    }

    // The name without SIG, as in "TERM".
    public Task ExitBySignalAsync(string signal)
    {
        using var exit = new WireBuffer();
        exit.WriteText(signal);
        exit.WriteBoolean(false);
        exit.WriteText("");
        exit.WriteText("");
        _channel.SendRequest("exit-signal", exit.Span);
        return Task.CompletedTask;
    }

    // The rest is the receiving loop's.
    internal void Begin(string start, string argument)
    {
        Start = start;
        Argument = argument;
    }

    internal void SetTerminal(string type, TerminalSize size)
    {
        lock (_gate)
        {
            _terminalType = type;
            _size = size;
        }
    }

    internal void Resize(TerminalSize size)
    {
        lock (_gate)
        {
            _size = size;
        }
    }

    internal void SetVariable(string name, string value)
    {
        lock (_gate)
        {
            _environment[name] = value;
        }
    }

    internal void AddSignal(string name)
    {
        lock (_gate)
        {
            _signals.Add(name);
        }
    }
}
