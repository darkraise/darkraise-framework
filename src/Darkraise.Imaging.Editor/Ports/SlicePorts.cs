using System.Collections.Immutable;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Primitives;

namespace Darkraise.Imaging.Editor.Ports;

/// <summary>The slices a Slices panel lists and the canvas it checks them against.</summary>
public interface ISliceFeed
{
    ImmutableArray<Slice> Slices { get; }

    SizeI CanvasSize { get; }

    /// <summary>Raised when <see cref="Slices"/> may have changed, on whichever thread changed it.</summary>
    event Action? Changed;
}

/// <summary>A document's slices as an <see cref="ISliceFeed"/>; each read goes to the surface, so it is never stale.</summary>
public sealed class SurfaceSliceFeed : ISliceFeed, IDisposable
{
    private readonly IDocumentSurface _surface;
    private readonly Action<Action>? _post;
    private bool _disposed;

    /// <param name="surface">The document whose slices this feeds.</param>
    /// <param name="post">
    /// Where <see cref="Changed"/> is raised. The surface raises its own event on an engine thread, so a feed that
    /// drives controls passes the UI thread's post; null raises it on the engine thread.
    /// </param>
    public SurfaceSliceFeed(IDocumentSurface surface, Action<Action>? post = null)
    {
        ArgumentNullException.ThrowIfNull(surface);
        _surface = surface;
        _post = post;
        _surface.SlicesChanged += OnSlicesChanged;
    }

    public ImmutableArray<Slice> Slices => _surface.Slices;

    public SizeI CanvasSize => _surface.CanvasSize;

    public event Action? Changed;

    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;
        _surface.SlicesChanged -= OnSlicesChanged;
    }

    private void OnSlicesChanged()
    {
        if (_post is null)
        {
            Changed?.Invoke();
            return;
        }
        // A post queued before Dispose must not reach a panel that has since been torn down.
        _post(() =>
        {
            if (!_disposed)
                Changed?.Invoke();
        });
    }
}
