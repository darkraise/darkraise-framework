using System.Collections.Immutable;

namespace Darkraise.Imaging.Documents.Commands;

public sealed class GroupLayersCommand(ImmutableArray<LayerId> ids) : DocumentCommand
{
    public override string DisplayName => "Group Layers";

    /// <summary>The layers to wrap, so a caller's mapping can be asserted on.</summary>
    public ImmutableArray<LayerId> Ids => ids;

    protected internal override DocumentRevision Apply(CommandContext ctx)
    {
        if (ids.IsDefaultOrEmpty)
            throw new InvalidLayerOperationException(
                LayerOperationError.UnknownLayer,
                "no layers selected"
            );

        DocumentLimits.ValidateLayerCount(ctx.Revision.NodeCount + 1);

        var parent =
            TreeOps.FindParent(ctx.Revision.Root, ids[0], out _)
            ?? throw new InvalidLayerOperationException(
                LayerOperationError.UnknownLayer,
                "missing"
            );
        foreach (var id in ids) // require one common parent
            if (TreeOps.FindParent(ctx.Revision.Root, id, out _)?.Id != parent.Id)
                throw new InvalidLayerOperationException(
                    LayerOperationError.UnknownLayer,
                    "grouped layers must share a parent"
                );

        var selected = new HashSet<LayerId>();
        foreach (var id in ids)
            selected.Add(id);

        // New group lands at the topmost selected member's position (spec, doc 02 §Layer
        // operations). Once the selected siblings are removed, everything the topmost member
        // used to sit above has shifted down by however many selected siblings sat below it.
        int topmostIdx = -1;
        for (int i = 0; i < parent.Children.Length; i++)
            if (selected.Contains(parent.Children[i].Id) && i > topmostIdx)
                topmostIdx = i;
        int removedBelow = 0;
        for (int i = 0; i < topmostIdx; i++)
            if (selected.Contains(parent.Children[i].Id))
                removedBelow++;
        int insertIndex = topmostIdx - removedBelow;

        var members = ImmutableArray.CreateBuilder<LayerNode>();
        foreach (var child in parent.Children) // bottom -> top: preserve stacking order, not id order
            if (selected.Contains(child.Id))
                members.Add(child);

        var group = new GroupLayer(
            new LayerCommon(
                ctx.NewLayerId(),
                "Group",
                true,
                1f,
                1f,
                BlendMode.PassThrough,
                LayerLocks.None,
                false,
                null,
                LayerEffectStack.Empty,
                ctx.NextContentVersion()
            ),
            members.ToImmutable()
        );

        var rootAfter = ctx.Revision.Root;
        foreach (var id in ids)
            rootAfter = TreeOps.Remove(rootAfter, id);

        GroupLayer nextRoot;
        if (parent.Id == LayerId.Root)
        {
            nextRoot = rootAfter.WithChildren(rootAfter.Children.Insert(insertIndex, group));
        }
        else
        {
            // The pre-removal parent reference is stale once TreeOps.Remove rebuilds the tree, so
            // the parent must be re-located by id in the post-removal root.
            var parentAfter =
                FindGroup(rootAfter, parent.Id)
                ?? throw new InvalidLayerOperationException(
                    LayerOperationError.UnknownLayer,
                    "parent missing after removal"
                );
            nextRoot = TreeOps.Replace(
                rootAfter,
                parentAfter.Id,
                parentAfter.WithChildren(parentAfter.Children.Insert(insertIndex, group))
            );
        }

        ctx.MarkWholeCanvas();
        return ctx.With(root: nextRoot);
    }

    private static GroupLayer? FindGroup(GroupLayer node, LayerId id)
    {
        if (node.Id == id)
            return node;
        foreach (var child in node.Children)
            if (child is GroupLayer g)
            {
                var found = FindGroup(g, id);
                if (found is not null)
                    return found;
            }
        return null;
    }
}

public sealed class UngroupCommand(LayerId groupId) : DocumentCommand
{
    public override string DisplayName => "Ungroup";

    /// <summary>The group to dissolve, so a caller's mapping can be asserted on.</summary>
    public LayerId GroupId => groupId;

    protected internal override DocumentRevision Apply(CommandContext ctx)
    {
        if (groupId == LayerId.Root)
            throw new InvalidLayerOperationException(
                LayerOperationError.ModifyRoot,
                "cannot ungroup root"
            );
        if (ctx.RequireLayer(groupId) is not GroupLayer g)
            throw new InvalidLayerOperationException(
                LayerOperationError.UnknownLayer,
                "not a group"
            );
        var parent = TreeOps.FindParent(ctx.Revision.Root, groupId, out int idx)!;
        var children = parent.Children.RemoveAt(idx);
        for (int i = 0; i < g.Children.Length; i++)
            children = children.Insert(idx + i, g.Children[i]);
        ctx.MarkWholeCanvas();
        return ctx.With(
            root: TreeOps.Replace(ctx.Revision.Root, parent.Id, parent.WithChildren(children))
        );
    }
}

public sealed class SetClippingCommand(LayerId id, bool clipsToBelow) : DocumentCommand
{
    public override string DisplayName => "Clipping Mask";

    protected internal override DocumentRevision Apply(CommandContext ctx)
    {
        var node = ctx.RequireLayer(id);
        if (node is GroupLayer && clipsToBelow)
            throw new InvalidLayerOperationException(
                LayerOperationError.ClipGroup,
                "groups cannot clip"
            );
        ctx.MarkWholeCanvas();
        return ctx.With(
            root: TreeOps.Replace(
                ctx.Revision.Root,
                id,
                node.WithCommon(
                    node.Common with
                    {
                        ClipsToBelow = clipsToBelow,
                        ContentVersion = ctx.NextContentVersion(),
                    }
                )
            )
        );
    }
}
