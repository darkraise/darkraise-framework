namespace Darkraise.Web.Networking;

/// <summary>Why a request has no answer, or a body was not read to its end.</summary>
public enum NetworkFailure
{
    /// <summary>There is an answer.</summary>
    None,

    /// <summary>This computer has no network connection.</summary>
    Offline,

    /// <summary>No server has the name.</summary>
    HostNotFound,

    /// <summary>The server cannot be reached or takes no connection.</summary>
    ConnectionFailed,

    /// <summary>The connection ended before the answer did.</summary>
    ConnectionLost,

    /// <summary>The server took too long.</summary>
    TimedOut,

    /// <summary>The server's certificate is not trusted.</summary>
    Certificate,

    /// <summary>
    /// The server is there, but it speaks no TLS, or none that this computer takes. No certificate was refused.
    /// </summary>
    NoEncryption,

    /// <summary>One redirect led to another too often.</summary>
    TooManyRedirects,

    /// <summary>The answer is larger than the limit.</summary>
    TooLarge,

    /// <summary>The answer is no HTTP, or its compression is broken.</summary>
    BadAnswer,

    /// <summary>The address, or one a redirect gave, is not one the network opens: its scheme or its port.</summary>
    RefusedAddress,

    /// <summary>A page of the internet asked for this computer or the local network, which the user did not allow.</summary>
    RefusedLocalNetwork,

    /// <summary>An https page asked for a part of itself over http.</summary>
    RefusedInsecure,

    /// <summary>A page asked another origin, whose server did not let it, or the page itself wanted none.</summary>
    RefusedCrossOrigin,

    /// <summary>The server sent the request on to another address, which the page did not want.</summary>
    RefusedRedirect,
}

/// <summary>What a page may know of an answer (the Fetch standard's response types).</summary>
public enum NetworkResponseType
{
    /// <summary>All of it: its own origin's, or a page.</summary>
    Basic,

    /// <summary>Another origin's that lets the page read it, but no header that its server did not name.</summary>
    Cors,

    /// <summary>
    /// Another origin's whose server was not asked for its word. An image is shown and a script runs, and no script of the page
    /// learns what it holds. One that a script asked for has no status, no headers and no body.
    /// </summary>
    Opaque,

    /// <summary>A redirect that was not followed, without status, headers and body.</summary>
    OpaqueRedirect,
}

/// <summary>
/// The answer to a <see cref="NetworkRequest"/>, or why there is none. The body arrives while it is read; disposing the
/// answer ends it.
/// </summary>
public sealed class NetworkResponse : IDisposable
{
    private const int FirstBuffer = 64 * 1024;

    private readonly IDisposable? _owner;

    /// <summary>Creates an answer.</summary>
    /// <param name="address">The address that answered, after the redirects.</param>
    /// <param name="status">The status code.</param>
    /// <param name="body">
    /// The body, decompressed. A read that cannot go on throws a <see cref="NetworkBodyException"/>.
    /// </param>
    /// <param name="owner">What is disposed with the answer, after the body.</param>
    /// <exception cref="ArgumentNullException"><paramref name="address"/> or <paramref name="body"/> is null.</exception>
    public NetworkResponse(string address, int status, Stream body, IDisposable? owner = null)
    {
        ArgumentNullException.ThrowIfNull(address);
        ArgumentNullException.ThrowIfNull(body);
        Address = address;
        Status = status;
        Body = body;
        _owner = owner;
    }

    private NetworkResponse(string address, NetworkFailure failure, string reason)
        : this(address, 0, Stream.Null)
    {
        Failure = failure;
        Reason = reason;
    }

    /// <summary>Gets why there is no answer, or <see cref="NetworkFailure.None"/>.</summary>
    public NetworkFailure Failure { get; }

    /// <summary>Gets a sentence saying why there is no answer; null when there is one.</summary>
    public string? Reason { get; }

    /// <summary>
    /// Gets the address that answered or failed, after the redirects, with the fragment of the request or of the redirect
    /// that gave one.
    /// </summary>
    public string Address { get; }

