namespace Darkraise.Web;

/// <summary>
/// Reads the files a page refers to. The page resolves each reference, asks its network, if any, for web addresses and refuses
/// other schemes itself, so a loader is only asked for an absolute local path or a <c>data:</c> URI. The default
/// loader reads local files and <c>data:</c> URIs, read-only, and refuses network paths, device paths and names, files
/// on network drives and links to any of them.
/// </summary>
public interface IResourceLoader
{
    /// <summary>Reads one resource. Called off the owner thread, possibly for several resources at once.</summary>
    /// <param name="location">An absolute local path or a <c>data:</c> URI.</param>
    /// <param name="maxBytes">The most bytes to read; a larger resource fails with <see cref="ResourceFailure.TooLarge"/>.</param>
    /// <param name="cancellationToken">Cancelled when the page no longer needs the resource.</param>
    /// <returns>The bytes, or why there are none.</returns>
    ResourceLoadResult Load(string location, int maxBytes, CancellationToken cancellationToken);
}

/// <summary>Why a resource was not loaded.</summary>
public enum ResourceFailure
{
    /// <summary>It was loaded.</summary>
    None,

    /// <summary>The file does not exist.</summary>
    NotFound,

    /// <summary>The location is not one a page may read: a network or device path, a folder, or a link to one.</summary>
    Refused,

    /// <summary>The resource is larger than the page's limit.</summary>
    TooLarge,

    /// <summary>The file could not be read, or the <c>data:</c> URI could not be decoded.</summary>
    Unreadable,

    /// <summary>A web server gave no answer, or the network refused to ask it.</summary>
    Network,

    /// <summary>The address gave a file to save instead of a page to show.</summary>
    Download,
}

/// <summary>What an <see cref="IResourceLoader"/> read, or why it read nothing.</summary>
public sealed class ResourceLoadResult
{
    private ResourceLoadResult(ResourceFailure failure, ReadOnlyMemory<byte> content, string? mediaType, string? reason)
    {
        Failure = failure;
        Content = content;
        MediaType = mediaType;
        Reason = reason;
    }

    /// <summary>Gets why nothing was read, or <see cref="ResourceFailure.None"/>.</summary>
    public ResourceFailure Failure { get; }

    /// <summary>Gets whether the resource was read.</summary>
    public bool IsLoaded => Failure == ResourceFailure.None;

    /// <summary>Gets the bytes read; empty when nothing was.</summary>
    public ReadOnlyMemory<byte> Content { get; }

    /// <summary>Gets the media type a <c>data:</c> URI declares; null for a file.</summary>
    public string? MediaType { get; }

    /// <summary>Gets a sentence saying why nothing was read, for the page report; null when the resource was read.</summary>
    public string? Reason { get; }

    /// <summary>Creates the result of a read.</summary>
    /// <param name="content">The bytes.</param>
    /// <param name="mediaType">The media type a <c>data:</c> URI declares, or null.</param>
    /// <returns>The result.</returns>
    public static ResourceLoadResult Loaded(ReadOnlyMemory<byte> content, string? mediaType = null) =>
        new(ResourceFailure.None, content, mediaType, null);

    /// <summary>Creates the result of a failed or refused read.</summary>
    /// <param name="failure">Why nothing was read; not <see cref="ResourceFailure.None"/>.</param>
    /// <param name="reason">A sentence for the page report, such as "The file does not exist."</param>
    /// <returns>The result.</returns>
    /// <exception cref="ArgumentException"><paramref name="failure"/> is <see cref="ResourceFailure.None"/>.</exception>
    /// <exception cref="ArgumentNullException"><paramref name="reason"/> is null.</exception>
    public static ResourceLoadResult Failed(ResourceFailure failure, string reason)
    {
        if (failure == ResourceFailure.None)
            throw new ArgumentException("A failed load needs a failure.", nameof(failure));
        ArgumentNullException.ThrowIfNull(reason);
        return new(failure, ReadOnlyMemory<byte>.Empty, null, reason);
    }
}
