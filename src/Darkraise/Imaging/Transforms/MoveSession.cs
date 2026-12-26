using System.Collections.Immutable;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Tiles;
using Darkraise.Imaging.Transforms.Commands;

namespace Darkraise.Imaging.Transforms;

// Move-tool descriptor (doc 08 §Move tool, FR-XFRM-09). Standalone record rather than a subtype of the
// InteractiveDescriptor value struct (a readonly record struct can't be a base); the Interactive
// property supplies the latest-wins coalescing metadata the session machinery consumes.
public sealed record MoveDescriptor
{
    public required ImmutableArray<LayerId> Targets { get; init; }
    public bool DuplicateFirst { get; init; } // Alt-drag: one "Duplicate & Move" entry
    public bool FloatSelectionContents { get; init; } // lift via doc 04 coverage

    // The coalescing metadata the descriptor carries in lieu of subclassing InteractiveDescriptor. A
    // move always coalesces latest-wins; the value is constant today but stays an instance member so the
    // descriptor remains the single source of this fact (matching the doc 08 API sketch).
    [System.Diagnostics.CodeAnalysis.SuppressMessage(
        "Performance",
        "CA1822:Mark members as static",
        Justification = "Part of the MoveDescriptor instance surface (doc 08 §Public API sketch)."
    )]
    public InteractiveDescriptor Interactive => new("Move", InteractiveCoalescing.LatestWins);
}

// Resolves and validates the move at begin, precomputing the floating lift once when the gesture floats
// a selection. BuildCommand turns the latest delta into the one command that folds the whole gesture —
// offset rewrite, duplicate-and-move, or float cut/merge — from the pinned baseline.
internal sealed class MoveHandler : IDisposable
{
    private readonly ImmutableArray<LayerId> _targets;
    private readonly bool _duplicateFirst;
    private readonly FloatingPixels? _float;

    private MoveHandler(ImmutableArray<LayerId> targets, bool duplicateFirst, FloatingPixels? floatPixels)
    {
        _targets = targets;
        _duplicateFirst = duplicateFirst;
        _float = floatPixels;
    }

    // Validation precedes any mutation (doc 08 §Error handling): empty/unknown target or a Position lock
    // faults here, at begin, before the session pins or lifts anything.
    public static MoveHandler Create(DocumentRevision baseline, MoveDescriptor desc, TileStore store)
    {
        if (desc.Targets.IsDefaultOrEmpty)
            throw new InvalidLayerOperationException(
                LayerOperationError.UnknownLayer,
                "Move requires at least one target layer."
            );
        foreach (var id in desc.Targets)
        {
            if (id == LayerId.Root)
                throw new InvalidLayerOperationException(LayerOperationError.ModifyRoot, "cannot move the root");
            var node =
                baseline.FindLayer(id)
                ?? throw new InvalidLayerOperationException(LayerOperationError.UnknownLayer, $"No layer {id.Value}.");
            if ((node.Locks & LayerLocks.Position) != 0)
                throw new LayerLockedException(node.Locks, $"Layer {node.Name} is locked for Position.");
        }
        FloatingPixels? floatPixels =
            desc.FloatSelectionContents && baseline.Selection.Active.IsActive
                ? FloatingPixels.Lift(baseline, desc.Targets[0], store)
                : null;
        return new MoveHandler(desc.Targets, desc.DuplicateFirst, floatPixels);
    }

    public DocumentCommand BuildCommand(PointI delta) =>
        _float is { } f ? new FloatMoveCommand(f, delta)
        : _duplicateFirst ? new DuplicateAndMoveCommand(_targets, delta)
        : new MoveLayersCommand(_targets, delta);

    public void Dispose() => _float?.Dispose();
}

