using Darkraise.Imaging.Documents;

namespace Darkraise.Imaging.Transforms.Commands;

// Resample-off mode (doc 08 §Image Size): rewrites the revision's PPI metadata and nothing else. No
// pixel is read or written, so the layer tree is shared by reference into the new revision.
public sealed class SetPpiCommand(double ppi) : DocumentCommand
{
    public override string DisplayName => "Set Resolution";

    protected internal override DocumentRevision Apply(CommandContext ctx)
    {
        if (double.IsNaN(ppi) || double.IsInfinity(ppi) || ppi <= 0)
            throw new InvalidTransformException(
                TransformErrorReason.ScaleOutOfRange,
                $"PPI must be a positive, finite value (was {ppi})."
            );
        if (ppi == ctx.Revision.Ppi)
            return ctx.Revision; // documented no-op: ExecuteAsync's ReferenceEquals guard skips it
        return ctx.With(ppi: ppi);
    }
}
