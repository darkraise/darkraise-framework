using System.Diagnostics.CodeAnalysis;
using System.Net;
using System.Net.Sockets;

namespace Darkraise.Remote.Ssh.Forwarding;

// How a forward treats the sockets of the programs it serves, and above all how it ends them. A program that reads until its
// connection ends takes whatever it got for all there is. So a connection that was cut is reset, which its read reports as an
// error, and only one that has come to its own end is closed in order. A Unix socket knows no reset.
[Experimental("DRREMOTE001")]
internal static class ForwardSockets
{
    // The most time that a program which was refused may take to read its answer and leave.
    private static readonly TimeSpan LeavingTime = TimeSpan.FromSeconds(2);

    // The most that is thrown away of what nobody will read, so that a program which goes on sending keeps no thread here.
    private const int MaxUnread = 16 * 1024 * 1024;

    // OpenSSH's text for an originator that is no address (its port is one that no program has).
    private const string NoAddress = "127.0.0.1";
    private const int NoPort = 65_535;

    // Sends each write at once, as the program meant it. A Unix socket refuses the option, and it has nothing to hold back.
    public static void SendAtOnce(Socket socket)
    {
        if (IsUnix(socket))
        {
            return;
        }

        try
        {
            socket.NoDelay = true;
        }
        catch (Exception e) when (e is SocketException or ObjectDisposedException)
        {
            // The program has gone already, or the forward has ended. The first read finds that out.
        }
    }

    // Where the program connects from, or null for a socket, which has no address. The system may have none to give for a program
    // that has gone already.
    public static IPEndPoint? OriginatorOf(Socket socket)
    {
        try
        {
            return socket.RemoteEndPoint as IPEndPoint;
        }
        catch (Exception e) when (e is SocketException or ObjectDisposedException)
        {
            return null;
        }
    }

    // The originator as a server is told of it (RFC 4254 section 7.2).
    public static (string Address, int Port) Describe(IPEndPoint? originator) =>
        originator is null ? (NoAddress, NoPort) : (originator.Address.ToString(), originator.Port);

    // Ends a connection that was cut. It throws nothing, and may be called while other calls on the socket are under way, which it
    // ends.
    public static void Reset(Socket socket)
    {
        if (!IsUnix(socket))
        {
            try
            {
                socket.LingerState = new LingerOption(enable: true, seconds: 0);
            }
            catch (Exception e) when (e is SocketException or ObjectDisposedException)
            {
                // It has been closed, or was reset by the other end.
            }
        }

        Dispose(socket);
    }

    // Does that when the token is cancelled, before Cancel returns.
    public static CancellationTokenRegistration ResetWhen(Socket socket, CancellationToken cut) =>
        cut.UnsafeRegister(static state => Reset((Socket)state!), socket);

    // Ends a connection that has come to its end: the program gets everything that was written, and then the end. No call may be
    // under way on the socket, for with one the system resets it.
    public static void Close(Socket socket)
    {
        EndOutput(socket);
        DropUnread(socket);
        Dispose(socket);
    }

    // The same for a program that was refused and may still be sending: it gets a little time to read its answer. The token ends
    // the wait. It throws nothing.
    public static async Task CloseAsync(Socket socket, TimeProvider time, CancellationToken cancellationToken)
    {
        EndOutput(socket);
        byte[] rest = RemoteBuffers.Rent(1024);
        try
        {
            using var limit = new CancellationTokenSource(LeavingTime, time);
            using var ended = CancellationTokenSource.CreateLinkedTokenSource(limit.Token, cancellationToken);
            while (await socket.ReceiveAsync(rest, SocketFlags.None, ended.Token).ConfigureAwait(false) > 0) { }
        }
        catch (Exception e) when (e is SocketException or ObjectDisposedException or OperationCanceledException)
        {
            // It has left with a reset, or it stays longer than this side waits.
        }
        finally
        {
            RemoteBuffers.Return(rest, clear: true);
        }

        Dispose(socket);
    }

    // Tells the program that nothing more comes. It may go on sending.
    public static void EndOutput(Socket socket)
    {
        try
        {
            socket.Shutdown(SocketShutdown.Send);
        }
        catch (Exception e) when (e is SocketException or ObjectDisposedException)
        {
            // The program has gone.
        }
    }

    // A socket that is closed with bytes unread is reset, and the reset can overtake what the program has not read yet.
    private static void DropUnread(Socket socket)
    {
        byte[] rest = RemoteBuffers.Rent(32 * 1024);
        try
        {
            int dropped = 0;
            while (dropped < MaxUnread && socket.Available > 0)
            {
                int count = socket.Receive(rest);
                if (count == 0)
                {
                    break;
                }

                dropped += count;
            }
        }
        catch (Exception e) when (e is SocketException or ObjectDisposedException)
        {
            // The program has gone.
        }
        finally
        {
            RemoteBuffers.Return(rest, clear: true);
        }
    }

    // Of two calls on a socket the second returns while the first is still closing it. Whoever closes one here may be waited for
    // because of its port, so he waits for the other.
    private static void Dispose(Socket socket)
    {
        lock (socket)
        {
            socket.Dispose();
        }
    }

    private static bool IsUnix(Socket socket) => socket.AddressFamily == AddressFamily.Unix;
}
