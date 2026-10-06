using System.Collections.Immutable;
using Darkraise.Imaging.Editor.Ports;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Documents.Commands;
using Darkraise.Win32UI.Controls;

namespace Darkraise.Imaging.Editor.Panels;

/// <summary>An accepted drop, ready to become exactly one ReorderLayersCommand.</summary>
public readonly record struct LayerDropPlan(ImmutableArray<LayerId> Moving, LayerInsertion Target);

public static class LayerDropPlanner
{
    /// <summary>
    /// Maps a TreeView drop onto the engine's single reorder/reparent command; returns null when the
    /// drop must be vetoed. There is no reparent command — InsertRelation carries that distinction.
    /// </summary>
    public static LayerDropPlan? Plan(
        ImmutableArray<LayerRowInfo> rows,
        ImmutableArray<LayerId> dragged,
        LayerId target,
        TreeDropPosition position
    )
    {
        if (dragged.IsDefaultOrEmpty || rows.IsDefault)
            return null;
        int targetIndex = IndexOf(rows, target);
        if (targetIndex < 0)
            return null;
        if (position == TreeDropPosition.Into && !rows[targetIndex].IsGroup)
            return null; // TreeOps.Insert throws "anchor not a group"
        foreach (var id in dragged)
        {
            if (id == LayerId.Root || id == target || IndexOf(rows, id) < 0)
                return null; // ReorderLayersCommand rejects the root outright
            if (IsSelfOrDescendant(rows, target, id))
                return null; // a group cannot be dropped inside its own subtree
        }

        var relation = position switch
        {
            TreeDropPosition.Before => InsertRelation.Above,
            TreeDropPosition.After => InsertRelation.Below,
            _ => InsertRelation.InsideTop,
        };
        // ReorderLayersCommand re-inserts every id at the SAME anchor in sequence, and TreeOps.Insert
        // puts Above at anchor+1, Below at the anchor's own index and InsideTop at the end of
        // Children. The last id inserted therefore ends up nearest the anchor, which reverses the
        // moved block for Below and InsideTop unless the list is reversed here. The selection also
        // arrives in click order, so it is normalized to display order first.
        var ordered = rows.Where(r => dragged.Contains(r.Id)).Select(r => r.Id).ToImmutableArray();
        if (relation is InsertRelation.Below or InsertRelation.InsideTop)
            ordered = [.. ordered.Reverse()];
        return new LayerDropPlan(ordered, new LayerInsertion(target, relation));
    }

    public static ReorderLayersCommand ToCommand(in LayerDropPlan plan) =>
        new(plan.Moving, plan.Target);

    private static int IndexOf(ImmutableArray<LayerRowInfo> rows, LayerId id)
    {
        for (int i = 0; i < rows.Length; i++)
            if (rows[i].Id == id)
                return i;
        return -1;
    }

    private static bool IsSelfOrDescendant(
        ImmutableArray<LayerRowInfo> rows,
        LayerId candidate,
        LayerId ancestor
    )
    {
        var current = candidate;
        while (current != LayerId.Root)
        {
            if (current == ancestor)
                return true;
            int index = IndexOf(rows, current);
            if (index < 0)
                return false;
            current = rows[index].ParentId;
        }
        return false;
    }
}

public static class LayerVisibilityPlanner
{
    /// <summary>
    /// Photoshop Alt-click: hide every sibling of the target, or restore them all when the target is
    /// already the only visible one. The engine has no solo command, so this becomes N
    /// SetLayerPropertiesCommands inside one history group. Only genuine changes are emitted.
    /// </summary>
    public static ImmutableArray<(LayerId Id, bool IsVisible)> PlanSolo(
        ImmutableArray<LayerRowInfo> rows,
        LayerId target
    )
    {
        if (rows.IsDefault)
            return [];
        int index = IndexOf(rows, target);
        if (index < 0)
            return [];
        var self = rows[index];
        var siblings = rows.Where(r => r.ParentId == self.ParentId && r.Id != target).ToArray();
        bool alreadySoloed = self.IsVisible && Array.TrueForAll(siblings, s => !s.IsVisible);

        var builder = ImmutableArray.CreateBuilder<(LayerId, bool)>();
        foreach (var sibling in siblings)
            if (sibling.IsVisible != alreadySoloed)
                builder.Add((sibling.Id, alreadySoloed));
        if (!alreadySoloed && !self.IsVisible)
            builder.Add((self.Id, true));
        return builder.ToImmutable();
    }

    /// <summary>
    /// The plain eye click. The decision is the negation, and a SetLayerPropertiesCommand exposes
    /// none of its arguments, so it is made here where a test can read it. Null when the row is gone.
    /// </summary>
    public static LayerPropertyChanges? PlanToggle(
        ImmutableArray<LayerRowInfo> rows,
        LayerId target
    )
    {
        if (rows.IsDefault)
            return null;
        int index = IndexOf(rows, target);
        return index < 0 ? null : new LayerPropertyChanges(IsVisible: !rows[index].IsVisible);
    }

    private static int IndexOf(ImmutableArray<LayerRowInfo> rows, LayerId id)
    {
        for (int i = 0; i < rows.Length; i++)
            if (rows[i].Id == id)
                return i;
        return -1;
    }
}

public static class LayerOpacity
{
    // LayerNode.Opacity is 0..1 and LayerPropertyChanges.Opacity is float?, while the framework
    // Slider.Value is an unclamped double percentage — convert explicitly at that seam.
    public static float FromPercent(double percent) => (float)(Math.Clamp(percent, 0, 100) / 100.0);

    public static double ToPercent(float opacity) => Math.Clamp(opacity, 0f, 1f) * 100.0;

    public static LayerPropertyChanges ChangeFromPercent(double percent) =>
        new(Opacity: FromPercent(percent));
}

public static class LayerBlendOptions
{
    // SetLayerPropertiesCommand throws PassThroughOnNonGroup when a non-group is given PassThrough,
    // so the dropdown must not offer it there.
    public static ImmutableArray<BlendMode> For(bool isGroup) =>
        isGroup
            ? [.. Enum.GetValues<BlendMode>()]
            : [.. Enum.GetValues<BlendMode>().Where(m => m != BlendMode.PassThrough)];
}