    /// <summary>Gets the status code; 0 without an answer.</summary>
    public int Status { get; }

    /// <summary>Gets the status text, often empty.</summary>
    public string StatusText { get; init; } = "";

    /// <summary>Gets the answer's headers, without <c>Set-Cookie</c>; a repeated one is there as often as it was sent.</summary>
    public IReadOnlyList<NetworkHeader> Headers { get; init; } = [];

    /// <summary>
    /// Gets the media type of <c>Content-Type</c> in lower case, without its parameters; null when there is none or it is
    /// not one.
    /// </summary>
    public string? MediaType { get; init; }

    /// <summary>Gets the <c>charset</c> of <c>Content-Type</c> as the server wrote it, or null.</summary>
    public string? Charset { get; init; }

    /// <summary>Gets the size of <see cref="Body"/> when it is known; null for a compressed or a chunked answer.</summary>
    public long? Length { get; init; }

    /// <summary>
    /// Gets the method of the request that was answered, which a redirect may have made GET of the POST that was sent; null
    /// when the network does not say.
    /// </summary>
    public string? Method { get; init; }

    /// <summary>
    /// Gets whether a redirect led to another origin on the way, also when the last one led back to the first; false when the
    /// network does not say.
    /// </summary>
    public bool HasLeftOrigin { get; init; }

    /// <summary>Gets whether a redirect led to <see cref="Address"/>; false when the network does not say.</summary>
    public bool IsRedirected { get; init; }

    /// <summary>
    /// Gets what the page may know of the answer. The network has taken out what a script may not read; what is asked for with
    /// another destination than <see cref="NetworkDestination.Fetch"/> is whole, for the page to use and not to tell.
    /// </summary>
    public NetworkResponseType Type { get; init; }

    /// <summary>Gets whether this computer or the local network answered.</summary>
    public bool IsLocalNetwork { get; init; }

    /// <summary>Gets whether that may be so: behind a proxy the name of a server is all that tells.</summary>
    internal bool MayBeLocal { get; init; }

    /// <summary>
    /// Gets what is told, between two reads of the body, whether it is a page, which has to be whole in time
    /// (<see cref="PageNetworkOptions.PartTimeout"/>), or a file to save, which has not; null when the body has no such limit.
    /// </summary>
    internal Action<bool>? LimitBody { get; init; }

    /// <summary>Gets the body, to read once and from its start.</summary>
    public Stream Body { get; }

    /// <summary>Creates the answer of a request that got none.</summary>
    /// <param name="address">The address that failed, after the redirects.</param>
    /// <param name="failure">Why; not <see cref="NetworkFailure.None"/>.</param>
    /// <param name="reason">A sentence for the user, such as "The server wiki.example was not found."</param>
    /// <returns>The answer.</returns>
    /// <exception cref="ArgumentException"><paramref name="failure"/> is <see cref="NetworkFailure.None"/>.</exception>
    /// <exception cref="ArgumentNullException"><paramref name="address"/> or <paramref name="reason"/> is null.</exception>
    public static NetworkResponse Failed(string address, NetworkFailure failure, string reason)
    {
        if (failure == NetworkFailure.None)
            throw new ArgumentException("A failed request needs a failure.", nameof(failure));
        ArgumentNullException.ThrowIfNull(reason);
        return new NetworkResponse(address, failure, reason);
    }

    /// <summary>Gets a header's first value, its name compared without regard to case; null when it was not sent.</summary>
    /// <param name="name">The name.</param>
    /// <returns>The value, or null.</returns>
    public string? Header(string name)
    {
        foreach (NetworkHeader header in Headers)
            if (header.Name.Equals(name, StringComparison.OrdinalIgnoreCase))
                return header.Value;
        return null;
    }

