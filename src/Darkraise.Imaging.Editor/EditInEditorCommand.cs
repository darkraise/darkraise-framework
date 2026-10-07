using Darkraise.Imaging;
using Darkraise.Imaging.Editor.Canvas;
using Darkraise.Imaging.Editor.Ports;

namespace Darkraise.Imaging.Editor;

/// <summary>
/// Edit in Editor (spec §4.5): bakes the open develop session into the base layer as one undo step and
/// hands the document back to the Layers view. Bound to <c>CommandId.CommitDevelop</c> by
/// <see cref="DevelopCommandRegistrar"/>, and reached from both the Develop panel's own button and
/// Image ▸ Edit in Editor.
///
/// <para><b>Every path here is decided by one engine fact, and v0.19 changed which fact it is.</b> Only
/// a commit that SUCCEEDS closes <c>InteractiveSession&lt;TValue&gt;</c> now. One that is cancelled or
/// refused leaves that same session OPEN and usable, because <c>Document.CommitInteractiveAsync</c>
/// re-arms the interactive state it tore down on the way in — a fresh baseline pin, the document's
/// single interactive slot, the develop composite — and hands it back to the session that asked.</para>
///
/// <para><b>What that retired.</b> Until v0.19 a commit closed the session on ENTRY whatever it went on
/// to do, so spec §4.5's "a cancelled commit leaves the view in Develop" could only be honoured over a
/// session that was already dead: the next slider move would have thrown, and a view that looks alive
/// and is not is worse than one that honestly went away. This class therefore exited Develop and let the
/// coordinator re-enter, which is also what handed the interactive slot back — the failed commit had
/// RE-TAKEN it, so only the dispose released it. None of that is true any more. Staying is now the whole
/// of the did-not-land path: the view is already in Develop over a session that still previews and still
/// commits, so there is nothing left to do but say what happened.</para>
///
/// <para><b>Leaving still must never cancel.</b> <c>InteractiveSession.CancelAsync</c> throws on a closed
/// session, so the ordinary exit — the one <c>ExitDevelop</c> runs — would take that throw after the
/// commit that landed. Every exit below therefore goes through
/// <see cref="DevelopSessionCoordinator.ExitAfterCommit"/>, which disposes without cancelling.</para>
///
/// <para><b>The re-arm does not put the picture back, and this class is not what does.</b> The commit's
/// teardown republished the session baseline, so the moment a commit fails the canvas is showing the
/// undeveloped picture while the panel still reports the person's parameters. The exit-and-re-enter used
/// to hide that by rebuilding both halves; since v0.19 <c>DocumentDevelopPort.CommitAsync</c> re-posts
/// the surviving parameters on both paths that leave a live session, so the canvas has caught up with
/// the sliders before the outcome reaches this class. It lives there rather than here because the
/// disagreement is between the port's own record of what the sliders say and the engine revision the
/// compositor renders — neither of which this class can see.</para>
///
/// <para><b>An unexpected throw is the one outcome that does not stay.</b> Nothing here knows whether a
/// second session would fare any better, and the coordinator's own open-failure path already sets the
/// precedent: put the view back first, then let the failure go to <see cref="Input.CommandDispatcher"/>'s
/// onError — the window's Error dialog — so the person dismissing the message does not find the window
/// still claiming a Develop view.</para>
/// </summary>
/// <param name="exitAfterCommit">
/// <see cref="DevelopSessionCoordinator.ExitAfterCommit"/>: leaves the Develop view for a session that
/// has been committed — the panel goes and the session is DISPOSED rather than cancelled. Taken as a
/// delegate rather than the coordinator itself because it is the only thing this needs from it; the
/// open session arrives as an argument, from the registrar's own lookup.
/// </param>
/// <param name="report">
/// How a notice reaches the person. A themed Warning dialog in the shipped window: everything reported
/// here is doc 00's warnings-not-errors kind — the commit did something, and there is a consequence
/// worth saying out loud.
/// </param>
/// <param name="operations">Shows the bake in the status bar's progress cell when it runs long. Null shows nothing.</param>
public sealed class EditInEditorCommand(
    Action<EditorDocument> exitAfterCommit,
    Action<string> report,
    OperationTracker? operations = null
)
{
    /// <summary>
    /// What the status bar's progress row calls this, and the engine command's own
    /// <c>DisplayName</c> — so the row and the history entry the commit writes say the same word.
    /// </summary>
    internal const string OperationName = "Develop";

    internal const string BaseChangedNotice =
        "The layers above the base were edited against its previous pixels, so they may read "
        + "differently now that the developed picture is underneath them.";

    internal const string BaseLayerEditsDiscardedNotice =
        "Committing rebuilt the base layer from the pixels Develop captured, so the brush strokes "
        + "painted on that layer since are being discarded. Undo restores them.";

    internal const string CancelledNotice = "Edit in Editor was cancelled, so nothing was baked into the base layer.";

    internal const string RefusedNotice = "Edit in Editor could not be applied to this picture, so the base layer is unchanged.";

    /// <summary>
    /// The documents whose commit is in flight, and the whole of what makes Edit in Editor grey while one
    /// runs. Keyed by workspace rather than a single flag because ONE of these serves the whole window:
    /// two pictures may each be baking, and a flag would let the second press on one document refuse the
    /// first press on another.
    ///
    /// <para>Reference identity, and no comparer: a workspace is the document's identity here, and the
    /// registry hands out the same instance for a document's whole life. Read and written only on the UI
    /// thread, like every other per-document map in this shell.</para>
    /// </summary>
    private readonly HashSet<EditorDocument> _committing = [];

    /// <summary>
    /// Whether <paramref name="workspace"/> is already baking. <see cref="DevelopCommandRegistrar"/> asks
    /// so the menu row greys and the panel's button stops dispatching while a bake is under way, which is
    /// the visible half of the guard below.
    /// </summary>
    public bool IsCommitting(EditorDocument workspace) => _committing.Contains(workspace);

    public async Task ExecuteAsync(EditorDocument workspace, IDocumentDevelopPort port, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(workspace);
        ArgumentNullException.ThrowIfNull(port);

        // A bake yields to the message loop, and were this set not here nothing would stop a second press
        // reaching the engine: the panel's button carries no predicate of its own, the coordinator
        // invokes it fire-and-forget, and the registration's predicate stays true until this returns.
        // With the set, both routes are already stopped one level up -- CommandDispatcher.InvokeAsync
        // re-checks CanRun, and the panel's button dispatches CommandId.CommitDevelop like the menu row
        // does -- so the early return below is belt-and-braces rather than the only barrier. The
        // engine does refuse the second -- v0.19's InteractiveSession<TValue> holds one interlocked
        // state, and a commit against a session already Committing throws "a commit is already in
        // flight" -- but it refuses by THROWING, and a double press is not a fault to show a person an
        // error dialog for. So this still swallows the second press. It survives v0.19 on its own terms
        // -- as does ExitAfterCommit, which the success path still needs -- and what it buys is no
        // longer correctness (the engine has that) but the greyed menu row and dead button that
        // IsCommitting drives, which is what makes the second press visibly a no-op instead of a dialog.
        if (!_committing.Add(workspace))
            return;
        try
        {
            await CommitAsync(workspace, port, ct).ConfigureAwait(true);
        }
        finally
        {
            // In a finally rather than after the awaits: every path below leaves through a return, and
            // the throwing one leaves through the exception the error funnel wants. A workspace left in
            // this set would grey Edit in Editor for the rest of the document's life.
            _committing.Remove(workspace);
        }
    }

    private async Task CommitAsync(EditorDocument workspace, IDocumentDevelopPort port, CancellationToken ct)
    {
        DevelopCommitOutcome outcome;
        try
        {
            // Reverse-order using (cts then scope), as NewFromClipboardCommand: scope.Dispose() runs
            // first and marks completion synchronously (OperationTracker.Complete), so by the time
            // cts.Dispose() runs, Cancel is already inert and cannot reach a disposed token.
            // longRunning stays false for the same reason it does there — a develop small enough to
            // finish inside SurfaceDelay must not flash a progress row.
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            using var scope = operations?.Begin(OperationName, cts, longRunning: false);
            // No progress: IDocumentDevelopPort.CommitAsync takes an IProgress<double> for signature
            // parity only — the engine entry point it adapts carries no progress channel of its own, so
            // an adapter wired in here could never be called. The row shows as indeterminate, which is
            // what a RunningOperation with no fraction means, and it still carries Cancel.
            outcome = await port.CommitAsync(null, cts.Token).ConfigureAwait(true);
        }
        catch (OperationCanceledException)
        {
            // The view stays exactly where it is, over the session the engine re-armed. Nothing to undo
            // and nothing to reopen -- only the notice, because a cancelled bake that said nothing would
            // read as one that quietly worked.
            report(CancelledNotice);
            return;
        }
        catch (Exception)
        {
            // The view goes back FIRST and the failure is then left to CommandDispatcher's onError,
            // which is this window's Error dialog. Not routed through `report`: that seam is the
            // warnings one, and an unexpected failure told under a Warning heading reads as something
            // the person may safely ignore. The ordering is the coordinator's own open-failure
            // precedent — whoever dismisses the dialog must not find the window still claiming a
            // Develop view with nothing behind it.
            Leave(workspace);
            throw;
        }

        if (!outcome.Committed)
        {
            // A refusal, not a throw: Document.ExecuteAsync turns every ImagingException into a
            // CommandResult.Fail, which the port reports here as Committed: false. The engine re-arms on
            // a refusal exactly as it does on a cancellation, so this stays put too. The failure's own
            // sentence does not survive DevelopCommitOutcome, so this says the little it can.
            report(RefusedNotice);
            return;
        }

        Leave(workspace);
        // Two independent warnings the same commit can raise together, said in one message so a person
        // reads both rather than dismissing one to find the other. Kept in their own words on purpose:
        // only the second means anything was lost, and a single sentence covering both would hide which
        // of the two happened.
        var notices = new List<string>(2);
        if (outcome.BaseChangedUnderEdits)
            notices.Add(BaseChangedNotice);
        if (outcome.BaseLayerEditsDiscarded)
            notices.Add(BaseLayerEditsDiscardedNotice);
        if (notices.Count > 0)
            report(string.Join("\n\n", notices));
    }

    /// <summary>
    /// Back to the Layers view, keeping what the commit wrote.
    /// <see cref="DevelopSessionCoordinator.ExitAfterCommit"/> throws when the workspace has already left
    /// Develop, which is the ordering guard it exists to be — but a person CAN leave through the
    /// switcher while the commit is in flight, and that is the precondition being read rather than an
    /// ordering being worked around. Their exit already ended the session; there is nothing left to do.
    /// </summary>
    private void Leave(EditorDocument workspace)
    {
        if (workspace.ViewMode == DocumentViewMode.Develop)
            exitAfterCommit(workspace);
    }
}
