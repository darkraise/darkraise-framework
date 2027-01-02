using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Security.Cryptography;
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

    // Whether the user, or who cares for the computer, has added an authority to those that the system came with.
    public Func<X509Certificate2, bool> IsAddedAuthority { get; init; } = IsAdded;

    // A certificate that is taken though the system does not trust it. Null outside of tests.
    public Func<X509Certificate2, bool>? Trusts { get; init; }

    // Null for the system's.
    public IWebProxy? Proxy { get; init; }

    // What answers in place of every server, so that no connection is opened. Null outside of tests and replays.
    public Func<HttpMessageHandler>? Transport { get; init; }

    // Windows has the authorities that Microsoft names in a store of their own, but for Microsoft's. Elsewhere there is the
    // user's store alone to ask.
    private static bool IsAdded(X509Certificate2 root) =>
        OperatingSystem.IsWindows()
            ? IsAddedToWindows(IsIn(StoreName.AuthRoot, StoreLocation.LocalMachine, root), root.Subject)
            : IsIn(StoreName.Root, StoreLocation.CurrentUser, root) == true;

    // An authority of which nothing is known is not taken for the user's: its certificates are checked.
    internal static bool IsAddedToWindows(bool? isNamed, string subject) =>
        isNamed == false && !subject.Contains("O=Microsoft Corporation", StringComparison.Ordinal);

    // Null when the store cannot be read.
    private static bool? IsIn(StoreName name, StoreLocation location, X509Certificate2 root)
    {
        try
        {
            using var store = new X509Store(name, location);
            store.Open(OpenFlags.ReadOnly | OpenFlags.OpenExistingOnly);
            X509Certificate2Collection all = store.Certificates;
            bool isIn = all.Contains(root);
            foreach (X509Certificate2 one in all)
                one.Dispose();
            return isIn;
        }
        catch (Exception e) when (e is CryptographicException or PlatformNotSupportedException)
        {
            return null;
        }
    }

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
