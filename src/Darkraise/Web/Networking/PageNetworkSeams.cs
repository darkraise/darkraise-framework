using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Security.Cryptography.X509Certificates;

namespace Darkraise.Web.Networking;

/// <summary>What <see cref="HttpPageNetwork"/> asks the system for, so that a test can answer instead.</summary>
internal sealed class PageNetworkSeams
{
    public TimeProvider Time { get; init; } = TimeProvider.System;

    public Func<string, CancellationToken, Task<IPAddress[]>> Resolve { get; init; } =
        static (host, token) => Dns.GetHostAddressesAsync(host, token);

    public Func<IPEndPoint, CancellationToken, Task<Stream>> Connect { get; init; } = ConnectAsync;

    public Func<bool> IsOnline { get; init; } = static () => NetworkInterface.GetIsNetworkAvailable();

    // This computer's own addresses, in the internet's ranges too.
    public Func<IEnumerable<IPAddress>> OwnAddresses { get; init; } =
        static () =>
            NetworkInterface
                .GetAllNetworkInterfaces()
                .SelectMany(static one => one.GetIPProperties().UnicastAddresses)
                .Select(static one => one.Address);

    // The authorities that are trusted in place of the system's. Null outside of tests.
    public X509Certificate2Collection? Authorities { get; init; }

    // A certificate that is taken though the system does not trust it. Null outside of tests.
    public Func<X509Certificate2, bool>? Trusts { get; init; }

    // Null for the system's.
    public IWebProxy? Proxy { get; init; }

    // What answers in place of every server, so that no connection is opened. Null outside of tests and replays.
    public Func<HttpMessageHandler>? Transport { get; init; }

    public static async Task<Stream> ConnectAsync(IPEndPoint server, CancellationToken cancellationToken)
    {
        var socket = new Socket(server.AddressFamily, SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
        try
        {
            await socket.ConnectAsync(server, cancellationToken).ConfigureAwait(false);
            return new NetworkStream(socket, ownsSocket: true);
        }
        catch
        {
            socket.Dispose();
            throw;
        }
    }
}