    /// <summary>Reads the whole body.</summary>
    /// <param name="maxBytes">The most bytes to take; a larger body fails with <see cref="NetworkFailure.TooLarge"/>.</param>
    /// <param name="progress">Told the bytes read so far, on the thread that reads; null for nobody.</param>
    /// <param name="cancellationToken">Ends the read.</param>
    /// <returns>
    /// The bytes, or why they are not all there, with those that came before; this answer's own failure when it has one.
    /// </returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="maxBytes"/> is below 1.</exception>
    public async Task<NetworkContent> ReadAsync(
        int maxBytes,
        Action<long>? progress = null,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(maxBytes, 1);
        if (Failure != NetworkFailure.None)
            return NetworkContent.Failed(Failure, Reason!);
        if (Length > maxBytes)
            return TooLarge(maxBytes);
        // A length is the server's word: memory grows with what arrives, not with what was promised.
        byte[] buffer = new byte[(int)Math.Min(maxBytes, Math.Min(Length ?? FirstBuffer, FirstBuffer) + 1)];
        int count = 0;
        try
        {
            while (true)
            {
                if (count == buffer.Length)
                {
                    if (count == maxBytes)
                        return await Body.ReadAsync(new byte[1], cancellationToken).ConfigureAwait(false) == 0
                            ? NetworkContent.Read(buffer)
                            : TooLarge(maxBytes);
                    Array.Resize(ref buffer, Grown(count, count + 1, Length + 1, maxBytes));
                }
                int read = await Body.ReadAsync(buffer.AsMemory(count), cancellationToken).ConfigureAwait(false);
                if (read == 0)
                    return NetworkContent.Read(buffer.AsMemory(0, count));
                count += read;
                progress?.Invoke(count);
            }
        }
        catch (NetworkBodyException e)
        {
            return NetworkContent.Failed(e.Failure, e.Message, buffer.AsMemory(0, count));
        }
    }

    // The next size of a buffer that has to hold `least` bytes: four times what came, but no more than were promised.
    internal static int Grown(int size, int least, long? promised, int maxBytes)
    {
        long grown = Math.Max(Math.Max(size * 4L, least), FirstBuffer);
        if (promised is { } length && length >= least)
            grown = Math.Min(grown, length);
        return (int)Math.Min(grown, maxBytes);
    }

    /// <summary>Ends the answer and the reading of its body.</summary>
    public void Dispose()
    {
        Body.Dispose();
        _owner?.Dispose();
    }

    internal static NetworkContent TooLarge(int maxBytes) =>
        NetworkContent.Failed(NetworkFailure.TooLarge, $"The answer is larger than {maxBytes} bytes.");
}

/// <summary>A body that was read, or why it was not.</summary>
/// <param name="Failure">Why it was not read, or <see cref="NetworkFailure.None"/>.</param>
/// <param name="Bytes">
/// The bytes; of a body whose reading failed on the way, those that came until then, so that a page can show a cut document.
/// </param>
/// <param name="Reason">A sentence saying why it was not read; null when it was.</param>
public readonly record struct NetworkContent(NetworkFailure Failure, ReadOnlyMemory<byte> Bytes, string? Reason)
{
    /// <summary>Gets whether the body was read to its end.</summary>
    public bool IsRead => Failure == NetworkFailure.None;

    internal static NetworkContent Read(ReadOnlyMemory<byte> bytes) => new(NetworkFailure.None, bytes, null);

    internal static NetworkContent Failed(NetworkFailure failure, string reason, ReadOnlyMemory<byte> bytes = default) =>
        new(failure, bytes, reason);
}

/// <summary>Ends the reading of a <see cref="NetworkResponse.Body"/> that cannot go on.</summary>
/// <param name="failure">Why.</param>
/// <param name="message">A sentence for the user.</param>
/// <param name="innerException">What caused it, or null.</param>
public sealed class NetworkBodyException(NetworkFailure failure, string message, Exception? innerException = null)
    : IOException(message, innerException)
{
    /// <summary>Gets why the body cannot be read on.</summary>
    public NetworkFailure Failure { get; } = failure;
}
