using System.Collections.Immutable;
using Darkraise.Imaging.Adjustments;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Documents.Commands;
using Darkraise.Imaging.Editor.Panels;
using Darkraise.Imaging.Editor.Ports;
using Darkraise.Imaging.Editor.Testing.Fakes;
using Xunit;

namespace Darkraise.Imaging.Editor.Tests.Panels;

/// <summary>
/// v0.13's four FR-DOC-15 operations on <see cref="LayersPanelViewModel"/> — merge down, merge
/// visible, flatten and rasterize — plus the predicates the Layer menu and the two chords read.
///
/// <para><b>Why the predicates are tested as hard as the methods.</b> Three of these operations
/// have engine-side refusals that a person meets as a thrown command rather than a disabled row:
/// <c>MergeDownCommand</c> refuses the bottom layer of a parent and refuses merging onto an adjustment
/// layer. A predicate that says only "something is selected" would offer a row the engine is about to
/// reject, which is the mistake <c>CanTransformSelection</c> already exists to avoid for the transform
/// rows. So each predicate mirrors its command's own refusals, and the truth tables below are the
/// mirror.</para>
/// </summary>
public sealed class LayerOperationsTests
{
    private static LayerRowInfo Row(
        int id,
        int depth = 0,
        int parent = 0,
        bool visible = true,
        bool group = false,
        AdjustmentKind? adjustment = null,
        bool clips = false
    ) =>
        new(
            new LayerId((uint)id),
            new LayerId((uint)parent),
            depth,
            $"layer {id}",
            visible,
            1f,
            BlendMode.Normal,
            LayerLocks.None,
            false,
            clips,
            0,
            group,
            adjustment
        );

    private static (LayersPanelViewModel Model, FakeLayerEditPort Edit) Build(params LayerRowInfo[] rows)
    {
        var tree = new FakeLayerTreeSource();
        var edit = new FakeLayerEditPort();
        var model = new LayersPanelViewModel(tree, edit, null);
        tree.Publish([.. rows]);
        return (model, edit);
    }

    // Rows arrive top-to-bottom, so the LAST row in the collection is the bottom of the document.
    private static LayerRowInfo[] TwoRasterRows() => [Row(2), Row(1)];

    [Fact]
    public async Task MergeDown_SendsMergeDownForTheSelectedLayer()
    {
        var (model, edit) = Build(TwoRasterRows());
        model.Select(new LayerId(2u), additive: false);

        var result = await model.MergeDownAsync(TestContext.Current.CancellationToken);

        Assert.True(result.Succeeded);
        Assert.Equal("cmd:MergeDownCommand", Assert.Single(edit.Log));
    }

    [Fact]
    public async Task MergeDown_WithNothingSelected_SendsNothing()
    {
        var (model, edit) = Build(TwoRasterRows());

        var result = await model.MergeDownAsync(TestContext.Current.CancellationToken);

        Assert.False(result.Succeeded);
        Assert.Empty(edit.Log);
    }

    [Fact]
    public async Task MergeVisible_SendsMergeVisible_AndNeedsNoSelection()
    {
        var (model, edit) = Build(TwoRasterRows());

        var result = await model.MergeVisibleAsync(TestContext.Current.CancellationToken);

        Assert.True(result.Succeeded);
        Assert.Equal("cmd:MergeVisibleCommand", Assert.Single(edit.Log));
    }

    [Fact]
    public async Task Flatten_SendsFlatten_AndNeedsNoSelection()
    {
        var (model, edit) = Build(TwoRasterRows());

        var result = await model.FlattenAsync(TestContext.Current.CancellationToken);

        Assert.True(result.Succeeded);
        Assert.Equal("cmd:FlattenCommand", Assert.Single(edit.Log));
    }

    /// <summary>
    /// One command per selected layer, bracketed into a single history group — the same shape the mask
    /// operations use, because "rasterize three layers" is one thing a person did and must be one undo.
    /// </summary>
    [Fact]
    public async Task Rasterize_SendsOneCommandPerSelectedLayer_InOneHistoryGroup()
    {
        var (model, edit) = Build(Row(3), Row(2), Row(1));
        model.Select(new LayerId(3u), additive: false);
        model.Select(new LayerId(2u), additive: true);

        var result = await model.RasterizeSelectedAsync(TestContext.Current.CancellationToken);

        Assert.True(result.Succeeded);
        Assert.Equal(["group:Rasterize Layer", "cmd:RasterizeLayerCommand", "cmd:RasterizeLayerCommand", "endgroup"], edit.Log);
    }

