using System.Diagnostics.CodeAnalysis;
using Darkraise.Remote.Ssh.Channels;

namespace Darkraise.Remote.Ssh;

/// <summary>A command that runs on the host, as <see cref="SshConnection.StartCommandAsync"/> starts it.</summary>
/// <remarks>
/// <para>
/// The two outputs share what the server may send before anybody reads it, which is 2 MiB at first. So a program reads both of
/// them, or disposes the one it does not want: the bytes of an output that nobody reads would hold up the other one.
/// </para>
/// <para>
/// The streams are asynchronous only. Each may be used at the same time as the others. Their failures are
/// <see cref="RemoteException"/>s, which are <see cref="IOException"/>s. An output returns 0 bytes at its end; when the
/// connection ends before it, what had arrived is read first and then the cause is thrown.
/// </para>
/// <para>
/// Disposing the command closes its channel. That does not end the program on the host, which may go on until it writes the next
/// time: <see cref="SendSignalAsync"/> asks for its end. A command in a terminal is told of it by most hosts, see
/// <see cref="SshCommandOptions.Terminal"/>.
/// </para>
/// </remarks>
[Experimental("DRREMOTE001")]
public sealed class SshCommand : IAsyncDisposable
{
    private const int FirstCapture = 4 * 1024;
    private const int DropLength = 32 * 1024;

    private readonly SshChannel _channel;

    internal SshCommand(SshChannel channel)
    {
        _channel = channel;
        StandardInput = new SshChannelStream(channel, SshStreamKind.Input);
        StandardOutput = new SshChannelStream(channel, SshStreamKind.Output);
        StandardError = new SshChannelStream(channel, SshStreamKind.Error);
    }

    /// <summary>
    /// The input of the command, for writing. Disposing it tells the command that its input has ended, which many programs wait
    /// for; the outputs stay open.
    /// </summary>
    /// <remarks>
    /// A command may end before it has read all of its input, as one does that fails. A write then throws an
    /// <see cref="SshChannelException"/> whose <see cref="SshChannelException.Reason"/> is <see cref="SshChannelError.Closed"/>.
    /// That is no failure of the connection: what the command has written can still be read, and <see cref="Completion"/> has its
    /// status. Disposing the input does not throw for it.
    /// </remarks>
    public Stream StandardInput { get; }

    /// <summary>
    /// What the command writes to its standard output, for reading. Disposing it drops what is there and what still comes. Read
    /// it at the same time as <see cref="StandardError"/>, or dispose one of them: they share one window, and the bytes of an
    /// output that nobody reads hold up the other one.
    /// </summary>
    public Stream StandardOutput { get; }

    /// <summary>
    /// What the command writes to its standard error, for reading. Disposing it drops what is there and what still comes. Read
    /// it at the same time as <see cref="StandardOutput"/>, or dispose one of them: they share one window, and the bytes of an
    /// output that nobody reads hold up the other one. A command in a terminal writes nothing here.
    /// </summary>
    public Stream StandardError { get; }

    /// <summary>
    /// Completes when the server has closed the channel of the command, with the status or the signal it reported, or with
    /// neither when it reported none. Output that arrived before stays readable. When the command is disposed first, it completes
    /// at once with what the server had reported by then, as a rule neither. It faults with the <see cref="RemoteException"/> that
    /// ended the connection when that came first. An application that does not wait for it need not look at it.
    /// </summary>
    public Task<TerminalExit> Completion => _channel.Completion;

    /// <summary>
    /// Sends a signal to the command. The protocol has no answer to it: a server that does not know the name, or does not let the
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
    /// <exception cref="SshChannelException">The server has closed the channel, so the command has ended.</exception>
    /// <exception cref="RemoteException">The connection has ended.</exception>
    /// <exception cref="ObjectDisposedException">The command is disposed.</exception>
    /// <exception cref="OperationCanceledException">The token was cancelled.</exception>
    public ValueTask SendSignalAsync(string signal, CancellationToken cancellationToken = default) =>
        SshSession.SignalAsync(_channel, signal, cancellationToken);

    /// <summary>
    /// Closes the channel of the command. It does not wait for the server and never throws, and later calls do nothing.
    /// <see cref="Completion"/> completes at once.
    /// </summary>
    /// <returns>A task that is complete.</returns>
    public ValueTask DisposeAsync() => _channel.DisposeAsync();

    // The rest of a command that was started for its result: ends the input, reads both outputs to their end and waits until the
    // channel has closed. All of it goes on at the same time, because the outputs share one window, and a server may take the end
    // of the input only once somebody reads what it writes.
    internal async Task<SshCommandResult> FinishAsync(int maxOutputLength, CancellationToken cancellationToken)
    {
        Task input = EndInputAsync(cancellationToken);
        Task<(ReadOnlyMemory<byte> Kept, bool IsCut)> output = CaptureAsync(StandardOutput, maxOutputLength, cancellationToken);
        Task<(ReadOnlyMemory<byte> Kept, bool IsCut)> error = CaptureAsync(StandardError, maxOutputLength, cancellationToken);
        await Task.WhenAll(output, error, input).ConfigureAwait(false);
        TerminalExit exit = await Completion.WaitAsync(cancellationToken).ConfigureAwait(false);
        (ReadOnlyMemory<byte> outputBytes, bool outputIsCut) = await output.ConfigureAwait(false);
        (ReadOnlyMemory<byte> errorBytes, bool errorIsCut) = await error.ConfigureAwait(false);
        return new SshCommandResult(exit, outputBytes, errorBytes, outputIsCut || errorIsCut);
    }

    private async Task EndInputAsync(CancellationToken cancellationToken)
    {
        try
        {
            await _channel.SendEofAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (SshChannelException)
        {
            // The command has ended and its channel is closed, which is no failure of it.
        }
    }

    // Keeps the first bytes and drops the rest, but reads all of it: a command whose output nobody takes never ends. The array
    // grows with what arrives and does not start at the limit.
    private static async Task<(ReadOnlyMemory<byte> Kept, bool IsCut)> CaptureAsync(
        Stream output,
        int maxLength,
        CancellationToken cancellationToken
    )
    {
        maxLength = Math.Min(maxLength, Array.MaxLength);
        byte[] kept = new byte[Math.Min(FirstCapture, maxLength)];
        int length = 0;
        while (length < maxLength)
        {
            if (length == kept.Length)
            {
                try
                {
                    Array.Resize(ref kept, (int)Math.Min(2L * kept.Length, maxLength));
                }
                catch (OutOfMemoryException)
                {
                    // Nobody would read the rest, which would hold up the other output, and with it this call, for ever.
                    await output.DisposeAsync().ConfigureAwait(false);
                    throw;
                }
            }

            int read = await output.ReadAsync(kept.AsMemory(length), cancellationToken).ConfigureAwait(false);
            if (read == 0)
            {
                return (kept.AsMemory(0, length), false);
            }

            length += read;
        }

        byte[] dropped = new byte[DropLength];
        bool isCut = false;
        while (await output.ReadAsync(dropped, cancellationToken).ConfigureAwait(false) > 0)
        {
            isCut = true;
        }

        return (kept.AsMemory(0, length), isCut);
    }
}
