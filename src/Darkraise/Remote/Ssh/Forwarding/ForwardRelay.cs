using System.Diagnostics.CodeAnalysis;
using System.Net.Sockets;
using Darkraise.Remote.Ssh.Channels;

namespace Darkraise.Remote.Ssh.Forwarding;

// Passes bytes between the socket of a program and a channel, in both directions at once, until both have ended.
//
// A side that is done sending goes on reading: the end of the program's data becomes an EOF on the channel, and the end of the
// server's data the end of the socket's. With both the connection has come to its end. So it has when the server closes the
// channel, for then it takes nothing more either: what came before that is still written, and the program loses its connection
// even if it would keep it open.
//
// Everything else is a cut: the program or the target resets, the SSH connection is lost, or the token is cancelled. It ends
// both directions, and the program's TCP connection is then reset (ForwardSockets).
[Experimental("DRREMOTE001")]
internal static class ForwardRelay
{
    private const int BufferSize = 32 * 1024;

    // Owns the socket and the channel, and is done when both are closed. It returns what has cut the connection, or null when
    // that has come to its end. When the token is cancelled, the socket is closed by the time Cancel returns.
    public static async Task<Exception?> RunAsync(
        Socket socket,
        SshChannel channel,
        SshForwardConnection counters,
        CancellationToken stop
    )
    {
        using CancellationTokenRegistration reset = ForwardSockets.ResetWhen(socket, stop);

        // Each part that fails ends the others.
        using var over = CancellationTokenSource.CreateLinkedTokenSource(stop);
        Task<Exception?> sending = GuardAsync(SendAsync(socket, channel, counters, over.Token), over);
        Task<Exception?> receiving = GuardAsync(ReceiveAsync(socket, channel, counters, over.Token), over);
        Task<Exception?> closing = GuardAsync(channel.Completion, over);
        await receiving.ConfigureAwait(false);
        await Task.WhenAny(sending, closing).ConfigureAwait(false);
        bool isWhole = !over.IsCancellationRequested;

        // The program may keep its side open, and a receive is under way then. On Unix a socket that is closed with one is
        // reset.
        await over.CancelAsync().ConfigureAwait(false);
        await sending.ConfigureAwait(false);
        channel.Close();
        Exception?[] failures =
        [
            await sending.ConfigureAwait(false),
            await receiving.ConfigureAwait(false),
            await closing.ConfigureAwait(false),
        ];
        if (isWhole && !stop.IsCancellationRequested)
        {
            ForwardSockets.Close(socket);
            return null;
        }

        ForwardSockets.Reset(socket);

        // The parts that were ended with the first one say no more than that, and so does each of them when the token did it.
        Exception? cut = stop.IsCancellationRequested
            ? null
            : Array.Find(failures, static failure => failure is not (null or OperationCanceledException));
        return cut ?? new OperationCanceledException(stop);
    }

    // The program's data to the server.
    private static async Task SendAsync(
        Socket socket,
        SshChannel channel,
        SshForwardConnection counters,
        CancellationToken cancellationToken
    )
    {
        byte[] buffer = RemoteBuffers.Rent(BufferSize);
        try
        {
            int count;
            while ((count = await socket.ReceiveAsync(buffer, SocketFlags.None, cancellationToken).ConfigureAwait(false)) > 0)
            {
                await channel.WriteAsync(buffer.AsMemory(0, count), cancellationToken).ConfigureAwait(false);
                counters.CountSent(count);
            }

            await channel.SendEofAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (SshChannelException)
        {
            // The server has closed the channel, which is no cut. What it sent before is still on its way to the program.
        }
        finally
        {
            RemoteBuffers.Return(buffer, clear: true);
        }
    }

    // The server's data to the program.
    private static async Task ReceiveAsync(
        Socket socket,
        SshChannel channel,
        SshForwardConnection counters,
        CancellationToken cancellationToken
    )
    {
        byte[] buffer = RemoteBuffers.Rent(BufferSize);
        try
        {
            int count;
            while ((count = await channel.ReadAsync(buffer, cancellationToken).ConfigureAwait(false)) > 0)
            {
                counters.CountReceived(count);
                ReadOnlyMemory<byte> rest = buffer.AsMemory(0, count);
                while (!rest.IsEmpty)
                {
                    int sent = await socket.SendAsync(rest, SocketFlags.None, cancellationToken).ConfigureAwait(false);
                    rest = rest[sent..];
                }
            }

            ForwardSockets.EndOutput(socket);
        }
        finally
        {
            RemoteBuffers.Return(buffer, clear: true);
        }
    }

    // What a part of the connection has failed with, after ending the other parts, or null.
    private static async Task<Exception?> GuardAsync(Task part, CancellationTokenSource over)
    {
        try
        {
            await part.ConfigureAwait(false);
            return null;
        }
        catch (Exception e)
        {
            await over.CancelAsync().ConfigureAwait(false);
            return e;
        }
    }
}
