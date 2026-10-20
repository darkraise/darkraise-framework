using System.Diagnostics.CodeAnalysis;
using Darkraise.Imaging.Documents;
using Darkraise.Win32UI.Core;

namespace Darkraise.Imaging.Editor.Panels;

/// <summary>
/// A mask thumbnail is a second thumbnail for the same <see cref="LayerId"/>, not a duplicate of the
/// layer's own — this is the key the queue coalesces, cancels, and delivers on.
/// </summary>
public readonly record struct ThumbnailRequest(LayerId Id, bool Mask);

/// <summary>
/// Debounced, superseding thumbnail refresh (doc 12: 250 ms debounce, cancel superseded, ≤500 ms
/// budget). Rendering is async Task, never async void: RenderLayerThumbnailAsync legitimately throws
/// InvalidLayerOperationException when a layer is deleted mid-flight, and on async void that is an
/// unhandled-exception crash. The debounce arm is disposed before it is replaced, the pattern
/// PreferencesStore.Update already uses.
/// </summary>
[SuppressMessage(
    "Naming",
    "CA1711:Identifiers should not have incorrect suffix",
    Justification = "The doc 12 name for this component. It is a debounce-and-supersede scheduler, "
        + "not the Queue<T>-like FIFO collection the rule guards against: requests coalesce by layer "
        + "id and a superseded one is cancelled rather than dequeued in order."
)]
public sealed class LayerThumbnailQueue : IDisposable
{
    private readonly ILayerThumbnailRenderer _renderer;
    private int _maxSize;
    private readonly Func<Action, IDisposable> _schedule;
    private readonly Action<Action> _post;
    private readonly Lock _gate = new();
    private readonly List<ThumbnailRequest> _pending = []; // a list, not a set: flush order must be deterministic
    private readonly Dictionary<ThumbnailRequest, CancellationTokenSource> _inflight = [];
    private IDisposable? _arm;
    private int _failureCount;

    // Written under _gate but read from the posted UI hop, which must not take the gate.
    private volatile bool _disposed;

    public LayerThumbnailQueue(
        ILayerThumbnailRenderer renderer,
        int maxSize,
        Func<Action, IDisposable>? schedule = null,
        Action<Action>? post = null
    )
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(maxSize, 1);
        _renderer = renderer;
        _maxSize = maxSize;
        _schedule = schedule ?? DefaultSchedule;
        _post = post ?? MessageLoop.BeginInvoke;
    }

    /// <summary>
    /// The long edge renders ask for. Changing it affects the next render; one already in flight finishes at the size
    /// it started with.
    /// </summary>
    public int MaxSize
    {
        get => Volatile.Read(ref _maxSize);
        set
        {
            ArgumentOutOfRangeException.ThrowIfLessThan(value, 1);
            Volatile.Write(ref _maxSize, value);
        }
    }

    public event Action<ThumbnailRequest, ThumbnailBitmap>? Ready;

    /// <summary>Counts renders abandoned because the layer vanished; surfaced for diagnostics only.</summary>
    public int FailureCount => Volatile.Read(ref _failureCount);

    public void Request(ThumbnailRequest request)
    {
        lock (_gate)
        {
            if (_disposed)
                return; // the default arm is a raw Timer; one armed now has nothing left to run against
            if (!_pending.Contains(request))
                _pending.Add(request);
        }
        // Swapped atomically rather than read-then-write: Request is reachable from the document's
        // change notification and from the UI thread, and a torn swap leaks the losing arm's Timer.
        var arm = _schedule(() => _ = FlushAsync()); // FlushAsync never throws; see RenderAsync
        Interlocked.Exchange(ref _arm, arm)?.Dispose();
    }

    public async Task FlushAsync()
    {
        ThumbnailRequest[] requests;
        lock (_gate)
        {
            requests = [.. _pending];
            _pending.Clear();
        }
        foreach (var request in requests)
            await RenderAsync(request).ConfigureAwait(true);
    }

    private async Task RenderAsync(ThumbnailRequest request)
    {
        var cts = new CancellationTokenSource();
        // Captured before the source is published to _inflight: once it is in there, Dispose() may
        // dispose it concurrently, and reading .Token off a disposed source throws.
        var token = cts.Token;
        lock (_gate)
        {
            // A flush already armed when Dispose ran would otherwise land here and publish a source
            // Dispose has already walked past: nothing would ever cancel it, so a render that waits
            // on its token never completes.
            if (_disposed)
            {
                cts.Dispose();
                return;
            }
            if (_inflight.Remove(request, out var prior))
            {
                prior.Cancel();
                prior.Dispose();
            }
            _inflight[request] = cts;
        }
        try
        {
            ThumbnailBitmap bitmap;
            if (request.Mask)
                bitmap = await _renderer.RenderMaskThumbnailAsync(request.Id, MaxSize, token).ConfigureAwait(true);
            else
                bitmap = await _renderer.RenderLayerThumbnailAsync(request.Id, MaxSize, token).ConfigureAwait(true);
            // Posted, never invoked inline: the default schedule is a raw Timer, so this resumes on
            // a pool thread where ConfigureAwait(true) is a no-op, and the sink raises PropertyChanged.
            // Re-checked at delivery because the engine renderer answers a cache hit without ever
            // observing the token, so a superseded render can still complete successfully.
            // The disposal check is not redundant with the token: a render that already finished has
            // dropped its source from _inflight in the finally below, so Dispose cancels nothing and
            // the token still reads live when the loop drains this hop.
            _post(() =>
            {
                if (!token.IsCancellationRequested && !_disposed)
                    Ready?.Invoke(request, bitmap);
            });
        }
        catch (OperationCanceledException)
        {
            // Superseded by a newer request for the same layer/mask lane.
        }
        catch (InvalidLayerOperationException)
        {
            Interlocked.Increment(ref _failureCount); // the layer was deleted while rendering
        }
        finally
        {
            lock (_gate)
            {
                if (_inflight.TryGetValue(request, out var current) && ReferenceEquals(current, cts))
                    _inflight.Remove(request);
                cts.Dispose();
            }
        }
    }

    private static Timer DefaultSchedule(Action action) => new Timer(_ => action(), null, 250, Timeout.Infinite);

    public void Dispose()
    {
        Interlocked.Exchange(ref _arm, null)?.Dispose();
        lock (_gate)
        {
            _disposed = true;
            foreach (var cts in _inflight.Values)
            {
                cts.Cancel();
                cts.Dispose();
            }
            // Cleared so an in-flight RenderAsync's finally cannot Cancel an already-disposed source.
            _inflight.Clear();
        }
    }
}
