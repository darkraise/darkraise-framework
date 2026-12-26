using System.Diagnostics.CodeAnalysis;

namespace Darkraise.Remote;

/// <summary>
/// A byte stream to and from a remote terminal. Every endpoint that can host a terminal (a shell over SSH, a Telnet
/// session, a serial port) is used through this one interface.
/// </summary>
/// <remarks>
/// <para>
/// One read at a time may run, and any number of writes, whose bytes go out one write after the other in the order of the calls.
/// Everything else may be called from any thread at any time, beside a read and beside writes.
/// </para>
/// <para>
/// Disposing the channel closes it: a call that waits then, and every later one, throws an
/// <see cref="ObjectDisposedException"/>. Cancellation is never a failure of the channel: a cancelled operation throws
/// <see cref="OperationCanceledException"/>.
/// </para>
/// <para>
/// An application may implement it, for a terminal of its own or a test. A member that is added later has a body.
/// </para>
/// </remarks>
[Experimental("DRREMOTE001")]
public interface ITerminalChannel : IAsyncDisposable
{
    /// <summary>Reads output the far end has sent.</summary>
    /// <remarks>
    /// <para>The result is 0 only at an orderly end of output.</para>
    /// <para>
    /// When the channel fails, output received before the failure is returned first. The call that finds no more of it
    /// throws the <see cref="RemoteException"/> that <see cref="Completion"/> faults with, and so does every later
    /// call.
    /// </para>
    /// <para>Output stays readable after <see cref="Completion"/> has completed.</para>
    /// </remarks>
    /// <param name="buffer">The buffer that receives the output.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    /// <returns>The number of bytes written to <paramref name="buffer"/>, or 0 at an orderly end of output.</returns>
    /// <exception cref="ArgumentException">
    /// <paramref name="buffer"/> is empty: the 0 it could give would look like the end of output.
    /// </exception>
    /// <exception cref="InvalidOperationException">Another read is waiting. A channel has one reader at a time.</exception>
    /// <exception cref="RemoteException">The channel failed, and what it had received before is read.</exception>
    /// <exception cref="ObjectDisposedException">The channel is disposed.</exception>
    /// <exception cref="OperationCanceledException">The token was cancelled.</exception>
    ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default);

    /// <summary>Sends input to the far end.</summary>
    /// <param name="data">The bytes to send. The memory must not change until the call has ended.</param>
    /// <param name="cancellationToken">Cancels the write.</param>
    /// <returns>A task that completes when the channel has accepted every byte.</returns>
    /// <exception cref="RemoteException">The channel has ended or failed.</exception>
    /// <exception cref="ObjectDisposedException">The channel is disposed.</exception>
    /// <exception cref="OperationCanceledException">The token was cancelled.</exception>
    ValueTask WriteAsync(ReadOnlyMemory<byte> data, CancellationToken cancellationToken = default);

    /// <summary>Tells the far end that the terminal has a new size.</summary>
    /// <param name="size">The new size.</param>
    /// <param name="cancellationToken">Cancels the request.</param>
    /// <returns>A task that completes when the request has been sent.</returns>
    /// <exception cref="ArgumentOutOfRangeException">
    /// A number of <paramref name="size"/> is negative, or larger than the protocol of the endpoint can carry.
    /// </exception>
    /// <exception cref="RemoteException">The channel has ended or failed.</exception>
    /// <exception cref="ObjectDisposedException">The channel is disposed.</exception>
    /// <exception cref="OperationCanceledException">The token was cancelled.</exception>
    ValueTask ResizeAsync(TerminalSize size, CancellationToken cancellationToken = default);

    /// <summary>Asks the far end to signal a break.</summary>
    /// <param name="duration">
    /// How long the break lasts, for an endpoint that takes a length. <see cref="TimeSpan.Zero"/> is a break of the length that is
    /// usual there, and not one without a length.
    /// </param>
    /// <param name="cancellationToken">Cancels the request.</param>
    /// <returns>True when the break was sent, false when the endpoint has no break.</returns>
    /// <exception cref="ArgumentOutOfRangeException">
    /// <paramref name="duration"/> is negative, or longer than the protocol of the endpoint can carry.
    /// </exception>
    /// <exception cref="RemoteException">The channel has ended or failed.</exception>
    /// <exception cref="ObjectDisposedException">The channel is disposed.</exception>
    /// <exception cref="OperationCanceledException">The token was cancelled.</exception>
    ValueTask<bool> SendBreakAsync(TimeSpan duration, CancellationToken cancellationToken = default);

    /// <summary>
    /// Completes when the channel has ended, with how the far end ended. It faults with a
    /// <see cref="RemoteException"/> when the channel failed.
    /// </summary>
    /// <remarks>
    /// It ends once and stays as it ended. A disposal of a channel that has not ended completes it with an empty
    /// <see cref="TerminalExit"/>, and one that comes later changes nothing.
    /// </remarks>
    Task<TerminalExit> Completion { get; }
}
