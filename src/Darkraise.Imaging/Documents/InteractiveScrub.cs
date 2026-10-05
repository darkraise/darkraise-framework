using Darkraise.Imaging.Adjustments;
using Darkraise.Imaging.Documents.Commands;

namespace Darkraise.Imaging.Documents;

// doc 00 §Two-tier operation model: a live gesture (slider scrub / drag) that shows transient previews
// and coalesces into exactly ONE undoable command at commit. Generic on the gesture value so one seam
// serves the Stage 6 Properties panel (adjustment scrub), transform drags, etc. This is a DIFFERENT
// seam from the non-generic InteractiveSession (the FR-ENG-03 dab mailbox) — the two legally coexist
// on Document by arity.
public interface IInteractiveHandler<in TValue>
{
    // The command for `value`, always built from the session baseline so commit is one undo step.
    DocumentCommand BuildCommand(TValue value);
}

public interface IInteractiveDescriptor<TValue>
{
    string DisplayName { get; }
    IInteractiveHandler<TValue> CreateHandler(DocumentRevision baseline);
}

public sealed class InteractiveSession<TValue> : IAsyncDisposable
{
    // Idle and usable. A gesture spends all of its life here except while a commit is baking.
    private const int Open = 0;

    // A commit is in flight. Refuses a second commit — which would otherwise run the command twice and
    // record TWO history entries for what spec 4.5 defines as one undo step — and a preview, which would
    // build against a document whose interactive state the commit has torn down.
    private const int Committing = 1;

    // Terminal: committed, cancelled or disposed. Sticky, and every entry point refuses from here.
    private const int Closed = 2;

    private readonly Document _document;
    private readonly IInteractiveHandler<TValue> _handler;
    private TValue _last = default!;
    private bool _hasValue;

    // One interlocked word rather than two bools, because the transitions out of Committing have two
    // racing writers on two threads: a terminal on the UI thread, and the commit itself settling on a
    // pool continuation. Every one of those transitions is a CAS, so a cancel that lands mid-bake and
    // the commit's own failure re-arm cannot both come away believing they own the document's
    // interactive state — exactly one wins, and the loser leaves it alone.
    private int _state;

    internal InteractiveSession(Document document, IInteractiveHandler<TValue> handler)
    {
        _document = document;
        _handler = handler;
    }

    // Live preview: a transient revision shown on-canvas but NOT recorded in undo history (volatile
    // publish). Every preview is built from the session baseline, so no preview compounds on another.
    public Task UpdateAsync(TValue value, CancellationToken ct = default)
    {
        // Refused mid-commit as well as after one: a preview posted then would build against a document
        // whose interactive state is torn down. The app does NOT disable the panel during a bake — the
        // sliders stay live and the preset browser is only kept from hovering by
        // DevelopSessionCoordinator.SetCommitting — so a caller reaching here is one whose own guard
        // has a gap, and the throw is what makes that gap visible rather than silent.
        RefuseUnlessOpen(Volatile.Read(ref _state));
        _last = value;
        _hasValue = true;
        return _document.PreviewInteractiveAsync(_handler.BuildCommand(value), ct);
    }

    // The two states every entry point but the terminals refuses. The message names which one it is,
    // because both throw the same type: without it a caller — or a test — reading only the type cannot
    // tell a closed session from one whose commit is still baking, and one guard silently stands in for
    // the other.
    private static void RefuseUnlessOpen(int state)
    {
        if (state == Closed)
            throw new InvalidOperationException("interactive session is closed");
        if (state == Committing)
            throw new InvalidOperationException("a commit is already in flight");
    }

    // Commit: drops the previews and runs the final command once → a single undo step from the
    // baseline. The session closes only on SUCCESS; a cancelled or refused commit leaves it usable,
    // which Document.CommitInteractiveAsync makes true by re-arming its own state on that path.
    // Committing is entered synchronously, before the first await, because the thing it defends against
    // is a second press arriving while the first is still in flight. That does not throw of its own
    // accord, which is exactly why only a guard catches it.
    public Task<CommandResult> CommitAsync(CancellationToken ct = default)
    {
        RefuseUnlessOpen(Volatile.Read(ref _state));
        if (!_hasValue)
            // Guard BEFORE marking anything: this throw must leave the session open so Cancel/Dispose
            // still run and release the baseline pin — otherwise the pin (and _interactiveActive) leak
            // for the document's lifetime.
            throw new InvalidOperationException("no interactive value to commit");
        // The read above only settles which refusal a caller gets; THIS is what claims the state, and it
        // is a CAS so that a terminal landing between the two is not silently overwritten by it.
        RefuseUnlessOpen(Interlocked.CompareExchange(ref _state, Committing, Open));
        return CommitCoreAsync(ct);
    }

