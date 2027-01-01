using Darkraise.Web.Bindings;

namespace Darkraise.Web.Networking;

/// <summary>
/// The answers to GET requests that a network keeps in memory, as a private cache does (RFC 9111). An answer past its time is
/// never used in <see cref="NetworkCacheMode.Default"/> without the server's word, which is all that <c>must-revalidate</c>
/// asks for. Every member may be called from any thread.
/// </summary>
/// <param name="clock">The clock.</param>
/// <param name="maxBytes">The most bytes in all, headers included.</param>
/// <param name="maxAnswerBytes">The most bytes of one body.</param>
/// <param name="maxHeaderBytes">The most bytes of one answer's headers, where the answers to later checks add to them.</param>
internal sealed class AnswerCache(
    TimeProvider clock,
    long maxBytes = 64L << 20,
    int maxAnswerBytes = 8 << 20,
    int maxHeaderBytes = 300 << 10
)
{
    // What one server can make a lookup walk through.
    private const int MaxVariants = 8;
    private const int MaxVaryNames = 32;

    // The objects around an answer.
    private const int Overhead = 1024;

    // §3.2, and what says how the body was sent.
    private static readonly HashSet<string> NotRefreshed = new(StringComparer.OrdinalIgnoreCase)
    {
        "Connection",
        "Content-Encoding",
        "Content-Length",
        "Content-Range",
        "Content-Type",
        "Keep-Alive",
        "Proxy-Authenticate",
        "Proxy-Authentication-Info",
        "Proxy-Connection",
        "Set-Cookie",
        "TE",
        "Trailer",
        "Transfer-Encoding",
        "Upgrade",
    };

    private readonly Lock _gate = new();
    private readonly Dictionary<string, List<KeptAnswer>> _answers = new(StringComparer.Ordinal);

    // The least used first.
    private readonly LinkedList<KeptAnswer> _uses = new();
    private long _size;

    // How often the answers of an address were forgotten, for each of 256 parts of all addresses.
    private readonly long[] _changes = new long[256];

    /// <summary>
    /// Gets whose cache a request uses: that of the site in the window. Without this split a site could find out by the time
    /// an answer takes what the user has seen on another. A request without cookies has one of its own: what a server showed
    /// a signed-in user is no answer to it.
    /// </summary>
    /// <param name="request">The request.</param>
    /// <param name="address">The address that this step of the request goes to.</param>
    /// <param name="usesCookies">Whether cookies go along with this step.</param>
    /// <returns>The key of the site's cache; for the page of the window its own site's.</returns>
    public static string PartitionOf(NetworkRequest request, string address, bool usesCookies)
    {
        NetworkInitiator? page = request.Destination == NetworkDestination.Document ? null : request.Initiator;
        string site = PartOf(page?.TopLevel ?? WebOrigin.Of(address));
        // A frame of another site has a part of its own for each site: one could else find out what the page in the window or
        // the frame beside it has kept.
        if (page is not null && (page.IsBelowOtherSite || !WebSite.AreSame(page.Origin, page.TopLevel)))
            site += " in a frame of " + PartOf(page.Origin);
        return usesCookies ? site : $"{site} without cookies";

        // A page in a sandbox shares with no other one, nor with itself when it is loaded again.
        static string PartOf(WebOrigin origin) => origin.IsOpaque ? $"opaque {origin.OpaqueId}" : WebSite.Of(origin);
    }

    /// <summary>Notes the time before a request is sent, to give with its answer.</summary>
    /// <param name="address">The request's address.</param>
    /// <returns>The time.</returns>
    public CacheMoment Begin(string address)
    {
        lock (_gate)
            return new CacheMoment(clock.GetUtcNow(), ChangesOf(KeyOf(address)));
    }

    /// <summary>Forgets every answer, those that are on their way included.</summary>
    public void Clear()
    {
        lock (_gate)
        {
            _answers.Clear();
            _uses.Clear();
            _size = 0;
            for (int i = 0; i < _changes.Length; i++)
                _changes[i]++;
        }
    }

    /// <summary>Looks for the answer to a request.</summary>
    /// <param name="request">The request.</param>
    /// <param name="mode">How a kept answer may be used.</param>
    /// <returns>What is kept; null when the server is to be asked as if nothing was.</returns>
    public CacheHit? Find(CacheRequest request, NetworkCacheMode mode)
    {
        CacheControl wish = CacheControl.Of(request.Headers);
        if (mode is NetworkCacheMode.Reload or NetworkCacheMode.NoStore || wish.NoStore || HasOwnConditions(request))
            return null;
        string address = KeyOf(request.Address);
        DateTimeOffset now = clock.GetUtcNow();
        lock (_gate)
        {
            if (Match(request, address) is not { } kept)
                return null;
            _uses.Remove(kept.Place!);
            _uses.AddLast(kept.Place!);
            bool holds = mode switch
            {
                NetworkCacheMode.PreferKept or NetworkCacheMode.OnlyKept => true,
                // Over http anybody on the way could make an answer last (RFC 8246 §3).
                NetworkCacheMode.Revalidate => kept.Age.IsImmutable
                    && kept.Age.IsFresh(now)
                    && address.StartsWith("https:", StringComparison.Ordinal),
                _ => kept.Age.IsFresh(now) && !wish.NoCache && !(wish.MaxAge <= kept.Age.At(now)),
            };
            return holds || kept.Conditions.Count > 0 ? new CacheHit(kept, !holds) : null;
        }
    }

    /// <summary>
    /// Takes a new answer, of any status but 304. It is kept once its body has been read to the end, if it may be kept; the
    /// one before it goes at once.
    /// </summary>
    /// <param name="request">The request.</param>
    /// <param name="answer">The answer, whose headers have just come. It is not used any more but through the result.</param>
    /// <param name="asked">What <see cref="Begin"/> gave before the request was sent.</param>
    /// <returns>The answer to give on, which owns the other.</returns>
    public NetworkResponse Keep(CacheRequest request, NetworkResponse answer, CacheMoment asked)
    {
        if (answer.Failure != NetworkFailure.None)
            return answer;
        string address = KeyOf(request.Address);
        // One that failed on the server's side says nothing about the one before it.
        if (answer.Status < 500)
            lock (_gate)
                if (Match(request, address) is { } old)
                    Remove(old);
        CacheControl control = CacheControl.Of(answer.Headers);
        if (
            !MayKeep(request, answer, control)
            || answer.Length > maxAnswerBytes
            || VaryOf(request, answer.Headers) is not { } vary
        )
            return answer;
        AnswerAge age = AnswerAge.Of(control, answer.Headers, IsKnown(answer.Status), asked.Time, clock.GetUtcNow());
        var body = new KeptBody(
            answer.Body,
            maxAnswerBytes,
            answer.Length,
            bytes =>
            {
                if (answer.Length is { } length && length != bytes.Length)
                    return;
                Store(
                    Create(
                        request.Partition,
                        address,
                        vary,
                        answer.Status,
                        answer.StatusText,
                        answer.Headers,
                        answer.MediaType,
                        answer.Charset,
                        (answer.IsLocalNetwork, answer.MayBeLocal),
                        bytes,
                        age
                    ),
                    asked
                );
            }
        );
        return new NetworkResponse(answer.Address, answer.Status, body, answer)
        {
            StatusText = answer.StatusText,
            Headers = answer.Headers,
            MediaType = answer.MediaType,
            Charset = answer.Charset,
            Length = answer.Length,
            Method = answer.Method,
            IsLocalNetwork = answer.IsLocalNetwork,
            MayBeLocal = answer.MayBeLocal,
            HasLeftOrigin = answer.HasLeftOrigin,
            LimitBody = answer.LimitBody,
        };
    }

    /// <summary>Takes a 304: the kept answer holds, with the headers of the 304 in place of its own.</summary>
    /// <param name="request">The request, without the conditions.</param>
    /// <param name="kept">The answer that <see cref="Find"/> gave.</param>
    /// <param name="headers">The headers of the 304.</param>
    /// <param name="asked">What <see cref="Begin"/> gave before the request was sent.</param>
    /// <returns>The answer to use now.</returns>
    public KeptAnswer Refresh(CacheRequest request, KeptAnswer kept, IReadOnlyList<NetworkHeader> headers, CacheMoment asked)
    {
        NetworkHeader[] newer = [.. headers.Where(header => !NotRefreshed.Contains(header.Name))];
        var names = newer.Select(header => header.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        // These tell of the message they came with: a 304 without them was made now.
        names.Add("Age");
        names.Add("Date");
        IReadOnlyList<NetworkHeader> merged = [.. kept.Headers.Where(header => !names.Contains(header.Name)), .. newer];
        // Each check could add some more. With its old headers the answer is as old as it was, and is asked about again.
        if (merged.Sum(header => (long)header.Name.Length + header.Value.Length) > maxHeaderBytes)
            merged = kept.Headers;
        CacheControl control = CacheControl.Of(merged);
        IReadOnlyList<NetworkHeader>? vary = VaryOf(request, merged);
        KeptAnswer refreshed = Create(
            kept.Partition,
            kept.Address,
            vary ?? kept.Vary,
            kept.Status,
            kept.StatusText,
            merged,
            kept.MediaType,
            kept.Charset,
            (kept.IsLocalNetwork, kept.MayBeLocal),
            kept.Body,
            AnswerAge.Of(control, merged, IsKnown(kept.Status), asked.Time, clock.GetUtcNow())
        );
        lock (_gate)
        {
            Remove(kept);
            if (vary is not null && !control.NoStore)
                Store(refreshed, asked);
        }
        return refreshed;
    }

    /// <summary>
    /// Forgets what a request may have changed (§4.4): the answers of its address, and of those of the same origin that its
    /// answer names. A method that changes nothing, or an answer that says that nothing was done, forgets nothing.
    /// </summary>
    /// <param name="method">The method, in upper case.</param>
    /// <param name="address">The address.</param>
    /// <param name="status">The answer's status.</param>
    /// <param name="headers">The answer's headers.</param>
    public void Invalidate(string method, string address, int status, IReadOnlyList<NetworkHeader> headers)
    {
        if (method is "GET" or "HEAD" or "OPTIONS" or "TRACE" || status is < 200 or >= 400)
            return;
        Forget(KeyOf(address));
        if (WebAddress.Parse(address, null) is not { } basis)
            return;
        foreach (string name in (string[])["Location", "Content-Location"])
            if (
                AnswerAge.Value(headers, name) is { } named
                && WebAddress.Parse(named, basis) is { } other
                && other.Origin == basis.Origin
            )
                Forget(KeyOf(other.ToString()));
    }

    private static string KeyOf(string address) =>
        WebAddress.Parse(address, null) is { } parsed ? (parsed with { Fragment = null }).ToString() : address;

    private static bool MayKeep(CacheRequest request, NetworkResponse answer, CacheControl control) =>
        !control.NoStore
        && !HasOwnConditions(request)
        && !CacheControl.Of(request.Headers).NoStore
        && answer.Status is >= 200 and not 206 and not 304
        && (IsKnown(answer.Status) || control.MaxAge is not null || answer.Header("Expires") is not null);

    // The statuses that may be kept without a lifetime (RFC 9110 §15.1).
    private static bool IsKnown(int status) =>
        status is 200 or 203 or 204 or 300 or 301 or 308 or 404 or 405 or 410 or 414 or 501;

    // A script that asks for a part, or whether what it has still holds, wants the server's own answer.
    private static bool HasOwnConditions(CacheRequest request) =>
        request.Headers.Any(header =>
            header.Name.Equals("Range", StringComparison.OrdinalIgnoreCase)
            || header.Name.Equals("If-None-Match", StringComparison.OrdinalIgnoreCase)
            || header.Name.Equals("If-Modified-Since", StringComparison.OrdinalIgnoreCase)
            || header.Name.Equals("If-Match", StringComparison.OrdinalIgnoreCase)
            || header.Name.Equals("If-Unmodified-Since", StringComparison.OrdinalIgnoreCase)
            || header.Name.Equals("If-Range", StringComparison.OrdinalIgnoreCase)
        );

    // The request's headers that the answer depends on, with their values; null when no other request can match them.
    private static List<NetworkHeader>? VaryOf(CacheRequest request, IReadOnlyList<NetworkHeader> headers)
    {
        // What one sign-in was shown is not for another, also where the server forgets to say so.
        var vary = new List<NetworkHeader> { new("Authorization", ValuesOf(request.Headers, "Authorization")) };
        foreach (NetworkHeader header in headers)
        {
            if (!header.Name.Equals("Vary", StringComparison.OrdinalIgnoreCase))
                continue;
            foreach (Range range in header.Value.AsSpan().Split(','))
            {
                string name = header.Value.AsSpan()[range].Trim(" \t").ToString();
                if (name == "*" || vary.Count == MaxVaryNames)
                    return null;
                if (name.Length > 0)
                    vary.Add(new NetworkHeader(name, ValuesOf(request.Headers, name)));
            }
        }
        return vary;
    }

    private static string ValuesOf(IReadOnlyList<NetworkHeader> headers, string name) =>
        string.Join(
            ',',
            headers
                .Where(header => header.Name.Equals(name, StringComparison.OrdinalIgnoreCase))
                .Select(header => header.Value.Trim())
        );

    private static KeptAnswer Create(
        string partition,
        string address,
        IReadOnlyList<NetworkHeader> vary,
        int status,
        string statusText,
        IReadOnlyList<NetworkHeader> headers,
        string? mediaType,
        string? charset,
        (bool IsLocal, bool MayBeLocal) side,
        byte[] body,
        AnswerAge age
    )
    {
        var conditions = new List<NetworkHeader>(2);
        if (AnswerAge.Value(headers, "ETag") is { Length: > 0 } tag)
            conditions.Add(new NetworkHeader("If-None-Match", tag));
        if (AnswerAge.Value(headers, "Last-Modified") is { Length: > 0 } changed)
            conditions.Add(new NetworkHeader("If-Modified-Since", changed));
        long text = 2L * (partition.Length + address.Length);
        foreach (NetworkHeader header in headers.Concat(vary))
            text += 64 + 2L * (header.Name.Length + header.Value.Length);
        return new KeptAnswer(partition, address)
        {
            Vary = vary,
            Status = status,
            StatusText = statusText,
            Headers = headers,
            MediaType = mediaType,
            Charset = charset,
            IsLocalNetwork = side.IsLocal,
            MayBeLocal = side.MayBeLocal,
            Body = body,
            Age = age,
            Conditions = conditions,
            Size = body.Length + text + Overhead,
        };
    }

    private KeptAnswer? Match(CacheRequest request, string address) =>
        _answers.TryGetValue(address, out List<KeptAnswer>? answers)
            ? answers.Find(kept =>
                kept.Partition == request.Partition
                && kept.Vary.All(header => ValuesOf(request.Headers, header.Name) == header.Value)
            )
            : null;

    private void Store(KeptAnswer answer, CacheMoment asked)
    {
        lock (_gate)
        {
            // What the server said before the address was changed is not what it says now.
            if (ChangesOf(answer.Address) != asked.Changes)
                return;
            if (!_answers.TryGetValue(answer.Address, out List<KeptAnswer>? answers))
                _answers[answer.Address] = answers = [];
            else
            {
                KeptAnswer[] own = [.. answers.Where(kept => kept.Partition == answer.Partition)];
                // Two requests for the same can be on their way at once.
                if (Array.Find(own, kept => kept.Vary.SequenceEqual(answer.Vary)) is { } same)
                    Remove(same);
                else if (own.Length >= MaxVariants)
                    Remove(own[0]);
                _answers[answer.Address] = answers;
            }
            answers.Add(answer);
            answer.Place = _uses.AddLast(answer);
            _size += answer.Size;
            while (_size > maxBytes)
                Remove(_uses.First!.Value);
        }
    }

    // One that is gone already is left as it is.
    private void Remove(KeptAnswer answer)
    {
        if (answer.Place is not { } place)
            return;
        answer.Place = null;
        _uses.Remove(place);
        _size -= answer.Size;
        List<KeptAnswer> answers = _answers[answer.Address];
        answers.Remove(answer);
        if (answers.Count == 0)
            _answers.Remove(answer.Address);
    }

    private void Forget(string address)
    {
        lock (_gate)
        {
            ChangesOf(address)++;
            if (_answers.TryGetValue(address, out List<KeptAnswer>? answers))
                foreach (KeptAnswer kept in answers.ToArray())
                    Remove(kept);
        }
    }

    private ref long ChangesOf(string address) =>
        ref _changes[(uint)address.GetHashCode(StringComparison.Ordinal) % (uint)_changes.Length];
}