// The Move gesture as a non-generic IInteractiveSession (the surface the app drives with
// InteractiveInput.MoveDelta). Drives the Document's interactive machinery: latest-wins previews rebuild
// from the pinned baseline (no compounding, offset-only is resample-free), commit folds the final delta
// into one undo step, and cancel/dispose republish the baseline — the pin/restore comes free from that
// machinery (doc 00 §Two-tier model).
internal sealed class MoveSession : IInteractiveSession
{
    private readonly Document _doc;
    private readonly MoveHandler _handler;
    private PointI _latestDelta;
    private bool _hasDelta;
    private int _hasLatest;
    private int _draining;
    private int _terminal;

    internal MoveSession(Document doc, MoveHandler handler)
    {
        _doc = doc;
        _handler = handler;
    }

    public void Update(in InteractiveInputValue input)
    {
        if (Volatile.Read(ref _terminal) != 0)
            return;
        if (input.MoveDelta is not { } delta)
            return;
        _latestDelta = delta;
        _hasDelta = true;
        Volatile.Write(ref _hasLatest, 1);
        ScheduleDrain();
    }

    private void ScheduleDrain()
    {
        if (Interlocked.Exchange(ref _draining, 1) == 1)
            return;
        _ = DrainLoopAsync();
    }

    private async Task DrainLoopAsync()
    {
        try
        {
            while (Interlocked.Exchange(ref _hasLatest, 0) == 1)
            {
                var delta = _latestDelta;
                try
                {
                    await _doc.PreviewInteractiveAsync(_handler.BuildCommand(delta), CancellationToken.None)
                        .ConfigureAwait(false);
                }
                catch
                {
                    // A preview must never surface (doc 00: Update is non-blocking and never throws);
                    // the last good preview stands and CommitAsync re-validates strictly.
                }
            }
        }
        finally
        {
            Volatile.Write(ref _draining, 0);
            if (Volatile.Read(ref _hasLatest) == 1)
                ScheduleDrain();
        }
    }

    public async Task<CommandResult> CommitAsync(CancellationToken ct = default)
    {
        if (Interlocked.Exchange(ref _terminal, 1) != 0)
            throw new InvalidOperationException("the move session is already closed");
        bool committing = false;
        try
        {
            await DrainToQuiescenceAsync(ct).ConfigureAwait(false);
            var command = _handler.BuildCommand(_hasDelta ? _latestDelta : default);
            committing = true;
            var result = await _doc.CommitInteractiveAsync(command, ct).ConfigureAwait(false);
            // A refused commit republishes the baseline without announcing it, over a canvas still showing the move.
            if (!result.Succeeded)
                await _doc.RepaintWholeCanvasAsync().ConfigureAwait(false);
            return result;
        }
        catch
        {
            if (committing)
            {
                await Document.RestoreUnlessClosedAsync(_doc.RepaintWholeCanvasAsync()).ConfigureAwait(false);
            }
            else
            {
                // A cancelled wait can leave a preview in flight; it must land before the rollback, or it
                // would publish the move over the restored baseline from a handler about to be disposed.
                await DrainToQuiescenceAsync(CancellationToken.None).ConfigureAwait(false);
                await _doc.RollbackInteractiveAsync().ConfigureAwait(false);
            }
            throw;
        }
        finally
        {
            _handler.Dispose();
        }
    }

    public void Cancel() => CancelAsync().GetAwaiter().GetResult();

    private async Task CancelAsync()
    {
        if (Interlocked.Exchange(ref _terminal, 1) != 0)
            return;
        await DrainToQuiescenceAsync(CancellationToken.None).ConfigureAwait(false);
        try
        {
            await _doc.RollbackInteractiveAsync().ConfigureAwait(false);
        }
        finally
        {
            _handler.Dispose();
        }
    }

    public void Dispose()
    {
        // A committed or cancelled session already ran its terminal; dispose-without-close rolls back.
        if (Volatile.Read(ref _terminal) != 0)
            return;
        Cancel();
    }

    private async Task DrainToQuiescenceAsync(CancellationToken ct)
    {
        // _terminal is set before this runs, so Update posts nothing new: wait out any in-flight preview.
        while (Volatile.Read(ref _hasLatest) == 1 || Volatile.Read(ref _draining) == 1)
            await Task.Delay(1, ct).ConfigureAwait(false);
    }
}
