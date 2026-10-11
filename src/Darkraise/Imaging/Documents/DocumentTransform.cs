namespace Darkraise.Imaging.Documents;

// Free-Transform entry point (doc 08 §Free Transform pipeline). Kept in its own partial so the Transform
// feature adds no lines to Document.cs. Mirrors BeginMove's slot discipline exactly: CAS the single
// interactive slot, pin the baseline, then build (and validate) the handler — a validation throw (unknown
// target, a Position/Pixels lock, an untransformable carrier, or a perspective selection-pixels gesture)
// unwinds the pin and the active flag so the document is immediately reusable.
public sealed partial class Document
{
    public Transforms.ITransformSession BeginTransform(Transforms.TransformDescriptor descriptor)
    {
        ArgumentNullException.ThrowIfNull(descriptor);
        if (Interlocked.CompareExchange(ref _interactiveActive, 1, 0) != 0)
            throw new InvalidOperationException("an interactive session is already active");
        var baseline = _revisions.Pin();
        _interactiveBaseline = baseline;
        Volatile.Write(ref _interactivePinReleased, 0);
        try
        {
            var handler = Transforms.TransformHandler.Create(baseline, descriptor, _runtime.Store, _runtime.Text);
            return new Transforms.TransformSession(this, handler, descriptor.PreviewLevelHint);
        }
        catch
        {
            ReleaseInteractivePin();
            _interactiveBaseline = null;
            Volatile.Write(ref _interactiveActive, 0);
            throw;
        }
    }

    /// <summary>
    /// Whether a Distort or Perspective gesture could start on <paramref name="target"/> now. Cheap: the app
    /// asks on every menu refresh.
    /// </summary>
    public bool SupportsPerspective(Transforms.TransformTarget target) =>
        Transforms.TransformHandler.SupportsPerspectiveFor(CurrentRevision, target);
}
