namespace Darkraise.Imaging.Documents;

// Transform-selection entry point (doc 08 §Transform selection). Kept in its own partial, mirroring
// Transforms/DocumentMove.cs (X7), so the feature adds no lines to Document.cs beyond the one hook
// GetSelectionOutline needs to read the live gesture preview (see _activeTransformSelection below).
// Slot discipline matches BeginMove exactly: CAS the single interactive slot, pin the baseline, then
// build (and validate) the session — a validation throw (an unsupported transform kind, or no active
// selection) unwinds the pin and the active flag so the document is immediately reusable.
public sealed partial class Document
{
    // The active transform-selection session's live marching-ants preview, or null when no such session
    // is running (including while a DIFFERENT kind of interactive session — Move, adjustment scrub — is
    // running: those never set this field). A plain reference field is enough: writes/reads go through
    // Volatile.Write/Read, SelectionOutline is immutable, and the only consumer is GetSelectionOutline's
    // snapshot read, so no lock is needed.
    private Selections.TransformSelectionSession? _activeTransformSelection;

    public Selections.ITransformSelectionSession BeginTransformSelection(
        Selections.TransformSelectionDescriptor descriptor
    )
    {
        ArgumentNullException.ThrowIfNull(descriptor);
        if (Interlocked.CompareExchange(ref _interactiveActive, 1, 0) != 0)
            throw new InvalidOperationException("an interactive session is already active");
        var baseline = _revisions.Pin();
        _interactiveBaseline = baseline;
        Volatile.Write(ref _interactivePinReleased, 0);
        try
        {
            var session = Selections.TransformSelectionSession.Create(this, baseline, descriptor);
            Volatile.Write(ref _activeTransformSelection, session);
            return session;
        }
        catch
        {
            ReleaseInteractivePin();
            _interactiveBaseline = null;
            Volatile.Write(ref _interactiveActive, 0);
            throw;
        }
    }

    // Called from the session's Commit/Cancel, exactly once, BEFORE awaiting the terminal fold (see
    // TransformSelectionSession.CommitAsync/CancelAsync) so the hook stops seeing the stale preview
    // the instant the gesture ends rather than after the fold's terminal revision is already
    // published. CompareExchange so a session that (hypothetically) outlives its own slot ownership
    // can never clear a LATER session's reference.
    internal void ClearActiveTransformSelection(Selections.TransformSelectionSession session) =>
        Interlocked.CompareExchange(ref _activeTransformSelection, null, session);
}