    [Fact]
    public async Task Rasterize_WithNothingSelected_SendsNothing()
    {
        var (model, edit) = Build(TwoRasterRows());

        var result = await model.RasterizeSelectedAsync(TestContext.Current.CancellationToken);

        Assert.False(result.Succeeded);
        Assert.Empty(edit.Log);
    }

    // ---- predicates ----

    [Fact]
    public void CanMergeDown_NeedsExactlyOneSelection()
    {
        var (model, _) = Build(Row(3), Row(2), Row(1));
        Assert.False(model.CanMergeDown); // nothing selected

        model.Select(new LayerId(3u), additive: false);
        Assert.True(model.CanMergeDown);

        model.Select(new LayerId(2u), additive: true);
        Assert.False(model.CanMergeDown); // two selected: MergeDownCommand names ONE layer
    }

    /// <summary>
    /// <c>MergeDownCommand</c> throws <c>MergeTargetNotBakeable</c> ("no layer below") at index 0, so
    /// the bottom row of a parent must not offer the row at all.
    /// </summary>
    [Fact]
    public void CanMergeDown_IsFalseForTheBottomLayer()
    {
        var (model, _) = Build(Row(2), Row(1));
        model.Select(new LayerId(1u), additive: false);

        Assert.False(model.CanMergeDown);
    }

    /// <summary>The command's second refusal: "cannot merge onto adjustment".</summary>
    [Fact]
    public void CanMergeDown_IsFalseWhenTheLayerBelowIsAnAdjustment()
    {
        var (model, _) = Build(Row(2), Row(1, adjustment: AdjustmentKind.Invert));
        model.Select(new LayerId(2u), additive: false);

        Assert.False(model.CanMergeDown);
    }

    [Theory]
    [InlineData(false, true)]
    [InlineData(true, false)]
    public void CanMergeDown_IsFalseForAHiddenLayer(bool aboveIsVisible, bool belowIsVisible)
    {
        var (model, _) = Build(Row(2, visible: aboveIsVisible), Row(1, visible: belowIsVisible));
        model.Select(new LayerId(2u), additive: false);

        Assert.False(model.CanMergeDown);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, true)]
    public void CanMergeDown_OntoAClippedLayer_NeedsAClippedLayer(bool clips, bool expected)
    {
        var (model, _) = Build(Row(3, clips: clips), Row(2, clips: true), Row(1));
        model.Select(new LayerId(3u), additive: false);

        Assert.Equal(expected, model.CanMergeDown);
    }

    /// <summary>
    /// Depth matters: "the layer below" means the next sibling under the same parent, not the next row
    /// on screen. A row that is the first child of a group has a row beneath it in the flattened list
    /// and no sibling below it in the tree.
    /// </summary>
    [Fact]
    public void CanMergeDown_IsFalseForTheBottomChildOfAGroup()
    {
        var (model, _) = Build(
            Row(10, group: true),
            Row(11, depth: 1, parent: 10),
            Row(1) // a root-level sibling BELOW the group, at depth 0
        );
        model.Select(new LayerId(11u), additive: false);

        Assert.False(model.CanMergeDown);
    }

    [Fact]
    public void CanMergeVisible_NeedsTwoVisibleLayers()
    {
        var (single, _) = Build(Row(1));
        Assert.False(single.CanMergeVisible);

        var (hidden, _) = Build(Row(2, visible: false), Row(1));
        Assert.False(hidden.CanMergeVisible); // only one of them is visible

        var (both, _) = Build(TwoRasterRows());
        Assert.True(both.CanMergeVisible);
    }

    [Fact]
    public void CanRasterizeSelection_RefusesGroupsAndAdjustments()
    {
        var (model, _) = Build(Row(3), Row(2, group: true), Row(1, adjustment: AdjustmentKind.Invert));
        Assert.False(model.CanRasterizeSelection); // nothing selected

        model.Select(new LayerId(3u), additive: false);
        Assert.True(model.CanRasterizeSelection);

        model.Select(new LayerId(2u), additive: true);
        Assert.False(model.CanRasterizeSelection); // a group in the selection refuses the whole set

        model.Select(new LayerId(1u), additive: false);
        Assert.False(model.CanRasterizeSelection);
    }
}
