using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;

namespace Darkraise.Web.Networking;

/// <summary>On which side of the line that a page of the internet does not cross a connection may end.</summary>
internal enum NetworkSide
{
    Internet,
    LocalNetwork,

    // For a proxy, which the user has set.
    Either,
}

/// <summary>Finds a server's addresses and connects to one of them, on the side that is asked for.</summary>
internal sealed class PageDialer(PageNetworkSeams seams, TimeSpan timeout)
{
    private const int MaxAddresses = 16;
    private const int MaxLookups = 32;
    private const int LookupsPerSite = 8;
    private const int LookupsOfUser = 8;
    private const int MaxKnownNames = 256;

    // Before the next address is tried beside one that has not answered (RFC 8305).
    private static readonly TimeSpan HeadStart = TimeSpan.FromMilliseconds(250);
    private static readonly TimeSpan NameTimeout = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan NameLifetime = TimeSpan.FromMinutes(1);
    private static readonly TimeSpan OwnLifetime = TimeSpan.FromSeconds(10);

    // A lookup holds a thread of the pool on some systems, however long the name server is silent.
    private readonly SharedPlaces _lookups = new(MaxLookups, LookupsPerSite, LookupsOfUser);
    private readonly Dictionary<string, (NamedPlace Place, long Since)> _names = [];
    private OwnAddresses? _own;

    /// <summary>What a name says about its server when a proxy connects to it, and this computer does not see where.</summary>
    /// <param name="MayBeLocal">Whether the name or any of its addresses is of the local network.</param>
    /// <param name="IsLocal">
    /// Whether the name says so by itself. The proxy may find another server under a name than this computer does, and a page of
    /// the internet must not pass for a local one by that.
    /// </param>
    public readonly record struct NamedPlace(bool MayBeLocal, bool IsLocal);

