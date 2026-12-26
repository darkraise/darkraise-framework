using Darkraise.Imaging.Pixels;

namespace Darkraise.Assets;

/// <summary>
/// Produces thumbnails of catalogue entries off the caller's thread, through the preview providers. At most
/// <see cref="ThumbnailServiceOptions.MaxConcurrency"/> render at once; the others wait, visible ones ahead of
/// background ones and each kind in the order asked. With a <see cref="ThumbnailServiceOptions.CacheDirectory"/>, a
/// rendered thumbnail is kept on disk and an entry that did not change is not decoded again.
/// </summary>
public sealed class ThumbnailService
{
    private readonly IAssetPreviewProvider[] _providers;
    private readonly int _maxConcurrency;
    private readonly int _maxCachedDimension;
    private readonly ThumbnailCache? _cache;
    private readonly Lock _gate = new();
    private readonly LinkedList<Request> _visible = new();
    private readonly LinkedList<Request> _background = new();
    private int _workers;

    /// <summary>Creates the service.</summary>
    /// <param name="providers">The providers, asked in order; the first that can preview an entry renders it.</param>
    /// <param name="options">How the service renders; the defaults when null.</param>
    /// <exception cref="ArgumentOutOfRangeException"><see cref="ThumbnailServiceOptions.MaxConcurrency"/> is below 1.</exception>
    public ThumbnailService(IEnumerable<IAssetPreviewProvider> providers, ThumbnailServiceOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(providers);
        options ??= new ThumbnailServiceOptions();
        ArgumentOutOfRangeException.ThrowIfLessThan(options.MaxConcurrency, 1, nameof(options));
        _providers = [.. providers];
        _maxConcurrency = options.MaxConcurrency;
        _maxCachedDimension = options.MaxCachedDimension;
        if (options.CacheDirectory is { } directory)
            _cache = new ThumbnailCache(Path.GetFullPath(directory), options.CacheSizeLimit);
    }

    /// <summary>Renders a thumbnail of a visible <paramref name="entry"/> on a thread-pool thread.</summary>
    /// <param name="entry">The entry.</param>
    /// <param name="maxDimension">The longest side allowed, in pixels.</param>
    /// <param name="cancellationToken">Cancels the request.</param>
    /// <returns>The thumbnail, or the reason there is none. A file that cannot be read or decoded is a failure, not an exception.</returns>
    public Task<ThumbnailResult> GetThumbnailAsync(
        AssetEntry entry,
        int maxDimension,
        CancellationToken cancellationToken = default
    ) => GetThumbnailAsync(entry, maxDimension, ThumbnailPriority.Visible, cancellationToken);

    /// <summary>Renders a thumbnail of <paramref name="entry"/> on a thread-pool thread.</summary>
    /// <param name="entry">The entry.</param>
    /// <param name="maxDimension">The longest side allowed, in pixels.</param>
    /// <param name="priority">How soon the request is served.</param>
    /// <param name="cancellationToken">
    /// Cancels the request, as for an item that scrolled away: one still waiting is dropped without being rendered, and
    /// either way the task ends cancelled at once.
    /// </param>
    /// <returns>
    /// The thumbnail, or the reason there is none. Whatever a provider throws for a file, that it cannot be read or
    /// decoded or is past the provider's limits, is a failure carrying the reason and not an exception.
    /// </returns>
    public Task<ThumbnailResult> GetThumbnailAsync(
        AssetEntry entry,
        int maxDimension,
        ThumbnailPriority priority,
        CancellationToken cancellationToken = default
    ) => Enqueue(entry, maxDimension, null, priority, cancellationToken);

    /// <summary>
    /// Renders a thumbnail the host draws itself, for a kind of file no provider knows or one drawn from several files,
    /// in the same queue and the same cache as the others.
    /// </summary>
    /// <param name="entry">The entry.</param>
    /// <param name="maxDimension">The longest side allowed, in pixels.</param>
    /// <param name="render">
    /// Draws it, in <see cref="AssetPreview.Format"/>, on a thread-pool thread. What it throws is this thumbnail's failure.
    /// </param>
    /// <param name="version">
    /// Names what the picture depends on besides the entry's own file, asked on a thread-pool thread: a picture kept on
    /// disk is used again only under the same text.
    /// </param>
    /// <param name="cancellationToken">Cancels the request.</param>
    /// <returns>The thumbnail, or the reason there is none.</returns>
    public Task<ThumbnailResult> GetThumbnailAsync(
        AssetEntry entry,
        int maxDimension,
        Func<int, CancellationToken, PixelBuffer> render,
        Func<string> version,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(render);
        ArgumentNullException.ThrowIfNull(version);
        return Enqueue(entry, maxDimension, (render, version), ThumbnailPriority.Visible, cancellationToken);
    }

