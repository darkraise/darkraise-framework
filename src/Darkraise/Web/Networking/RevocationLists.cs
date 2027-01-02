using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

namespace Darkraise.Web.Networking;

/// <summary>
/// Looks up certificates in the lists of revoked ones that their authorities sign. A list is read once for all of its authority's
/// certificates and kept for hours; whoever needs it waits for a short while, and goes on without it when it is not there by then.
/// Every member may be called from any thread.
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
    private readonly Dictionary<Place, Kept> _lists = [];
    private readonly SharedPlaces _reads = new(MaxReads, MaxReads, 0);

    /// <summary>Gets whether a certificate is known to be revoked.</summary>
    /// <param name="chain">The certificate, followed by those of its authorities up to the root. The system has to trust it.</param>
    /// <param name="cancellationToken">Ends the wait, and not the reading.</param>
    /// <returns>Whether one of the chain is in the list of its authority; false as well when that cannot be said in time.</returns>
    public async Task<bool> HasRevokedAsync(IReadOnlyList<X509Certificate2> chain, CancellationToken cancellationToken)
    {
        var looked = new List<(Kept List, ReadOnlyMemory<byte> Serial)>();
        for (int i = 0; i < chain.Count - 1; i++)
            if (RevocationList.PlaceOf(chain[i]) is { } address && Find(address, chain[i + 1]) is { } list)
                looked.Add((list, chain[i].SerialNumberBytes));
        await Task.WhenAll(looked.Select(static one => one.List.Settled)).WaitAsync(cancellationToken).ConfigureAwait(false);
        return looked.Exists(static one => one.List.Result?.Contains(one.Serial.Span) == true);
    }

    private Kept? Find(string address, X509Certificate2 issuer)
    {
        var place = new Place(address, issuer.GetCertHashString(HashAlgorithmName.SHA256));
        DateTimeOffset now = clock.GetUtcNow();
        lock (_gate)
        {
            if (_lists.TryGetValue(place, out Kept? kept) && !IsOld(kept, now))
                return kept;
            _lists.Remove(place);
            while (_lists.Count >= MaxLists || _lists.Values.Sum(static one => one.Result?.Count ?? 0) > MaxSerials)
            {
                var ended = _lists.Where(static one => one.Value.Reading.IsCompleted).ToArray();
                if (ended.Length == 0)
                    return null;
                _lists.Remove(ended.MinBy(static one => one.Value.Since).Key);
            }
            byte[] authority = issuer.RawData;
            Task<RevocationList?> reading = Task.Run(() => ReadAsync(address, authority));
            return _lists[place] = new Kept(reading, Task.WhenAny(reading, Task.Delay(Patience, clock)), now);
        }
    }

    private static bool IsOld(Kept list, DateTimeOffset now) =>
        list.Reading.IsCompleted
        && (list.Result is { } known ? now >= known.Ends || now - list.Since >= Lifetime : now - list.Since >= RetryTime);

    private async Task<RevocationList?> ReadAsync(string address, byte[] authority)
    {
        using IDisposable place = await _reads.EnterAsync(null, CancellationToken.None).ConfigureAwait(false);
        try
        {
            using var limit = new CancellationTokenSource(ReadTimeout, clock);
            if (await read(address, limit.Token).ConfigureAwait(false) is not { } bytes)
                return null;
            using X509Certificate2 issuer = X509CertificateLoader.LoadCertificate(authority);
            return RevocationList.Read(bytes, issuer, clock.GetUtcNow());
        }
        catch (OperationCanceledException)
        {
            return null;
        }
    }

    private readonly record struct Place(string Address, string Authority);

    private sealed record Kept(Task<RevocationList?> Reading, Task Settled, DateTimeOffset Since)
    {
        public RevocationList? Result => Reading.IsCompletedSuccessfully ? Reading.Result : null;
    }
}
