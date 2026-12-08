using Darkraise.Imaging;

namespace Darkraise.Assets;

/// <summary>Produces thumbnails of catalogue entries off the caller's thread, through the preview providers.</summary>
/// <param name="providers">The providers, asked in order; the first that can preview an entry renders it.</param>
public sealed class ThumbnailService(IEnumerable<IAssetPreviewProvider> providers)
{
    private readonly IAssetPreviewProvider[] _providers = [.. providers];

    /// <summary>Renders a thumbnail of <paramref name="entry"/> on a thread-pool thread.</summary>
    /// <param name="entry">The entry.</param>
    /// <param name="maxDimension">The longest side allowed, in pixels.</param>
    /// <param name="cancellationToken">Cancels the request.</param>
    /// <returns>The thumbnail, or the reason there is none. A file that cannot be read or decoded is a failure, not an exception.</returns>
    public Task<ThumbnailResult> GetThumbnailAsync(
        AssetEntry entry,
        int maxDimension,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(entry);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxDimension);
        return Task.Run(() => Render(entry, maxDimension, cancellationToken), cancellationToken);
    }

    private ThumbnailResult Render(AssetEntry entry, int maxDimension, CancellationToken cancellationToken)
    {
        IAssetPreviewProvider? provider = Array.Find(_providers, candidate => candidate.CanPreview(entry));
        if (provider is null)
            return new ThumbnailResult { FailureReason = "No preview is available for this kind of file." };

        try
        {
            return new ThumbnailResult { Pixels = provider.CreatePreview(entry, maxDimension, cancellationToken) };
        }
        catch (Exception exception) when (exception is FileFormatException or IOException or UnauthorizedAccessException)
        {
            return new ThumbnailResult { FailureReason = exception.Message };
        }
    }
}
