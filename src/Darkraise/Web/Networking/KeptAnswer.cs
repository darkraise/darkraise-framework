namespace Darkraise.Web.Networking;

/// <summary>A GET request as the cache tells it from others.</summary>
/// <param name="Partition">Whose cache it is, from <see cref="AnswerCache.PartitionOf"/>.</param>
/// <param name="Address">The address; its fragment does not count.</param>
/// <param name="Headers">
/// Every header that is sent, the network's own such as <c>Cookie</c>, <c>Origin</c> and <c>Accept-Language</c> too: by
/// these an answer's <c>Vary</c> is compared.
/// </param>
internal sealed record CacheRequest(string Partition, string Address, IReadOnlyList<NetworkHeader> Headers);

/// <summary>When a request was sent, as the cache tells it.</summary>
/// <param name="Time">The time.</param>
/// <param name="Changes">How often the answers of the address had been forgotten then.</param>
internal readonly record struct CacheMoment(DateTimeOffset Time, long Changes);

/// <summary>An answer in the cache. It does not change; a newer one takes its place.</summary>
internal sealed class KeptAnswer
{
    internal KeptAnswer(string partition, string address)
    {
        Partition = partition;
        Address = address;
    }

    /// <summary>Gets whether this computer or the local network gave it, which not every page may then see.</summary>
    public required bool IsLocalNetwork { get; init; }

    /// <summary>Gets whether that may be so (<see cref="NetworkResponse.MayBeLocal"/>).</summary>
    public required bool MayBeLocal { get; init; }

    /// <summary>Gets the headers that ask the server whether the answer still holds; empty when it cannot be asked.</summary>
    public required IReadOnlyList<NetworkHeader> Conditions { get; init; }

    internal string Partition { get; }

    internal string Address { get; }

    internal required IReadOnlyList<NetworkHeader> Vary { get; init; }

    internal required int Status { get; init; }

    internal required string StatusText { get; init; }

    internal required IReadOnlyList<NetworkHeader> Headers { get; init; }

    internal required string? MediaType { get; init; }

    internal required string? Charset { get; init; }

    internal required byte[] Body { get; init; }

    internal required AnswerAge Age { get; init; }

    internal required long Size { get; init; }

    // The answer's place in the order of use; the cache's alone, under its lock.
    internal LinkedListNode<KeptAnswer>? Place { get; set; }

    /// <summary>Creates the answer to a request from what is kept.</summary>
    /// <param name="address">The address with the request's fragment, which the answer is to name.</param>
    /// <param name="hasLeftOrigin">Whether a redirect of this request led to another origin before.</param>
    /// <returns>The answer.</returns>
    public NetworkResponse Open(string address, bool hasLeftOrigin = false) =>
        new(address, Status, new MemoryStream(Body, writable: false))
        {
            StatusText = StatusText,
            Headers = Headers,
            MediaType = MediaType,
            Charset = Charset,
            Length = Body.Length,
            Method = "GET",
            IsLocalNetwork = IsLocalNetwork,
            MayBeLocal = MayBeLocal,
            HasLeftOrigin = hasLeftOrigin,
        };
}

/// <summary>What the cache has for a request.</summary>
/// <param name="Answer">The answer.</param>
/// <param name="NeedsCheck">
/// Whether it holds only after the server has said so: the request goes out with <see cref="KeptAnswer.Conditions"/>, and a
/// 304 goes to <see cref="AnswerCache.Refresh"/>.
/// </param>
internal readonly record struct CacheHit(KeptAnswer Answer, bool NeedsCheck);
