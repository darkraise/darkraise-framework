using System.Collections.Immutable;
using Darkraise.Imaging.Primitives;

namespace Darkraise.Imaging.Documents;

public sealed class GroupLayer : LayerNode
{
    public GroupLayer(in LayerCommon c, ImmutableArray<LayerNode> children)
        : base(c) => Children = children;

    public ImmutableArray<LayerNode> Children { get; } // bottom → top

    internal override LayerNode WithCommon(in LayerCommon c) => new GroupLayer(c, Children);

    internal GroupLayer WithChildren(ImmutableArray<LayerNode> ch) => new(Common, ch);

    public static GroupLayer NewRoot(SizeI canvas) =>
        new(
            new LayerCommon(
                LayerId.Root,
                "Root",
                true,
                1f,
                1f,
                BlendMode.PassThrough,
                LayerLocks.None,
                false,
                null,
                LayerEffectStack.Empty,
                0
            ),
            ImmutableArray<LayerNode>.Empty
        );

    internal override void AddRefSurfaces()
    {
        base.AddRefSurfaces();
        foreach (var c in Children)
            c.AddRefSurfaces();
    }

    internal override void ReleaseSurfaces()
    {
        base.ReleaseSurfaces();
        foreach (var c in Children)
            c.ReleaseSurfaces();
    }
}
