using System.Diagnostics.CodeAnalysis;
using Darkraise.Remote.Ssh.Channels;

namespace Darkraise.Remote.Ssh;

/// <summary>
/// A shell, or another program, in a terminal of the host, as <see cref="SshConnection.OpenShellAsync"/> opens it. A terminal
/// emulator drives it through <see cref="ITerminalChannel"/>.
/// </summary>
/// <remarks>
/// <para>
/// One reader and any number of writers may use it at the same time, and the writes leave in the order of the calls. What the
/// program writes to its two outputs arrives as one, in the order the server sent it.
/// </para>
/// <para>
/// Disposing the shell closes the terminal, which most hosts tell the program with a hangup. Reads and writes that wait then, and
/// later ones, throw <see cref="ObjectDisposedException"/>. Once the server has closed the terminal, writes throw an
/// <see cref="SshChannelException"/>. Once the connection has ended, they throw the <see cref="RemoteException"/> that ended it.
/// </para>
/// </remarks>
[Experimental("DRREMOTE001")]
public sealed class SshShell : ITerminalChannel
{
    private readonly SshChannel _channel;

    internal SshShell(SshChannel channel) => _channel = channel;

    /// <summary>
    /// Completes when the server has closed the terminal, with the status or the signal it reported, or with neither when it
    /// reported none. When the shell is disposed first, it completes at once with what the server had reported by then, as a
    /// rule neither. It faults with the <see cref="RemoteException"/> that ended the connection when that came first. An
    /// application that does not wait for it need not look at it.
    /// </summary>
    public Task<TerminalExit> Completion => _channel.Completion;

    /// <inheritdoc/>
    /// <exception cref="RemoteException">The connection ended before the output did.</exception>
    /// <exception cref="ObjectDisposedException">The shell is disposed.</exception>
    /// <exception cref="OperationCanceledException">The token was cancelled. No output is lost by it.</exception>
    public ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
    {
        if (buffer.IsEmpty)
        {
            throw new ArgumentException("An empty buffer reads 0 bytes, which means the end of the output.", nameof(buffer));
        }

        // The channel's own task: an async method in between would allocate for every read that waits.
        return _channel.ReadAsync(buffer, cancellationToken);
    }

    /// <summary>Sends input to the program.</summary>
    /// <param name="data">The bytes to send. The memory must not change until the call has ended.</param>
    /// <param name="cancellationToken">
    /// Cancels the write. What was sent before stays sent, so a write that was cancelled may have been sent in part.
    /// </param>
    /// <returns>
    /// A task that completes when every byte is in a packet. While the server takes no more input it waits.
    /// </returns>
    /// <exception cref="SshChannelException">The server has closed the terminal.</exception>
    /// <exception cref="RemoteException">The connection has ended.</exception>
    /// <exception cref="ObjectDisposedException">The shell is disposed.</exception>
    /// <exception cref="OperationCanceledException">The token was cancelled.</exception>
    public ValueTask WriteAsync(ReadOnlyMemory<byte> data, CancellationToken cancellationToken = default) =>
        _channel.WriteAsync(data, cancellationToken);

