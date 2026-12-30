using System.Diagnostics.CodeAnalysis;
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
[SuppressMessage("Design", "CA1001", Justification = "A semaphore nobody takes a wait handle of holds nothing.")]
internal sealed class PageDialer(PageNetworkSeams seams, TimeSpan timeout)
{
    private const int MaxAddresses = 16;
    private const int MaxLookups = 32;
    private const int MaxKnownNames = 256;

    // Before the next address is tried beside one that has not answered (RFC 8305).
    private static readonly TimeSpan HeadStart = TimeSpan.FromMilliseconds(250);
    private static readonly TimeSpan NameTimeout = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan NameLifetime = TimeSpan.FromMinutes(1);

    // A lookup holds a thread of the pool on some systems, however long the name server is silent.
    private readonly SemaphoreSlim _lookups = new(MaxLookups);
    private readonly Dictionary<string, (NamedPlace Place, long Since)> _names = [];

    /// <summary>What a name says about its server when a proxy connects to it, and this computer does not see where.</summary>
    /// <param name="MayBeLocal">Whether any of its addresses is of the local network.</param>
    /// <param name="IsLocal">Whether all of them are.</param>
    public readonly record struct NamedPlace(bool MayBeLocal, bool IsLocal);

    /// <summary>Connects to a server.</summary>
    /// <exception cref="PageNetworkException">There is no connection.</exception>
    public async Task<Stream> DialAsync(string host, int port, NetworkSide side, CancellationToken cancellationToken)
    {
        using var limit = new CancellationTokenSource(timeout, seams.Time);
        using var either = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, limit.Token);
        IPAddress[] found = [];
        IPAddress[] addresses = [];
        try
        {
            found = await ResolveAsync(host, either.Token).ConfigureAwait(false);
            addresses =
                side == NetworkSide.Either
                    ? found
                    : [.. found.Where(address => LocalNetwork.Contains(address) == (side == NetworkSide.LocalNetwork))];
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
    public async Task<NamedPlace> PlaceAsync(string host, CancellationToken cancellationToken)
    {
        if (LocalNetwork.IsLocalhost(host))
            return new NamedPlace(true, true);
        lock (_names)
            if (_names.TryGetValue(host, out var known) && seams.Time.GetElapsedTime(known.Since) < NameLifetime)
                return known.Place;
        NamedPlace place;
        using var limit = new CancellationTokenSource(NameTimeout, seams.Time);
        using var either = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, limit.Token);
        try
        {
            IPAddress[] found = await ResolveAsync(host, either.Token).ConfigureAwait(false);
            place = new NamedPlace(found.Any(LocalNetwork.Contains), found.All(LocalNetwork.Contains));
        }
        catch (Exception e)
            when (e is PageNetworkException or OperationCanceledException && !cancellationToken.IsCancellationRequested)
        {
            // Behind a proxy a computer often finds no names at all. One without a dot is nobody's on the internet.
            bool isIntranet = !host.Contains('.');
            place = new NamedPlace(isIntranet, isIntranet);
        }
        lock (_names)
        {
            if (_names.Count >= MaxKnownNames)
                _names.Clear();
            _names[host] = (place, seams.Time.GetTimestamp());
        }
        return place;
    }

    private async Task<IPAddress[]> ResolveAsync(string host, CancellationToken cancellationToken)
    {
        if (IPAddress.TryParse(host, out IPAddress? address))
            return [Plain(address)];
        await _lookups.WaitAsync(cancellationToken).ConfigureAwait(false);
        Task<IPAddress[]> lookup = LookUpAsync(host, cancellationToken);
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
    private async Task<IPAddress[]> LookUpAsync(string host, CancellationToken cancellationToken)
    {
        try
        {
            return await seams.Resolve(host, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _lookups.Release();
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
