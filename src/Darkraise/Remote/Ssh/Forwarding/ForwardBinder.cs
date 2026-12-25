using System.Diagnostics.CodeAnalysis;
using System.Net;
using System.Net.Sockets;

namespace Darkraise.Remote.Ssh.Forwarding;

// Makes the sockets with which a forward listens on this machine. What the system refuses comes out as it reported it, and
// nothing listens then.
[Experimental("DRREMOTE001")]
internal static class ForwardBinder
{
    // How many programs may wait to be taken.
    private const int Backlog = 128;

    // How often a port is asked for that is free on every address.
    private const int MaxTries = 10;

    // The addresses that a host stands for: those of loopback for "localhost" and all for "*", as SshForwardAddress has them, a
    // literal itself, and for a name every address it has.
    public static async Task<IPAddress[]> ResolveAsync(
        string host,
        Func<string, CancellationToken, Task<IPAddress[]>> lookUp,
        CancellationToken cancellationToken
    )
    {
        switch (host)
        {
            case "localhost":
                return [IPAddress.Loopback, IPAddress.IPv6Loopback];
            case "*":
                return [IPAddress.Any, IPAddress.IPv6Any];
        }

        if (new RemoteEndpoint(host, IPEndPoint.MaxPort).Address is { } literal)
        {
            return [Plain(literal)];
        }

        IPAddress[] addresses = await lookUp(host, cancellationToken).ConfigureAwait(false);
        return [.. addresses.Select(Plain).Distinct()];
    }

    // One socket for each address, all on the same port. An address that this machine does not have is left out, unless it has
    // none of them. A port that is in use on one of them fails them all: a program that connects over the other family would
    // reach a stranger. With port 0 the system chooses the first one's, and the others follow it.
    public static List<Socket> Listen(IPAddress[] addresses, int port)
    {
        for (int tries = 1; ; tries++)
        {
            var listeners = new List<Socket>(addresses.Length);
            try
            {
                SocketException missing = new((int)SocketError.AddressNotAvailable);
                foreach (IPAddress address in addresses)
                {
                    int wanted = listeners.Count == 0 ? port : PortOf(listeners[0]);
                    try
                    {
                        listeners.Add(Listen(new IPEndPoint(address, wanted)));
                    }
                    catch (SocketException e) when (IsMissing(e.SocketErrorCode))
                    {
                        missing = e;
                    }
                }

                return listeners.Count > 0 ? listeners : throw missing;
            }
            catch (SocketException e)
            {
                bool wasChosen = port == 0 && listeners.Count > 0;
                foreach (Socket listener in listeners)
                {
                    listener.Dispose();
                }

                // Windows says AccessDenied for a port that it keeps for itself.
                bool isTaken = e.SocketErrorCode is SocketError.AddressAlreadyInUse or SocketError.AccessDenied;
                if (!wasChosen || !isTaken || tries == MaxTries)
                {
                    throw;
                }
            }
        }
    }

    // A Unix socket, for this user alone where the system has file modes. Nobody slips in before the mode is set: until the
    // socket listens, a connect is refused. On Windows the access list of the directory decides. Disposing the socket deletes
    // its file.
    public static Socket Listen(string path, bool replacesFile)
    {
        var endPoint = new UnixDomainSocketEndPoint(path);
        if (replacesFile)
        {
            File.Delete(path);
        }

        var listener = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
        try
        {
            listener.Bind(endPoint);
            if (!OperatingSystem.IsWindows())
            {
                File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite);
            }

            listener.Listen(Backlog);
            return listener;
        }
        catch
        {
            listener.Dispose();
            throw;
        }
    }

    public static int PortOf(Socket listener) => ((IPEndPoint)listener.LocalEndPoint!).Port;

    private static Socket Listen(IPEndPoint endPoint)
    {
        var listener = new Socket(endPoint.AddressFamily, SocketType.Stream, ProtocolType.Tcp);
        try
        {
            if (endPoint.AddressFamily == AddressFamily.InterNetworkV6)
            {
                listener.DualMode = false;
            }

            // Without it a program of another user of Windows could take the port over.
            listener.ExclusiveAddressUse = true;
            listener.Bind(endPoint);
            listener.Listen(Backlog);
            return listener;
        }
        catch
        {
            listener.Dispose();
            throw;
        }
    }

    // An IPv4 address in IPv6 form is no address for a socket that takes IPv6 alone.
    private static IPAddress Plain(IPAddress address) => address.IsIPv4MappedToIPv6 ? address.MapToIPv4() : address;

    // No interface has the address, or the system does not have the family at all.
    private static bool IsMissing(SocketError error) =>
        error
            is SocketError.AddressNotAvailable
                or SocketError.AddressFamilyNotSupported
                or SocketError.ProtocolFamilyNotSupported
                or SocketError.ProtocolNotSupported;
}
