using System.Diagnostics.CodeAnalysis;
using Darkraise.Logging;

namespace Darkraise.Remote.Telnet;

/// <summary>
/// A Telnet session (RFC 854) for a terminal emulator, which drives it through <see cref="ITerminalChannel"/>. Nothing in it is
/// encrypted: whoever is on the way to the server reads all that is typed and shown, a password included, and can change it.
/// Nothing proves which server has answered.
/// </summary>
/// <remarks>
/// <para>
/// The session never logs in by itself. The server asks for a name and a password in the text of the session, and the user types
/// them. <see cref="Mode"/> says whether the server shows what is typed and whether it wants each key or whole lines.
/// </para>
/// <para>
/// One reader at a time may use it, and any number of writers, whose writes leave in the order of the calls. Every other member
/// may be called from any thread at any time.
/// </para>
/// <para>
/// Once the server has closed the session, reads return what is left of the output and then 0, and writes throw a
/// <see cref="RemoteConnectionException"/> that is not transient. When the session failed, reads return what is left of the
/// output, and then they and everything else throw the <see cref="RemoteException"/> that is the cause.
/// </para>
/// </remarks>
[Experimental("DRREMOTE001")]
public sealed class TelnetTerminal : ITerminalChannel
{
    private readonly TelnetSession _session;
    private readonly TerminalPump _pump;
    private readonly TerminalDialer _dialer;

    // The mode that was last told of, by which the receive loop, and nobody else, sees a new one.
    private TelnetMode _told;

    // The stream and the session are the pump's from here on.
    private TelnetTerminal(Stream stream, TelnetSession session, TerminalDialer dialer)
    {
        _session = session;
        _dialer = dialer;
        _pump = new TerminalPump(stream, session, dialer, OnDecoded);
    }

    /// <summary>What the client and the server have agreed on by now.</summary>
    /// <remarks>
    /// Every session begins with the default value and has its mode a few round trips later. The server may change it at any
    /// time, as some do for as long as they ask for a password. <see cref="ModeChanged"/> tells of each change.
    /// </remarks>
    public TelnetMode Mode => _session.Mode;

    /// <summary>
    /// Raised for each new <see cref="Mode"/> of this session. The server may have agreed on one before a handler was added, and
    /// that is not told again: read <see cref="Mode"/> after adding it.
    /// </summary>
    /// <remarks>
    /// The handlers run on the loop that receives the output, so each must return at once, and an application with a user
    /// interface moves to its own thread. They run when the output that arrived with the new mode can be read, once for all the
    /// changes that arrived together. None begins after <see cref="DisposeAsync"/> has returned. One that throws is logged as a
    /// warning, and the session goes on. A handler may dispose the terminal, but must not wait for that.
    /// </remarks>
    public event EventHandler<TelnetModeEventArgs>? ModeChanged;

    /// <summary>
    /// Completes when the server has closed the session or the terminal was disposed, always with an empty
    /// <see cref="TerminalExit"/>, because Telnet does not say how a program ended. It faults with the
    /// <see cref="RemoteException"/> that ended the session when that came first.
    /// </summary>
    public Task<TerminalExit> Completion => _pump.Completion;

    /// <summary>Connects to a server and begins the session.</summary>
    /// <remarks>
    /// The call returns as soon as the connection is there. The protocol has no handshake to wait for, so it does not say whether
    /// a Telnet server is at the other end. What a callback of the route throws comes out unchanged.
    /// </remarks>
    /// <param name="options">Where to connect to, and how the session behaves. They are copied.</param>
    /// <param name="cancellationToken">
    /// Cancels the connect. It has no effect on the session once that has been returned.
    /// </param>
    /// <returns>The session. The caller disposes it.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="options"/> is null.</exception>
    /// <exception cref="ArgumentException">
    /// A value in the options is not allowed, and the message starts with its name; or the host is an IPv6 address with a zone,
    /// which a proxy cannot be given.
    /// </exception>
    /// <exception cref="RemoteConnectionException">The host or a proxy could not be reached.</exception>
    /// <exception cref="RemoteHostKeyException">The key of a jump host on the way was not accepted.</exception>
    /// <exception cref="RemoteAuthenticationException">
    /// A proxy or a jump host on the way did not take the login. <see cref="RemoteException.Endpoint"/> says which.
    /// </exception>
    /// <exception cref="RemoteTimeoutException">
    /// <see cref="TelnetTerminalOptions.ConnectTimeout"/> ran out. The exception names the phase.
    /// </exception>
    /// <exception cref="RemoteProtocolException">A proxy broke its protocol or passed a limit.</exception>
    /// <exception cref="OperationCanceledException">The token was cancelled.</exception>
    public static async Task<TelnetTerminal> ConnectAsync(
        TelnetTerminalOptions options,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(options);
        TelnetTerminalOptions copy = options.Copy();
        TerminalDialer dialer = copy.ToDialer();
        TelnetSettings settings = copy.ToSettings(dialer);
        Stream stream = await dialer.OpenAsync(cancellationToken).ConfigureAwait(false);

        // Without the list the session keeps no account of what it negotiates, which nobody would read.
        bool isRecorded = RemoteDiagnostics.IsEnabled(dialer.Logger, LogLevel.Debug);
        var session = new TelnetSession(settings) { Events = isRecorded ? [] : null };
        var terminal = new TelnetTerminal(stream, session, dialer);
        terminal._pump.Start(terminal.Offer);
        return terminal;
    }

