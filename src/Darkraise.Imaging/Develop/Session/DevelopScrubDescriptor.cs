using Darkraise.Imaging.Documents;

namespace Darkraise.Imaging.Develop;

/// <summary>
/// Makes a develop scrub the same kind of gesture an adjustment-layer scrub already is: preview
/// revisions built from a pinned baseline that never enter history, collapsing to one entry at commit.
/// </summary>
public sealed class DevelopScrubDescriptor : IInteractiveDescriptor<DevelopSessionValue>
{
    public string DisplayName => "Develop";

    public IInteractiveHandler<DevelopSessionValue> CreateHandler(DocumentRevision baseline)
    {
        ArgumentNullException.ThrowIfNull(baseline);
        // Validate here, the way LayerOpacityScrubDescriptor and AdjustmentScrubDescriptor do:
        // BeginInteractive unwinds its baseline pin when CreateHandler throws, so a refusal at this
        // point leaves the document immediately reusable rather than wedged mid-gesture.
        if (baseline.Develop is not { } state)
            throw new DevelopSourceUnavailableException(
                "The revision carries no develop state, so there is no source to develop from. "
                    + "Enter Develop through Document.BeginDevelopAsync, which captures one."
            );
        if (baseline.FindLayer(state.BaseLayerId) is not RasterLayer baseLayer)
            throw new DevelopSourceUnavailableException(
                $"Develop's base layer {state.BaseLayerId.Value} is no longer a raster layer in this "
                    + "document, so a commit would have nowhere to write the developed pixels."
            );
        // A pixel lock discovered only at commit accepts the whole drag first and refuses at the end,
        // after the user has done the work. The command checks it too -- it is reachable outside a
        // session -- but the gesture has to refuse here, before it pins anything.
        if ((baseLayer.Locks & LayerLocks.Pixels) != 0)
            throw new LayerLockedException(
                baseLayer.Locks,
                $"Layer {baseLayer.Name} is locked for Pixels"
            );
        return new Handler();
    }

    private sealed class Handler : IInteractiveHandler<DevelopSessionValue>
    {
        // One command for both halves of the gesture, which is the seam's contract: the session runs
        // it through Document.PreviewInteractiveAsync for a frame and through CommitInteractiveAsync
        // for the commit, and the command reads CommandContext.IsPreview to tell which it is.
        public DocumentCommand BuildCommand(DevelopSessionValue value) =>
            new CommitDevelopCommand(value);
    }
}
