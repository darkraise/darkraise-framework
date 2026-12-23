using System.Diagnostics.CodeAnalysis;
using System.Net;
using System.Net.Sockets;

namespace Darkraise.Remote.Connections;

// Dials the addresses of one host as RFC 8305 has it, so that an address, or a whole family, that does not answer costs a
// quarter of a second and not the system's timeout.
[Experimental("DRREMOTE001")]
internal static class DirectRouteDialer
{
    private static readonly TimeSpan AttemptDelay = TimeSpan.FromMilliseconds(250);

    // The families take turns, the one of the first address first, and each keeps the system's order (RFC 8305 section 4).
    public static List<IPAddress> Alternate(IReadOnlyList<IPAddress> addresses)
    {
        var first = new List<IPAddress>(addresses.Count);
        var second = new List<IPAddress>();
        foreach (IPAddress address in addresses)
        {
            (address.AddressFamily == addresses[0].AddressFamily ? first : second).Add(address);
        }

        var order = new List<IPAddress>(addresses.Count);
        for (int i = 0; order.Count < addresses.Count; i++)
        {
            if (i < first.Count)
            {
                order.Add(first[i]);
            }

            if (i < second.Count)
            {
                order.Add(second[i]);
            }
        }

        return order;
    }

    // Starts an attempt every 250 ms, and at once when the one before it has failed. The first to connect wins and the
    // others are cancelled. One that connects all the same closes its socket itself, because it finds the race decided:
    // no way out of here leaves it open. `addresses` is not empty.
    public static async Task<(Socket Socket, IPAddress Address)> DialAsync(
        RemoteEndpoint target,
        IReadOnlyList<IPAddress> addresses,
        Func<IPAddress, CancellationToken, Task<Socket>> connect,
        TimeProvider time,
        CancellationToken cancellationToken
    )
    {
        var won = new TaskCompletionSource<(Socket Socket, IPAddress Address)>(
            TaskCreationOptions.RunContinuationsAsynchronously
        );
        var attempts = new List<Task<SocketException?>>(addresses.Count);
        using var race = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        try
        {
            foreach (IPAddress address in addresses)
            {
                attempts.Add(AttemptAsync(address, connect, won, race.Token));
                bool isLast = attempts.Count == addresses.Count;
                Task turn = isLast ? Task.WhenAll(attempts) : attempts[^1];
                Task over = Task.WhenAny(won.Task, turn);
                await over.WaitAsync(isLast ? Timeout.InfiniteTimeSpan : AttemptDelay, time, cancellationToken)
                    .ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
                if (won.Task.IsCompleted)
                {
                    return await won.Task.ConfigureAwait(false);
                }

                cancellationToken.ThrowIfCancellationRequested();
            }

            throw await FailureAsync(target, addresses, attempts).ConfigureAwait(false);
        }
        catch
        {
            if (!won.TrySetCanceled(cancellationToken))
            {
                (Socket late, _) = await won.Task.ConfigureAwait(false);
                late.Dispose();
            }

            throw;
        }
        finally
        {
            await race.CancelAsync().ConfigureAwait(false);
        }
    }

    // Null when it has connected, whether it won or came late.
    private static async Task<SocketException?> AttemptAsync(
        IPAddress address,
        Func<IPAddress, CancellationToken, Task<Socket>> connect,
        TaskCompletionSource<(Socket Socket, IPAddress Address)> won,
        CancellationToken cancellationToken
    )
    {
        try
        {
            Socket socket = await connect(address, cancellationToken).ConfigureAwait(false);
            if (!won.TrySetResult((socket, address)))
            {
                socket.Dispose();
            }

            return null;
        }
        catch (SocketException e)
        {
            return e;
        }
    }

    private static async Task<RemoteConnectionException> FailureAsync(
        RemoteEndpoint target,
        IReadOnlyList<IPAddress> addresses,
        List<Task<SocketException?>> attempts
    )
    {
        var reasons = new List<string>(attempts.Count);
        SocketException? last = null;
        for (int i = 0; i < attempts.Count; i++)
        {
            if (await attempts[i].ConfigureAwait(false) is { } failure)
            {
                reasons.Add($"{addresses[i]} {failure.SocketErrorCode}");
                last = failure;
            }
        }

        return new RemoteConnectionException(
            $"Could not connect to {target}: {string.Join(", ", reasons)}.",
            isTransient: true,
            target,
            last
        )
        {
            Phase = RemotePhase.Connecting,
        };
    }
}