    private async Task<CommandResult> CommitCoreAsync(CancellationToken ct)
    {
        try
        {
            return await _document
                .CommitInteractiveAsync(_handler.BuildCommand(_last), ct, TryClaimRearm)
                .ConfigureAwait(false);
        }
        finally
        {
            // Closed unless TryClaimRearm already took this session back to Open. A success has nothing
            // to revive; a failure that never reached the revival at all — the teardown threw, or the
            // document had no interactive state left to tear down — leaves nothing for this session to
            // own either. Either way it must not be left reporting a commit that has finished.
            Interlocked.CompareExchange(ref _state, Closed, Committing);
        }
    }

    // Called by the document once, immediately AFTER it revives the interactive state on a commit that
    // did not succeed, to ask whether this session will own it. Returning true reopens the session in
    // the same atomic step. Asking after rather than before is what leaves no gap: a terminal racing
    // this either wins — and finds Committing, so it leaves the document alone and this claim fails,
    // and the document undoes the revival — or loses, and finds a session already back at Open with a
    // baseline pinned, which it rolls back itself.
    private bool TryClaimRearm() =>
        Interlocked.CompareExchange(ref _state, Open, Committing) == Committing;

    public Task CancelAsync()
    {
        var previous = Interlocked.Exchange(ref _state, Closed);
        if (previous == Closed)
            throw new InvalidOperationException("interactive session is closed");
        if (previous == Committing)
            // Landed mid-bake, the way leaving Develop through the switcher does. The commit's teardown
            // has already released the baseline pin and freed the document's interactive slot, so there
            // is nothing here to roll back — and the exchange above is what stops the commit's failure
            // path reviving state this session will never release.
            return Task.CompletedTask;
        return _document.RollbackInteractiveAsync();
    }

    // Dispose-without-close rolls back (restores the baseline); a committed, cancelled or still-baking
    // session no-ops. Its own exchange rather than a read plus CancelAsync: a commit settles on a pool
    // continuation, so a read could see the session open and the call then throw "closed" out of an
    // await using. The document's pin release is idempotent, so a double terminal is harmless either way.
    public ValueTask DisposeAsync()
    {
        var previous = Interlocked.Exchange(ref _state, Closed);
        return previous == Open
            ? new ValueTask(_document.RollbackInteractiveAsync())
            : ValueTask.CompletedTask;
    }
}

// v0.13's layer-opacity drag, and the second implementation of this seam. Value is the engine's own
// 0..1 scale, not a percentage: the panel converts once at its own edge so the conversion lives in one
// place rather than in every command this builds.
//
// BuildCommand always names an absolute opacity rather than a delta, which is what lets
// InteractiveSession build every command — preview and commit alike — from the session baseline. A
// relative handler would still commit exactly one history entry and that entry would restore the
// second-to-last preview instead of the pre-gesture value, so undo would walk back through the drag.
public sealed class LayerOpacityScrubDescriptor(LayerId id) : IInteractiveDescriptor<float>
{
    public string DisplayName => "Layer Opacity";

    public IInteractiveHandler<float> CreateHandler(DocumentRevision baseline)
    {
        if (baseline.FindLayer(id) is null)
            throw new InvalidLayerOperationException(
                LayerOperationError.UnknownLayer,
                $"Layer {id.Value} is not in the revision"
            );
        return new Handler(id);
    }

    private sealed class Handler(LayerId id) : IInteractiveHandler<float>
    {
        public DocumentCommand BuildCommand(float value) =>
            new SetLayerPropertiesCommand(id, new LayerPropertyChanges(Opacity: value));
    }
}

public sealed class AdjustmentScrubDescriptor(LayerId id)
    : IInteractiveDescriptor<AdjustmentParameters>
{
    public string DisplayName => "Edit Adjustment";

    public IInteractiveHandler<AdjustmentParameters> CreateHandler(DocumentRevision baseline)
    {
        if (baseline.FindLayer(id) is not AdjustmentLayer)
            throw new InvalidLayerOperationException(
                LayerOperationError.NotAnAdjustment,
                $"Layer {id.Value} is not an adjustment layer"
            );
        return new Handler(id);
    }

    private sealed class Handler(LayerId id) : IInteractiveHandler<AdjustmentParameters>
    {
        public DocumentCommand BuildCommand(AdjustmentParameters value) =>
            new SetAdjustmentParametersCommand(id, value);
    }
}