    private Task<ThumbnailResult> Enqueue(
        AssetEntry entry,
        int maxDimension,
        (Func<int, CancellationToken, PixelBuffer> Render, Func<string> Version)? own,
        ThumbnailPriority priority,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(entry);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxDimension);
        if (cancellationToken.IsCancellationRequested)
            return Task.FromCanceled<ThumbnailResult>(cancellationToken);

        var request = new Request(entry, maxDimension, own, cancellationToken);
        // Registered before the request is queued, so the worker that serves it always finds the registration to dispose.
        request.Registration = cancellationToken.Register(() => Withdraw(request));
        bool startWorker = false;
        lock (_gate)
        {
            if (request.Completion.Task.IsCompleted)
                return request.Completion.Task;
            request.Node = (priority == ThumbnailPriority.Background ? _background : _visible).AddLast(request);
            if (_workers < _maxConcurrency)
            {
                _workers++;
                startWorker = true;
            }
        }

        if (startWorker)
            _ = Task.Run(ServeQueue, CancellationToken.None);
        return request.Completion.Task;
    }

    private void Withdraw(Request request)
    {
        lock (_gate)
        {
            if (request.Node is { } node)
            {
                node.List!.Remove(node);
                request.Node = null;
            }

            request.Completion.TrySetCanceled(request.CancellationToken);
        }
    }

    private void ServeQueue()
    {
        while (TakeNext() is { } request)
            Serve(request);
    }

    private Request? TakeNext()
    {
        lock (_gate)
        {
            LinkedList<Request> queue = _visible.Count > 0 ? _visible : _background;
            if (queue.First is not { } node)
            {
                _workers--;
                return null;
            }

            queue.Remove(node);
            node.Value.Node = null;
            return node.Value;
        }
    }

    private void Serve(Request request)
    {
        CancellationToken cancellationToken = request.CancellationToken;
        try
        {
            ThumbnailResult result = Render(request.Entry, request.MaxDimension, request.Own, cancellationToken);
            // A request cancelled while it rendered has already ended, and nobody takes its pixels.
            if (!request.Completion.TrySetResult(result))
                result.Pixels?.Dispose();
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            request.Completion.TrySetCanceled(cancellationToken);
        }
        // Whatever else a provider throws is this file's failure. Letting it out would end the worker and leave every
        // later request waiting.
        catch (Exception exception)
        {
            request.Completion.TrySetResult(new ThumbnailResult { FailureReason = exception.Message });
        }
        finally
        {
            request.Registration.Dispose();
        }
    }

    private ThumbnailResult Render(
        AssetEntry entry,
        int maxDimension,
        (Func<int, CancellationToken, PixelBuffer> Render, Func<string> Version)? own,
        CancellationToken cancellationToken
    )
    {
        IAssetPreviewProvider? provider = own is null ? Array.Find(_providers, candidate => candidate.CanPreview(entry)) : null;
        if (provider is null && own is null)
            return new ThumbnailResult { FailureReason = "No preview is available for this kind of file." };

        ThumbnailCache? cache = maxDimension <= _maxCachedDimension ? _cache : null;
        string version = own?.Version() ?? "";
        if (cache?.TryRead(entry, maxDimension, version) is { } kept)
            return new ThumbnailResult { Pixels = kept };

        PixelBuffer pixels = own?.Render(maxDimension, cancellationToken)
            ?? provider!.CreatePreview(entry, maxDimension, cancellationToken);
        cache?.Write(entry, maxDimension, pixels, version);
        return new ThumbnailResult { Pixels = pixels };
    }

    private sealed class Request(
        AssetEntry entry,
        int maxDimension,
        (Func<int, CancellationToken, PixelBuffer> Render, Func<string> Version)? own,
        CancellationToken cancellationToken
    )
    {
        public (Func<int, CancellationToken, PixelBuffer> Render, Func<string> Version)? Own { get; } = own;

        public AssetEntry Entry { get; } = entry;

        public int MaxDimension { get; } = maxDimension;

        public CancellationToken CancellationToken { get; } = cancellationToken;

        public TaskCompletionSource<ThumbnailResult> Completion { get; } =
            new(TaskCreationOptions.RunContinuationsAsynchronously);

        // The request's place in its queue; null once a worker took it or a cancellation withdrew it.
        public LinkedListNode<Request>? Node { get; set; }

        public CancellationTokenRegistration Registration { get; set; }
    }
}
