using System.Collections.Immutable;
using Darkraise.Imaging.Editor.Panels;
using Darkraise.Imaging.Editor.Ports;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Documents.Commands;
using Darkraise.Win32UI.Controls;
using Xunit;

namespace Darkraise.Imaging.Editor.Tests.Panels;

public sealed class LayerPlannersTests
{
    // Plans are compared via ToArray(): ImmutableArray<T> implements IEquatable<ImmutableArray<T>>
    // as reference equality of the backing array, which xUnit prefers over sequence comparison — an
    // Assert.Equal straight onto the ImmutableArray fails even when the elements match.

    // Display order, top first:  top(1) / group(2) [ inner(3) ] / bottom(4)
    private static ImmutableArray<LayerRowInfo> Tree() =>
        [
            Row(1, LayerId.Root, 0, "top"),
            Row(2, LayerId.Root, 0, "group", isGroup: true),
            Row(3, new LayerId(2), 1, "inner"),
            Row(4, LayerId.Root, 0, "bottom"),
        ];

    private static LayerRowInfo Row(
        uint id,
        LayerId parent,
        int depth,
        string name,
        bool isGroup = false,
        bool visible = true
    ) =>
        new(
            new LayerId(id),
            parent,
            depth,
            name,
            visible,
            1f,
            BlendMode.Normal,
            LayerLocks.None,
            HasMask: false,
            ClipsToBelow: false,
            EffectCount: 0,
            isGroup
        );

    [Fact]
    public void Drop_BeforeASibling_IsAnAboveInsertion_InDisplayOrder()
    {
        var plan = LayerDropPlanner.Plan(
            Tree(),
            dragged: [new LayerId(1), new LayerId(4)],
            target: new LayerId(2),
            TreeDropPosition.Before
        );

        Assert.NotNull(plan);
        Assert.Equal(InsertRelation.Above, plan!.Value.Target.Relation);
        Assert.Equal(new LayerId(2), plan.Value.Target.Anchor);
        // ReorderLayersCommand re-inserts each id at the same anchor, so the LAST id ends up nearest
        // the anchor: Above must consume top-to-bottom order or the moved block lands upside down.
        Assert.Equal([new LayerId(1), new LayerId(4)], plan.Value.Moving.ToArray());
    }

    [Fact]
    public void Drop_AfterASibling_IsABelowInsertion_WithTheBlockReversed()
    {
        var plan = LayerDropPlanner.Plan(
            Tree(),
            dragged: [new LayerId(1), new LayerId(4)],
            target: new LayerId(2),
            TreeDropPosition.After
        );

        Assert.Equal(InsertRelation.Below, plan!.Value.Target.Relation);
        Assert.Equal([new LayerId(4), new LayerId(1)], plan.Value.Moving.ToArray());
    }

    [Fact]
    public void Drop_IntoAGroup_IsAnInsideTopInsertion()
    {
        var plan = LayerDropPlanner.Plan(
            Tree(),
            dragged: [new LayerId(1)],
            target: new LayerId(2),
            TreeDropPosition.Into
        );

        Assert.Equal(InsertRelation.InsideTop, plan!.Value.Target.Relation);
        Assert.Equal(new LayerId(2), plan.Value.Target.Anchor);
    }

    [Fact]
    public void Drop_IntoAGroup_ReversesTheBlockJustLikeBelow()
    {
        // InsideTop appends to Children, so the last id inserted is topmost — the single-id Into case
        // cannot tell a missing reversal from a present one.
        var plan = LayerDropPlanner.Plan(
            Tree(),
            dragged: [new LayerId(1), new LayerId(4)],
            target: new LayerId(2),
            TreeDropPosition.Into
        );

        Assert.Equal(InsertRelation.InsideTop, plan!.Value.Target.Relation);
        Assert.Equal([new LayerId(4), new LayerId(1)], plan.Value.Moving.ToArray());
    }

    [Fact]
    public void Drop_NormalizesTheDraggedBlockToDisplayOrder()
    {
        // TreeView hands over the selection in click order, which need not be display order.
        var plan = LayerDropPlanner.Plan(
            Tree(),
            dragged: [new LayerId(4), new LayerId(1)],
            target: new LayerId(2),
            TreeDropPosition.Before
        );

        Assert.Equal([new LayerId(1), new LayerId(4)], plan!.Value.Moving.ToArray());
    }

    [Theory]
    [InlineData(1u, 4u, TreeDropPosition.Into)] // Into a non-group: TreeOps throws "anchor not a group"
    [InlineData(2u, 3u, TreeDropPosition.Before)] // a group into its own descendant
    [InlineData(1u, 1u, TreeDropPosition.After)] // onto itself
    [InlineData(1u, 99u, TreeDropPosition.Before)] // unknown anchor
    public void Drop_IsVetoed(uint dragged, uint target, TreeDropPosition position) =>
        Assert.Null(
            LayerDropPlanner.Plan(Tree(), [new LayerId(dragged)], new LayerId(target), position)
        );

