using System.Diagnostics.CodeAnalysis;

namespace Darkraise.Remote.Telnet;

/// <summary>
/// A bare TCP connection as a terminal, such as a console server gives for a serial line. A terminal emulator drives it through
/// <see cref="ITerminalChannel"/>. There is no protocol, and nothing is encrypted: whoever is on the way to the host reads all
/// that is typed and shown, a password included, and can change it.
/// </summary>
/// <remarks>
/// <para>
/// Every byte goes through as it is, in both directions. So a return is sent as a return alone, nobody echoes what is typed
/// unless the far end does, and the far end learns neither the kind nor the size of the terminal. For a server that speaks
/// Telnet, use <see cref="TelnetTerminal"/>: its commands would show here as characters.
/// </para>
/// <para>
/// One reader at a time may use it, and any number of writers, whose writes leave in the order of the calls. Every other member
/// may be called from any thread at any time.
/// </para>
/// <para>
/// Once the far end has closed the connection, reads return what is left of the output and then 0, and writes throw a
/// <see cref="RemoteConnectionException"/> that is not transient. When the connection failed, reads return what is left of the
/// output, and then they and everything else throw the <see cref="RemoteException"/> that is the cause.
/// </para>
/// </remarks>
[Experimental("DRREMOTE001")]
public sealed class TcpTerminal : ITerminalChannel
{
    private readonly TerminalPump _pump;

    private TcpTerminal(TerminalPump pump) => _pump = pump;

    /// <summary>
    /// Completes when the far end has closed the connection or the terminal was disposed, always with an empty
    /// <see cref="TerminalExit"/>, because a TCP connection does not say how a program ended. It faults with the
    /// <see cref="RemoteException"/> that ended the session when that came first.
    /// </summary>
    public Task<TerminalExit> Completion => _pump.Completion;

    /// <summary>Connects to a host. The session begins with that, for there is nothing to agree on.</summary>
    /// <remarks>What a callback of the route throws comes out unchanged.</remarks>
    /// <param name="options">Where to connect to, and how. They are copied.</param>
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
    /// <see cref="TcpTerminalOptions.ConnectTimeout"/> ran out. The exception names the phase.
    /// </exception>
    /// <exception cref="RemoteProtocolException">A proxy broke its protocol or passed a limit.</exception>
    /// <exception cref="OperationCanceledException">The token was cancelled.</exception>
    public static async Task<TcpTerminal> ConnectAsync(TcpTerminalOptions options, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(options);
        TerminalDialer dialer = options.ToDialer();
        Stream stream = await dialer.OpenAsync(cancellationToken).ConfigureAwait(false);
        var pump = new TerminalPump(stream, new PlainCodec(), dialer);
        pump.Start();
        return new TcpTerminal(pump);
    }

    /// <inheritdoc/>
    /// <exception cref="RemoteException">The connection failed before the output ended.</exception>
    /// <exception cref="ObjectDisposedException">The terminal is disposed.</exception>
    /// <exception cref="OperationCanceledException">The token was cancelled. No output is lost by it.</exception>
    public ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default) =>
        _pump.ReadAsync(buffer, cancellationToken);

    /// <summary>Sends bytes to the far end, exactly as they are.</summary>
    /// <param name="data">The bytes to send. The memory must not change until the call has ended.</param>
    /// <param name="cancellationToken">
    /// Cancels the write. What was taken before is sent, so a write that was cancelled may have been sent in part.
    /// </param>
    /// <returns>
    /// A task that completes when every byte was taken into a buffer of 64 KiB, from which it leaves at once. While the far end
    /// takes no more input and the buffer is full it waits.
    /// </returns>
    /// <exception cref="RemoteException">The session has ended.</exception>
    /// <exception cref="ObjectDisposedException">The terminal is disposed.</exception>
    /// <exception cref="OperationCanceledException">The token was cancelled.</exception>
    public ValueTask WriteAsync(ReadOnlyMemory<byte> data, CancellationToken cancellationToken = default) =>
        _pump.WriteAsync(data, cancellationToken);

    /// <summary>Does nothing while the session is open: a bare connection has no way to tell the far end of a size.</summary>
    /// <param name="size">
    /// The new size. Columns and rows are from 0 to 65,535, where 0 says that the number is not known, and no number of pixels is
    /// negative.
    /// </param>
    /// <param name="cancellationToken">
    /// A token that is cancelled before the call is reported as such. Later it has no effect.
    /// </param>
    /// <returns>A task that is complete.</returns>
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

        return PostNothingAsync(cancellationToken);
    }

    /// <summary>Returns false while the session is open: a bare connection has no break.</summary>
    /// <param name="duration">How long the break would last. It is not negative.</param>
    /// <param name="cancellationToken">
    /// A token that is cancelled before the call is reported as such. Later it has no effect.
    /// </param>
    /// <returns>False: nothing was sent.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="duration"/> is negative.</exception>
    /// <exception cref="RemoteException">The session has ended.</exception>
    /// <exception cref="ObjectDisposedException">The terminal is disposed.</exception>
    /// <exception cref="OperationCanceledException">The token was cancelled.</exception>
    public ValueTask<bool> SendBreakAsync(TimeSpan duration, CancellationToken cancellationToken = default)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(duration, TimeSpan.Zero);
        return AnswerAsync(PostNothingAsync(cancellationToken));

        static async ValueTask<bool> AnswerAsync(ValueTask posted)
        {
            await posted.ConfigureAwait(false);
            return false;
        }
    }

    /// <summary>
    /// Ends the session and closes the connection. What was written before gets a second to leave, and the call takes two at
    /// most. It never throws, and every call waits for the same end. Reads and writes that wait, and later calls, throw
    /// <see cref="ObjectDisposedException"/>.
    /// </summary>
    /// <returns>A task that completes when the session has ended.</returns>
    public ValueTask DisposeAsync() => _pump.DisposeAsync();

    // Fails once the session has ended, as a size and a break do with every other terminal.
    private ValueTask PostNothingAsync(CancellationToken cancellationToken) =>
        _pump.PostAsync(static (_, _) => { }, 0, cancellationToken);
}