    /// <inheritdoc/>
    /// <exception cref="RemoteException">The session failed before the output ended.</exception>
    /// <exception cref="ObjectDisposedException">The terminal is disposed.</exception>
    /// <exception cref="OperationCanceledException">The token was cancelled. No output is lost by it.</exception>
    public ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default) =>
        _pump.ReadAsync(buffer, cancellationToken);

    /// <summary>Sends what was typed to the server.</summary>
    /// <remarks>
    /// While <see cref="TelnetMode.BinaryToServer"/> is false a return is a line end, and a line feed behind it belongs to it.
    /// The two therefore go into one write: a return that ends a write is sent as a whole line end, as
    /// <see cref="TelnetTerminalOptions.LineFeedAfterReturn"/> has it, and a line feed in the next write as one more.
    /// </remarks>
    /// <param name="data">The bytes to send. The memory must not change until the call has ended.</param>
    /// <param name="cancellationToken">
    /// Cancels the write. What was taken before is sent, so a write that was cancelled may have been sent in part.
    /// </param>
    /// <returns>
    /// A task that completes when every byte was taken into a buffer of 64 KiB, from which it leaves at once. While the server
    /// takes no more input and the buffer is full it waits.
    /// </returns>
    /// <exception cref="RemoteException">The session has ended.</exception>
    /// <exception cref="ObjectDisposedException">The terminal is disposed.</exception>
    /// <exception cref="OperationCanceledException">The token was cancelled.</exception>
    public ValueTask WriteAsync(ReadOnlyMemory<byte> data, CancellationToken cancellationToken = default) =>
        _pump.WriteAsync(data, cancellationToken);

    /// <summary>Tells the server that the terminal has a new size.</summary>
    /// <remarks>
    /// It passes a write that waits. A server that has not asked for the size yet gets it when it does, and one that never asks
    /// does not get it (RFC 1073).
    /// </remarks>
    /// <param name="size">
    /// The new size. Columns and rows are from 0 to 65,535, where 0 says that the number is not known. The pixels are not sent,
    /// and are not negative.
    /// </param>
    /// <param name="cancellationToken">A token that is cancelled before the call sends nothing. Later it has no effect.</param>
    /// <returns>A task that is complete: the size is on its way.</returns>
    /// <exception cref="ArgumentOutOfRangeException">A number of <paramref name="size"/> is not allowed.</exception>
    /// <exception cref="RemoteException">The session has ended.</exception>
    /// <exception cref="ObjectDisposedException">The terminal is disposed.</exception>
    /// <exception cref="OperationCanceledException">The token was cancelled.</exception>
    public ValueTask ResizeAsync(TerminalSize size, CancellationToken cancellationToken = default)
    {
        if (!TerminalDialer.TakesSize(size))
        {
            throw new ArgumentOutOfRangeException(
                nameof(size),
                size,
                $"Columns and rows are from 0 to {TerminalDialer.LargestSize}, and no number of pixels is negative."
            );
        }

        ValueTask posted = _pump.PostAsync(
            static (output, state) => state.Session.Resize(state.Size, output),
            (Session: _session, Size: size),
            cancellationToken
        );
        if (posted.IsCompletedSuccessfully)
        {
            TelnetLog.Resized(_dialer, size);
        }

        return posted;
    }

    /// <summary>
    /// Sends a break, which a console server passes on to the serial line behind it. It passes a write that waits.
    /// </summary>
    /// <param name="duration">
    /// How long the break lasts. Telnet has no place for it, so it is not sent. It is not negative.
    /// </param>
    /// <param name="cancellationToken">A token that is cancelled before the call sends nothing. Later it has no effect.</param>
    /// <returns>True: the break is on its way. The protocol does not tell what the server does with it.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="duration"/> is negative.</exception>
    /// <exception cref="RemoteException">The session has ended.</exception>
    /// <exception cref="ObjectDisposedException">The terminal is disposed.</exception>
    /// <exception cref="OperationCanceledException">The token was cancelled.</exception>
    public ValueTask<bool> SendBreakAsync(TimeSpan duration, CancellationToken cancellationToken = default)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(duration, TimeSpan.Zero);
        return AnswerAsync(SendAsync(TelnetCodes.Brk, cancellationToken));

        static async ValueTask<bool> AnswerAsync(ValueTask sent)
        {
            await sent.ConfigureAwait(false);
            return true;
        }
    }

    /// <summary>Sends the server one of the commands that Telnet has beside the text. It passes a write that waits.</summary>
    /// <param name="command">The command.</param>
    /// <param name="cancellationToken">A token that is cancelled before the call sends nothing. Later it has no effect.</param>
    /// <returns>A task that is complete: the command is on its way.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="command"/> is no member of the enum.</exception>
    /// <exception cref="RemoteException">The session has ended.</exception>
    /// <exception cref="ObjectDisposedException">The terminal is disposed.</exception>
    /// <exception cref="OperationCanceledException">The token was cancelled.</exception>
    public ValueTask SendCommandAsync(TelnetCommand command, CancellationToken cancellationToken = default)
    {
        byte code = command switch
        {
            TelnetCommand.NoOperation => TelnetCodes.Nop,
            TelnetCommand.InterruptProcess => TelnetCodes.Ip,
            TelnetCommand.AbortOutput => TelnetCodes.Ao,
            TelnetCommand.AreYouThere => TelnetCodes.Ayt,
            TelnetCommand.EraseCharacter => TelnetCodes.Ec,
            TelnetCommand.EraseLine => TelnetCodes.El,
            _ => throw new ArgumentOutOfRangeException(nameof(command), command, "The value is no command of Telnet."),
        };
        return SendAsync(code, cancellationToken);
    }

    /// <summary>
    /// Ends the session. What was written before gets a second to leave, and the call takes two at most. It never throws, and
    /// every call waits for the same end. Reads and writes that wait, and later calls, throw
    /// <see cref="ObjectDisposedException"/>.
    /// </summary>
    /// <returns>A task that completes when the session has ended.</returns>
    public ValueTask DisposeAsync() => _pump.DisposeAsync();

    // Before either loop runs, so that the offers are the first bytes of the session and the first lines about it.
    private void Offer(WireBuffer output)
    {
        _session.Start(output);
        LogExchange();
    }

    // On the receive loop after each read, when its text can be read. It must not throw and allocates nothing when nothing was
    // negotiated.
    //
    // The handlers go before every line of the log. The pump has just seen that the session is not over, and a logger that takes
    // longer than a disposal waits would let them come after the disposal.
    private void OnDecoded()
    {
        TelnetMode mode = _session.Mode;
        bool isNew = mode != _told;
        _told = mode;
        List<Exception>? thrown = isNew ? TellHandlers(mode) : null;

        LogExchange();
        if (isNew)
        {
            TelnetLog.ModeChanged(_dialer, mode);
        }

        if (thrown is null)
        {
            return;
        }

        foreach (Exception error in thrown)
        {
            TelnetLog.ModeChangedThrew(_dialer, error);
        }
    }

    // What the handlers have thrown, or null.
    private List<Exception>? TellHandlers(TelnetMode mode)
    {
        if (ModeChanged is not { } handlers)
        {
            return null;
        }

        List<Exception>? thrown = null;
        var change = new TelnetModeEventArgs(mode);
        foreach (EventHandler<TelnetModeEventArgs> handler in Delegate.EnumerateInvocationList(handlers))
        {
            // The handler before this one may have taken longer than a disposal waits.
            if (_pump.IsOver())
            {
                break;
            }

            try
            {
                handler(this, change);
            }
            catch (Exception e)
            {
                (thrown ??= []).Add(e);
            }
        }

        return thrown;
    }

    private void LogExchange()
    {
        if (_session.Events is { Count: > 0 } events)
        {
            TelnetLog.Exchanged(_dialer, events);
            events.Clear();
        }
    }

    private ValueTask SendAsync(byte code, CancellationToken cancellationToken)
    {
        ValueTask posted = _pump.PostAsync(
            static (output, state) => state.Session.Command(state.Code, output),
            (Session: _session, Code: code),
            cancellationToken
        );
        if (posted.IsCompletedSuccessfully)
        {
            TelnetLog.Sent(_dialer, code);
        }

        return posted;
    }
}
