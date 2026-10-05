using Darkraise.Imaging.Color;
using Darkraise.Imaging.Kernels;

namespace Darkraise.Imaging.Documents.Commands;

public sealed class ConvertDepthCommand(ColorDepth target) : DocumentCommand
{
    public override string DisplayName => "Convert Depth";

    protected internal override DocumentRevision Apply(CommandContext ctx)
    {
        // No-op: Document.ExecuteAsync special-cases Apply returning ctx.Revision unchanged
        // (doc 02 §Depth conversion) — it must not be published as-is.
        if (ctx.Revision.Depth == target)
            return ctx.Revision;

        GroupLayer ConvertTree(GroupLayer group) // local fn captures target + ctx
        {
            var b = group.Children.ToBuilder();
            for (int i = 0; i < b.Count; i++)
                b[i] = b[i] switch
                {
                    RasterLayer r => r.WithSurface(
                            DepthConvert.Convert(r.Surface, target, ctx.Store, ctx.RecordDelta),
                            r.Offset
                        )
                        .WithCommon(r.Common with { ContentVersion = ctx.NextContentVersion() }),
                    GroupLayer g => ConvertTree(g),
                    var other => other, // masks stay Alpha8, unchanged
                };
            return group.WithChildren(b.ToImmutable());
        }

        ctx.MarkWholeCanvas();
        return ctx.With(root: ConvertTree(ctx.Revision.Root), depth: target);
    }
}
