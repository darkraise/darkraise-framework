using System.Collections.Immutable;
using Darkraise.Imaging.Editor.Ports;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Effects;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Tiles;
using Xunit;

namespace Darkraise.Imaging.Editor.Tests.Panels;

/// <summary>
/// GroupLayer and LayerCommon are both public, so the bottom → top reversal and the depth counter —
/// the projection's two silent-wrong-answer seams — can be pinned without a Document.
/// </summary>
public sealed class LayerTreeProjectionTests
{
    private static LayerCommon Common(
        uint id,
        string name,
        LayerMask? mask = null,
        ulong version = 0
    ) =>
        new(
            new LayerId(id),
            name,
            IsVisible: true,
            Opacity: 1f,
            FillOpacity: 1f,
            BlendMode.Normal,
            LayerLocks.None,
            ClipsToBelow: false,
            Mask: mask,
            LayerEffectStack.Empty,
            ContentVersion: version
        );

    private static FillLayer Leaf(
        uint id,
        string name,
        LayerMask? mask = null,
        ulong version = 0
    ) =>
        new FillLayer(
            Common(id, name, mask, version),
            new FillContent.SolidFill(new ColorRgba(0, 0, 0, 255))
        );

    // Disabled and unlinked, so the projection is forced to read the mask's real state: a projection
    // that hardcodes true, or one that never reads the mask at all, both fail this.
    private static LayerMask DisabledUnlinkedMask() =>
        new(
            MaskSurface.CreateUniform(new SizeI(1, 1), 255),
            defaultValue: 255,
            offset: new PointI(0, 0),
            enabled: false,
            linkedToLayer: false
        );

    // Enabled but unlinked: the two engine flags differ, so a swap of MaskEnabled/MaskLinked at the
    // projection's assignment site is detectable — same-valued fixtures cannot tell a swap apart.
    private static LayerMask EnabledUnlinkedMask() =>
        new(
            MaskSurface.CreateUniform(new SizeI(1, 1), 255),
            defaultValue: 255,
            offset: new PointI(0, 0),
            enabled: true,
            linkedToLayer: false
        );

    private static GroupLayer Group(uint id, string name, params LayerNode[] children) =>
        new(Common(id, name), [.. children]);

    // Children are bottom → top, so this root reads on screen as: top(5) / group(2)[ 4, 3 ] / bottom(1).
    private static GroupLayer Tree() =>
        Group(
            0,
            "Root",
            Leaf(1, "bottom"),
            Group(2, "group", Leaf(3, "inner one"), Leaf(4, "inner two")),
            Leaf(5, "top")
        );

    [Fact]
    public void Project_FlattensChildrenTopToBottom_WithGroupsFollowedByTheirContents()
    {
        var rows = LayerTreeProjection.Project(Tree());

        Assert.Equal(
            [new LayerId(5), new LayerId(2), new LayerId(4), new LayerId(3), new LayerId(1)],
            rows.Select(r => r.Id)
        );
    }

    [Fact]
    public void Project_CountsDepthFromTheRootsChildren()
    {
        var rows = LayerTreeProjection.Project(Tree());

        Assert.Equal([0, 0, 1, 1, 0], rows.Select(r => r.Depth));
    }

    [Fact]
    public void Project_ReportsTheRealParentOfEveryRow()
    {
        var rows = LayerTreeProjection.Project(Tree());

        Assert.Equal(
            [LayerId.Root, LayerId.Root, new LayerId(2), new LayerId(2), LayerId.Root],
            rows.Select(r => r.ParentId)
        );
    }

    [Fact]
    public void Project_MarksOnlyGroupsAsGroups()
    {
        var rows = LayerTreeProjection.Project(Tree());

        Assert.Equal([false, true, false, false, false], rows.Select(r => r.IsGroup));
    }

    [Fact]
    public void Project_NestsDeeperGroupsFurther()
    {
        var root = Group(0, "Root", Group(1, "outer", Group(2, "middle", Leaf(3, "leaf"))));

        var rows = LayerTreeProjection.Project(root);

        Assert.Equal([0, 1, 2], rows.Select(r => r.Depth));
    }

