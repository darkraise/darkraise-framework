using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

namespace Darkraise.Web.Networking;

/// <summary>
/// Looks up certificates in the lists of revoked ones that their authorities sign. A list is read once for all of its authority's
/// certificates and read again after hours, while the old one still serves; whoever needs one that is not there waits for a short
/// while, and goes on without it. Every member may be called from any thread.
/// </summary>
/// <param name="read">Gets the bytes at an http address, a bounded number of them; null when they cannot be had.</param>
/// <param name="clock">The time.</param>
internal sealed class RevocationLists(Func<string, CancellationToken, Task<ReadOnlyMemory<byte>?>> read, TimeProvider clock)
{
    private const int MaxLists = 100;
    private const int MaxSerials = 2_000_000;
    private const int MaxReads = 4;

    // From the first who asks for the list: the connections that come after it while it is read wait for what is left.
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(2);

    private static readonly TimeSpan ReadTimeout = TimeSpan.FromMinutes(1);
    private static readonly TimeSpan Lifetime = TimeSpan.FromHours(12);
    private static readonly TimeSpan RetryTime = TimeSpan.FromMinutes(10);

    private readonly Lock _gate = new();
    private readonly Dictionary<(ListPlace Place, string Authority), Kept> _lists = [];
    private readonly SharedPlaces _reads = new(MaxReads, MaxReads, 0);

    /// <summary>Gets whether a certificate is known to be revoked.</summary>
    /// <param name="chain">The certificate, followed by those of its authorities up to the root. The system has to trust it.</param>
    /// <param name="cancellationToken">Ends the wait, and not the reading.</param>
    /// <returns>Whether one of the chain is in the list of its authority; false as well when that cannot be said in time.</returns>
    public async Task<bool> HasRevokedAsync(IReadOnlyList<X509Certificate2> chain, CancellationToken cancellationToken)
    {
        var looked = new List<(Kept List, ReadOnlyMemory<byte> Serial)>();
        for (int i = 0; i < chain.Count - 1; i++)
            if (RevocationList.PlaceOf(chain[i]) is { } place && Find(place, chain[i + 1]) is { } list)
                looked.Add((list, chain[i].SerialNumberBytes));
        await Task.WhenAll(looked.Select(static one => one.List.Settled)).WaitAsync(cancellationToken).ConfigureAwait(false);
        return looked.Exists(static one => one.List.List?.Contains(one.Serial.Span) == true);
    }

    private Kept? Find(ListPlace place, X509Certificate2 issuer)
    {
        var key = (place, issuer.GetCertHashString(HashAlgorithmName.SHA256));
        DateTimeOffset now = clock.GetUtcNow();
        lock (_gate)
        {
            if (_lists.TryGetValue(key, out Kept? old) && !IsOld(old, now))
                return old;
            while (
                _lists.Count - (old is null ? 0 : 1) >= MaxLists
                || _lists.Values.Sum(static one => one.List?.Count ?? 0) > MaxSerials
            )
            {
                var ended = _lists.Where(one => one.Value.Reading.IsCompleted && one.Value != old).ToArray();
                if (ended.Length == 0)
                    return old;
                _lists.Remove(ended.MinBy(static one => one.Value.Since).Key);
            }
            // Until the next one is there, the list holds for as long as its authority says.
            RevocationList? known = old?.List is { } list && now < list.Ends ? list : null;
            byte[] authority = issuer.RawData;
            return _lists[key] = new Kept(known, now, kept => ReadAsync(kept, place, authority), clock);
        }
    }

    private static bool IsOld(Kept kept, DateTimeOffset now) =>
        kept.Reading.IsCompleted
        && (
            now >= kept.List?.Ends
            || now - kept.Since >= (kept.Reading is { IsCompletedSuccessfully: true, Result: true } ? Lifetime : RetryTime)
        );

    private async Task<bool> ReadAsync(Kept kept, ListPlace place, byte[] authority)
    {
        using IDisposable turn = await _reads.EnterAsync(null, CancellationToken.None).ConfigureAwait(false);
        try
        {
            using var limit = new CancellationTokenSource(ReadTimeout, clock);
            if (await read(place.Address, limit.Token).ConfigureAwait(false) is not { } bytes)
                return false;
            using X509Certificate2 issuer = X509CertificateLoader.LoadCertificate(authority);
            if (RevocationList.Read(bytes, issuer, place, clock.GetUtcNow()) is not { } list)
                return false;
            kept.List = list;
            return true;
        }
        catch (OperationCanceledException)
        {
            return false;
        }
    }

    private sealed class Kept
    {
        private volatile RevocationList? _list;

        public Kept(RevocationList? known, DateTimeOffset since, Func<Kept, Task<bool>> read, TimeProvider clock)
        {
            (_list, Since) = (known, since);
            Reading = Task.Run(() => read(this));
            Settled = known is null ? SettleAsync(clock) : Task.CompletedTask;
        }

        public DateTimeOffset Since { get; }

        /// <summary>Gets the reading; whether it gave a list.</summary>
        public Task<bool> Reading { get; }

        /// <summary>Gets what whoever needs the list waits for.</summary>
        public Task Settled { get; }

        /// <summary>Gets or sets the list that holds; null for none.</summary>
        public RevocationList? List
        {
            get => _list;
            set => _list = value;
        }

        private async Task SettleAsync(TimeProvider clock) =>
            await ((Task)Reading.WaitAsync(Patience, clock)).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
    }
}