    /// <summary>Connects to a server.</summary>
    /// <param name="host">The server's name, or its address.</param>
    /// <param name="port">Its port.</param>
    /// <param name="side">The side its address must be on.</param>
    /// <param name="site">The site whose page asks; null for the user.</param>
    /// <param name="cancellationToken">Ends it.</param>
    /// <exception cref="PageNetworkException">There is no connection.</exception>
    public async Task<Stream> DialAsync(
        string host,
        int port,
        NetworkSide side,
        string? site,
        CancellationToken cancellationToken
    )
    {
        using var limit = new CancellationTokenSource(Timeout.InfiniteTimeSpan, seams.Time);
        using var either = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, limit.Token);
        IPAddress[] found = [];
        IPAddress[] addresses = [];
        try
        {
            found = await ResolveAsync(host, site, limit, timeout, either.Token).ConfigureAwait(false);
            addresses =
                side == NetworkSide.Either
                    ? found
                    : [.. found.Where(address => IsLocal(address) == (side == NetworkSide.LocalNetwork))];
            if (addresses.Length > 0)
                return await RaceAsync(InTurn(addresses), port, either.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (limit.IsCancellationRequested && !cancellationToken.IsCancellationRequested)
        {
            throw Fault(PageFault.TimedOut(host));
        }
        catch (SocketException e)
        {
            throw Fault(
                e.SocketErrorCode == SocketError.TimedOut ? PageFault.TimedOut(host)
                : !addresses.All(IPAddress.IsLoopback) && !IsOnline() ? PageFault.Offline()
                : PageFault.Unreachable(host)
            );
        }
        throw Fault(
            found.Length == 0 ? PageFault.NotFound(host)
            : side == NetworkSide.Internet ? PageFault.RefusedLocal(host)
            : PageFault.Unreachable(host)
        );

        PageNetworkException Fault(PageNetworkException fault)
        {
            fault.HasOtherSide = addresses.Length < found.Length;
            return fault;
        }
    }

    /// <summary>Tells from a name alone whether its server is of the local network.</summary>
    /// <exception cref="PageNetworkException">It could not be looked up in time.</exception>
    public async Task<NamedPlace> PlaceAsync(string host, string? site, CancellationToken cancellationToken)
    {
        if (IPAddress.TryParse(host, out IPAddress? address))
        {
            bool isLocal = IsLocal(Plain(address));
            return new NamedPlace(isLocal, isLocal);
        }
        if (LocalNetwork.IsLocalhost(host) || LocalNetwork.IsIntranetName(host))
            return new NamedPlace(true, true);
        lock (_names)
            if (_names.TryGetValue(host, out var known) && seams.Time.GetElapsedTime(known.Since) < NameLifetime)
                return known.Place;
        var place = new NamedPlace(false, false);
        using var limit = new CancellationTokenSource(Timeout.InfiniteTimeSpan, seams.Time);
        using var either = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, limit.Token);
        try
        {
            IPAddress[] found = await ResolveAsync(host, site, limit, NameTimeout, either.Token).ConfigureAwait(false);
            place = new NamedPlace(found.Any(IsLocal), false);
        }
        // Behind a proxy a computer often finds no names at all.
        catch (PageNetworkException e) when (e.Failure is NetworkFailure.HostNotFound or NetworkFailure.Offline) { }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested) { }
        lock (_names)
        {
            if (_names.Count >= MaxKnownNames)
                _names.Clear();
            _names[host] = (place, seams.Time.GetTimestamp());
        }
        return place;
    }

    // The time in the queue for a lookup is not the server's, and has a limit of its own.
    private async Task<IPAddress[]> ResolveAsync(
        string host,
        string? site,
        CancellationTokenSource limit,
        TimeSpan patience,
        CancellationToken cancellationToken
    )
    {
        limit.CancelAfter(patience);
        if (IPAddress.TryParse(host, out IPAddress? address))
            return [Plain(address)];
        // As browsers do, whatever a name server says.
        if (LocalNetwork.IsLocalhost(host))
            return [IPAddress.Loopback, IPAddress.IPv6Loopback];
        IDisposable place;
        limit.CancelAfter(timeout);
        try
        {
            place = await _lookups.EnterAsync(site, cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (limit.IsCancellationRequested)
        {
            throw PageFault.TimedOut(host);
        }
        limit.CancelAfter(patience);
        Task<IPAddress[]> lookup = LookUpAsync(host, place, cancellationToken);
        try
        {
            IPAddress[] found = await lookup.WaitAsync(cancellationToken).ConfigureAwait(false);
            return [.. found.Select(Plain)];
        }
        // The last one is what the system says to a name that is too long to be one.
        catch (Exception e) when (e is SocketException or ArgumentException)
        {
            throw IsOnline() ? PageFault.NotFound(host) : PageFault.Offline();
        }
    }

    // Ends with the lookup itself, also when nobody waits for it any more.
    private async Task<IPAddress[]> LookUpAsync(string host, IDisposable place, CancellationToken cancellationToken)
    {
        using (place)
            return await seams.Resolve(host, cancellationToken).ConfigureAwait(false);
    }

    private bool IsLocal(IPAddress address) => LocalNetwork.Contains(address) || Own().Contains(address);

    private OwnAddresses Own()
    {
        if (_own is { } known && seams.Time.GetElapsedTime(known.Since) < OwnLifetime)
            return known;
        try
        {
            return _own = new OwnAddresses([.. seams.OwnAddresses().Select(Plain)], seams.Time.GetTimestamp());
        }
        catch (NetworkInformationException)
        {
            return _own = new OwnAddresses([], seams.Time.GetTimestamp());
        }
    }

    // The first address first, and then in turn one of each family: where one family leads nowhere, the other is next.
    private static List<IPAddress> InTurn(IPAddress[] addresses)
    {
        var first = new Queue<IPAddress>(addresses.Where(address => address.AddressFamily == addresses[0].AddressFamily));
        var second = new Queue<IPAddress>(addresses.Where(address => address.AddressFamily != addresses[0].AddressFamily));
        var turns = new List<IPAddress>();
        while (turns.Count < MaxAddresses && (first.Count > 0 || second.Count > 0))
        {
            if (first.TryDequeue(out IPAddress? address))
                turns.Add(address);
            if (second.TryDequeue(out address))
                turns.Add(address);
        }
        return turns;
    }

    private async Task<Stream> RaceAsync(List<IPAddress> addresses, int port, CancellationToken cancellationToken)
    {
        using var over = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        var running = new List<Task<Stream>>();
        SocketException? error = null;
        try
        {
            for (int next = 0; next < addresses.Count || running.Count > 0; )
            {
                if (next < addresses.Count)
                    running.Add(seams.Connect(new IPEndPoint(addresses[next++], port), over.Token));
                Task ended = Task.WhenAny(running);
                if (next < addresses.Count)
                    ended = Task.WhenAny(ended, Task.Delay(HeadStart, seams.Time, over.Token));
                await ended.ConfigureAwait(false);
                cancellationToken.ThrowIfCancellationRequested();
                if (running.Find(static attempt => attempt.IsCompletedSuccessfully) is { } first)
                {
                    running.Remove(first);
                    return await first.ConfigureAwait(false);
                }
                foreach (Task<Stream> attempt in running)
                    error = attempt.Exception?.InnerException as SocketException ?? error;
                running.RemoveAll(static attempt => attempt.IsCompleted);
            }
            throw error ?? new SocketException((int)SocketError.NotConnected);
        }
        finally
        {
            await over.CancelAsync().ConfigureAwait(false);
            foreach (Task<Stream> late in running)
                _ = DropAsync(late);
        }
    }

    private static async Task DropAsync(Task<Stream> late)
    {
        await ((Task)late).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        if (late.IsCompletedSuccessfully)
            await (await late.ConfigureAwait(false)).DisposeAsync().ConfigureAwait(false);
    }

    private static IPAddress Plain(IPAddress address) => address.IsIPv4MappedToIPv6 ? address.MapToIPv4() : address;

    // This computer has addresses of the internet too, and with IPv6 so has everything beside it, under one prefix of 64 bits.
    private sealed record OwnAddresses(IPAddress[] Addresses, long Since)
    {
        public bool Contains(IPAddress address) => Array.Exists(Addresses, own => own.Equals(address) || IsBeside(own, address));

        private static bool IsBeside(IPAddress own, IPAddress address) =>
            own.AddressFamily == AddressFamily.InterNetworkV6
            && address.AddressFamily == AddressFamily.InterNetworkV6
            && own.GetAddressBytes().AsSpan(0, 8).SequenceEqual(address.GetAddressBytes().AsSpan(0, 8));
    }

    private bool IsOnline()
    {
        try
        {
            return seams.IsOnline();
        }
        catch (NetworkInformationException)
        {
            return true;
        }
    }
}