    [Fact]
    public void Project_CarriesEveryNodeFieldOntoTheRow()
    {
        var effects = new LayerEffectStack([
            Shadow(),
            Shadow(),
        ] // two, so a hardcoded 0 or 1 cannot pass
        );
        var node = new FillLayer(
            new LayerCommon(
                new LayerId(7),
                "mapped",
                IsVisible: false, // distinct from ClipsToBelow: a swap of the two bools is silent
                Opacity: 0.25f, // distinct from FillOpacity: a swap of the two floats is silent
                FillOpacity: 0.5f,
                BlendMode.Multiply,
                LayerLocks.Pixels | LayerLocks.Position,
                ClipsToBelow: true,
                Mask: null,
                effects,
                ContentVersion: 9
            ),
            new FillContent.SolidFill(new ColorRgba(1, 2, 3, 4))
        );

        var row = Assert.Single(LayerTreeProjection.Project(Group(0, "Root", node)));

        Assert.Equal(new LayerId(7), row.Id);
        Assert.Equal("mapped", row.Name);
        Assert.False(row.IsVisible);
        Assert.Equal(0.25f, row.Opacity);
        Assert.Equal(BlendMode.Multiply, row.Blend);
        Assert.Equal(LayerLocks.Pixels | LayerLocks.Position, row.Locks);
        Assert.True(row.ClipsToBelow);
        Assert.False(row.HasMask);
        Assert.Equal(2, row.EffectCount);
        Assert.False(row.IsGroup);
    }

    [Fact]
    public void Project_ReportsADisabledUnlinkedMasksOwnState()
    {
        var node = Leaf(1, "masked", DisabledUnlinkedMask());

        var row = Assert.Single(LayerTreeProjection.Project(Group(0, "Root", node)));

        Assert.True(row.HasMask);
        Assert.False(row.MaskEnabled);
        Assert.False(row.MaskLinked);
    }

    [Fact]
    public void Project_DoesNotSwapMaskEnabledAndMaskLinked()
    {
        var node = Leaf(1, "masked", EnabledUnlinkedMask());

        var row = Assert.Single(LayerTreeProjection.Project(Group(0, "Root", node)));

        Assert.True(row.HasMask);
        Assert.True(row.MaskEnabled);
        Assert.False(row.MaskLinked);
    }

    [Fact]
    public void Project_OfALayerWithNoMask_ReportsMaskDefaults()
    {
        var node = Leaf(1, "unmasked");

        var row = Assert.Single(LayerTreeProjection.Project(Group(0, "Root", node)));

        Assert.False(row.HasMask);
        Assert.False(row.MaskEnabled);
        Assert.False(row.MaskLinked);
    }

    [Fact]
    public void Project_OfAnEmptyRoot_IsEmpty() =>
        Assert.Empty(LayerTreeProjection.Project(Group(0, "Root")));

    /// <summary>
    /// The panel scopes thumbnail requests by this number, and LayerThumbnailRenderer caches both
    /// lanes under it, so a projection that dropped it or shared one node's version across the walk
    /// would make every row look permanently unchanged. Two distinct non-zero versions, so neither a
    /// hardcoded zero nor a single value copied to every row survives.
    /// </summary>
    [Fact]
    public void Project_CarriesEachNodesOwnContentVersion()
    {
        var rows = LayerTreeProjection.Project(
            Group(0, "Root", Leaf(1, "older", version: 7), Leaf(2, "newer", version: 41))
        );

        // Children are walked bottom -> top, so the second child leads the rows.
        Assert.Equal(41ul, rows[0].ContentVersion);
        Assert.Equal(7ul, rows[1].ContentVersion);
    }

    private static DropShadowEffect Shadow() =>
        new(
            new ColorRgba(0, 0, 0, 255),
            Opacity: 1f,
            DistancePx: 1,
            AngleDeg: 0,
            SizePx: 1,
            SpreadPct: 0f,
            BlendMode.Normal,
            Enabled: true
        );
}