    [Fact]
    public void Drop_OfTheRootLayer_IsVetoed()
    {
        // Membership alone does not veto the root once a source chooses to surface it as a row.
        ImmutableArray<LayerRowInfo> rows =
        [
            Row(0, LayerId.Root, 0, "root", isGroup: true),
            Row(1, LayerId.Root, 0, "top"),
        ];

        Assert.Null(
            LayerDropPlanner.Plan(rows, [LayerId.Root], new LayerId(1), TreeDropPosition.Before)
        );
    }

    [Fact]
    public void Drop_OfAnEmptySelection_IsVetoed() =>
        Assert.Null(LayerDropPlanner.Plan(Tree(), [], new LayerId(2), TreeDropPosition.Before));

    [Fact]
    public void Solo_HidesOnlyTheSiblingsThatAreStillVisible()
    {
        ImmutableArray<LayerRowInfo> rows =
        [
            Row(1, LayerId.Root, 0, "a"),
            Row(2, LayerId.Root, 0, "b"),
            Row(3, LayerId.Root, 0, "c", visible: false),
        ];

        var plan = LayerVisibilityPlanner.PlanSolo(rows, new LayerId(2));

        // c is already hidden and b is the target, so exactly one command is worth issuing.
        Assert.Equal([(new LayerId(1), false)], plan.ToArray());
    }

    [Fact]
    public void Solo_OnAnAlreadySoloedLayer_RestoresEverySibling()
    {
        ImmutableArray<LayerRowInfo> rows =
        [
            Row(1, LayerId.Root, 0, "a", visible: false),
            Row(2, LayerId.Root, 0, "b"),
            Row(3, LayerId.Root, 0, "c", visible: false),
        ];

        var plan = LayerVisibilityPlanner.PlanSolo(rows, new LayerId(2));

        Assert.Equal([(new LayerId(1), true), (new LayerId(3), true)], plan.ToArray());
    }

    [Fact]
    public void Solo_OnAHiddenLayer_ShowsItWithoutRestoringTheHiddenSiblings()
    {
        // All-hidden is not "already soloed": dropping the target's own visibility from that test
        // turns an Alt-click on a hidden layer into a restore-everything.
        ImmutableArray<LayerRowInfo> rows =
        [
            Row(1, LayerId.Root, 0, "a", visible: false),
            Row(2, LayerId.Root, 0, "b", visible: false),
            Row(3, LayerId.Root, 0, "c", visible: false),
        ];

        var plan = LayerVisibilityPlanner.PlanSolo(rows, new LayerId(2));

        Assert.Equal([(new LayerId(2), true)], plan.ToArray());
    }

    [Fact]
    public void Solo_OnlyTouchesSiblingsUnderTheSameParent()
    {
        var plan = LayerVisibilityPlanner.PlanSolo(Tree(), new LayerId(1));

        // inner(3) lives under group(2); soloing a root-level layer must not reach into the group.
        Assert.Equal([(new LayerId(2), false), (new LayerId(4), false)], plan.ToArray());
    }

    [Fact]
    public void Solo_OnAnUnknownLayer_PlansNothing() =>
        Assert.Empty(LayerVisibilityPlanner.PlanSolo(Tree(), new LayerId(99)));

    [Fact]
    public void ToggleVisibility_InvertsWhicheverStateTheRowIsIn()
    {
        ImmutableArray<LayerRowInfo> rows =
        [
            Row(1, LayerId.Root, 0, "a"),
            Row(2, LayerId.Root, 0, "b", visible: false),
        ];

        var hide = LayerVisibilityPlanner.PlanToggle(rows, new LayerId(1));
        var show = LayerVisibilityPlanner.PlanToggle(rows, new LayerId(2));

        Assert.NotNull(hide);
        Assert.False(hide.IsVisible);
        Assert.NotNull(show);
        Assert.True(show.IsVisible);
        Assert.Null(LayerVisibilityPlanner.PlanToggle(rows, new LayerId(99)));
    }

    [Fact]
    public void Opacity_ConvertsPercentToTheEngineUnitScale()
    {
        Assert.Equal(0.5f, LayerOpacity.FromPercent(50));
        Assert.Equal(1f, LayerOpacity.FromPercent(150)); // Slider.Value is unclamped double
        Assert.Equal(0f, LayerOpacity.FromPercent(-1));
        Assert.Equal(100.0, LayerOpacity.ToPercent(1f));
    }

    [Fact]
    public void OpacityChange_CarriesTheUnitScaleIntoThePropertyChanges()
    {
        // The command itself exposes nothing, so this is the last inspectable point on the path from
        // a percent slider to LayerNode.Opacity.
        var changes = LayerOpacity.ChangeFromPercent(50);

        Assert.Equal(0.5f, changes.Opacity);
        Assert.Null(changes.IsVisible);
        Assert.Null(changes.Name);
    }

    [Fact]
    public void BlendOptions_OfferPassThroughToGroupsOnly()
    {
        Assert.Contains(BlendMode.PassThrough, LayerBlendOptions.For(isGroup: true));
        Assert.DoesNotContain(BlendMode.PassThrough, LayerBlendOptions.For(isGroup: false));
        Assert.Contains(BlendMode.Normal, LayerBlendOptions.For(isGroup: false));
    }
}
