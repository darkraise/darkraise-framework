namespace Darkraise.Imaging.Documents;

// Move-tool entry point (doc 08 §Move tool). Kept in its own partial so the Move feature adds no lines
// to Document.cs. Mirrors BeginInteractive<TValue>'s slot discipline exactly: CAS the single interactive
// slot, pin the baseline, then build (and validate) the handler — a validation throw (unknown target or
// a Position lock) unwinds the pin and the active flag so the document is immediately reusable.
public sealed partial class Document
{
    public IInteractiveSession BeginMove(Transforms.MoveDescriptor descriptor)
    {
        ArgumentNullException.ThrowIfNull(descriptor);
        if (Interlocked.CompareExchange(ref _interactiveActive, 1, 0) != 0)
            throw new InvalidOperationException("an interactive session is already active");
        var baseline = _revisions.Pin();
        _interactiveBaseline = baseline;
        Volatile.Write(ref _interactivePinReleased, 0);
        try
        {
            var handler = Transforms.MoveHandler.Create(baseline, descriptor, _runtime.Store);
            return new Transforms.MoveSession(this, handler);
        }
        catch
        {
            ReleaseInteractivePin();
            _interactiveBaseline = null;
            Volatile.Write(ref _interactiveActive, 0);
            throw;
        }
    }
}
