using System.Diagnostics.CodeAnalysis;
using System.Net.Sockets;

namespace Darkraise.Remote.Ssh.Forwarding;

// Takes the programs that connect to one listener of this machine, one after the other.
[Experimental("DRREMOTE001")]
internal static class ForwardAcceptLoop
{
    // How long it waits when the system cannot give it a socket. Trying again at once would keep a processor busy until some
    // other part of the application closes a file.
    private static readonly TimeSpan Pause = TimeSpan.FromSeconds(1);

    // `serve` gets each program together with one of the places, and gives both back. Without a place left nobody is taken, and
    // the programs wait in the system's queue. It returns the error that has ended the listener, which may be that
    // somebody has closed it, or null when the token was cancelled.
    public static async Task<SocketException?> RunAsync(
        Func<CancellationToken, ValueTask<Socket>> accept,
        SemaphoreSlim places,
        Action<Socket> serve,
        TimeProvider time,
        CancellationToken cancellationToken
    )
    {
        while (true)
        {
            Socket? program = null;
            try
            {
                // It only looks whether there is a place. A forward on two addresses has two loops: one that kept the last place
                // while nobody connects to its address would keep the other from serving.
                await places.WaitAsync(cancellationToken).ConfigureAwait(false);
                places.Release();
                program = await accept(cancellationToken).ConfigureAwait(false);
                await places.WaitAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (Exception e) when (e is OperationCanceledException or ObjectDisposedException)
            {
                // One that came while another loop took the last place has been connected already, and an end in order would be an
                // empty answer of the target.
                if (program is not null)
                {
                    ForwardSockets.Reset(program);
                }

                return null;
            }
            catch (SocketException e) when (e.SocketErrorCode is SocketError.ConnectionAborted or SocketError.ConnectionReset)
            {
                // This one program has left before it was taken.
                continue;
            }
            catch (SocketException e) when (MayPass(e.SocketErrorCode))
            {
                await Task.Delay(Pause, time, cancellationToken).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
                continue;
            }
            catch (SocketException e)
            {
                return e;
            }

            serve(program);
        }
    }

    // No descriptor or memory is left, or Linux hands over what went wrong on the network of a program that was waiting
    // (accept(2) asks to try again on these).
    private static bool MayPass(SocketError error) =>
        error
            is SocketError.TooManyOpenSockets
                or SocketError.NoBufferSpaceAvailable
                or SocketError.NetworkDown
                or SocketError.NetworkUnreachable
                or SocketError.HostDown
                or SocketError.HostUnreachable;
}