    /// <summary>
    /// Tells the host that the terminal has a new size. The protocol has no answer to it, so the call ends when it is sent.
    /// </summary>
    /// <param name="size">The new size. The host ignores a number in it that is 0.</param>
    /// <param name="cancellationToken">Cancels the request as long as it is not sent.</param>
    /// <returns>A task that completes when the request is in a packet.</returns>
    /// <exception cref="ArgumentOutOfRangeException">A number of <paramref name="size"/> is negative.</exception>
    /// <exception cref="SshChannelException">The server has closed the terminal.</exception>
    /// <exception cref="RemoteException">The connection has ended.</exception>
    /// <exception cref="ObjectDisposedException">The shell is disposed.</exception>
    /// <exception cref="OperationCanceledException">The token was cancelled.</exception>
    public ValueTask ResizeAsync(TerminalSize size, CancellationToken cancellationToken = default)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(size.Columns, nameof(size));
        ArgumentOutOfRangeException.ThrowIfNegative(size.Rows, nameof(size));
        ArgumentOutOfRangeException.ThrowIfNegative(size.PixelWidth, nameof(size));
        ArgumentOutOfRangeException.ThrowIfNegative(size.PixelHeight, nameof(size));
        using var body = new WireBuffer();
        SshSessionStart.WriteSize(body, size);
        return _channel.NotifyAsync("window-change", body.Memory, cancellationToken);
    }

    /// <summary>
    /// Asks the host for a break (RFC 4335). A console server passes it on to the serial line behind it; to a shell it means
    /// little.
    /// </summary>
    /// <param name="duration">
    /// How long the break lasts. It is sent in whole milliseconds, a part of one as one more. <see cref="TimeSpan.Zero"/> leaves
    /// the length to the host.
    /// </param>
    /// <param name="cancellationToken">Cancels the wait for the answer.</param>
    /// <returns>True when the host made the break, false when it refused.</returns>
    /// <exception cref="ArgumentOutOfRangeException">
    /// <paramref name="duration"/> is negative or longer than 4,294,967,295 milliseconds.
    /// </exception>
    /// <exception cref="SshChannelException">The server has closed the terminal.</exception>
    /// <exception cref="RemoteException">The connection has ended.</exception>
    /// <exception cref="ObjectDisposedException">The shell is disposed.</exception>
    /// <exception cref="OperationCanceledException">The token was cancelled.</exception>
    public ValueTask<bool> SendBreakAsync(TimeSpan duration, CancellationToken cancellationToken = default)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(duration, TimeSpan.Zero);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(duration, TimeSpan.FromMilliseconds(uint.MaxValue));
        using var body = new WireBuffer();
        body.WriteUInt32((uint)((duration.Ticks + TimeSpan.TicksPerMillisecond - 1) / TimeSpan.TicksPerMillisecond));
        return new ValueTask<bool>(_channel.RequestAsync("break", body.Memory, cancellationToken));
    }

    /// <summary>
    /// Sends a signal to the program. The protocol has no answer to it: a server that does not know the name, or does not let the
    /// user send it, says nothing.
    /// </summary>
    /// <param name="signal">
    /// The name of the signal without <c>SIG</c>, such as <c>TERM</c>: 1 to 64 printable US-ASCII characters without a space or a
    /// comma. RFC 4254 names <c>ABRT</c>, <c>ALRM</c>, <c>FPE</c>, <c>HUP</c>, <c>ILL</c>, <c>INT</c>, <c>KILL</c>, <c>PIPE</c>,
    /// <c>QUIT</c>, <c>SEGV</c>, <c>TERM</c>, <c>USR1</c> and <c>USR2</c>.
    /// </param>
    /// <param name="cancellationToken">Cancels the request as long as it is not sent.</param>
    /// <returns>A task that completes when the request is in a packet.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="signal"/> is null.</exception>
    /// <exception cref="ArgumentException"><paramref name="signal"/> is no such name, or starts with <c>SIG</c>.</exception>
    /// <exception cref="SshChannelException">The server has closed the terminal.</exception>
    /// <exception cref="RemoteException">The connection has ended.</exception>
    /// <exception cref="ObjectDisposedException">The shell is disposed.</exception>
    /// <exception cref="OperationCanceledException">The token was cancelled.</exception>
    public ValueTask SendSignalAsync(string signal, CancellationToken cancellationToken = default) =>
        SshSession.SignalAsync(_channel, signal, cancellationToken);

    /// <summary>
    /// Closes the terminal. It does not wait for the server and never throws, and later calls do nothing.
    /// <see cref="Completion"/> completes at once.
    /// </summary>
    /// <returns>A task that is complete.</returns>
    public ValueTask DisposeAsync() => _channel.DisposeAsync();
}
