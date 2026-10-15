using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Editor.Panels;
using Darkraise.Imaging.Editor.Ports;
using Darkraise.Imaging.Editor.Testing.Fakes;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout;
using Xunit;

namespace Darkraise.Imaging.Editor.Tests.Panels;

[Collection("ThemeManager")]
public sealed class LayersTreeViewDragTests
{
    public LayersTreeViewDragTests() => ThemeInitializer.Initialize();

    // Rows 30 high under the tree's 1 px border: row i spans 1 + 30i to 31 + 30i.
    private const int RowHeight = 30;
    private static readonly Rectangle Content = new(1, 1, 238, 198);

    private static LayerRowInfo Row(uint id, bool isGroup = false) =>
        new(
            new LayerId(id),
            LayerId.Root,
            0,
            $"layer {id}",
            true,
            1f,
            BlendMode.Normal,
            LayerLocks.None,
            false,
            false,
            0,
            isGroup
        );

    private sealed record Rig(LayersTreeView Tree, LayersPanelViewModel Model, IDisposable Attachment) : IDisposable
    {
        public void Dispose()
        {
            Attachment.Dispose();
            Model.Dispose();
        }
    }

    private static Rig Build()
    {
        var source = new FakeLayerTreeSource();
        var model = new LayersPanelViewModel(source, new FakeLayerEditPort(), null);
        source.Publish([Row(1), Row(2), Row(3, isGroup: true)]);
        var host = new Panel();
        var attachment = LayersPanelView.Attach(host, model);
        var tree = host.Children.OfType<LayersTreeView>().Single();
        tree.NodeHeight = RowHeight;
        tree.Width = 240;
        tree.Height = 200;
        return new Rig(tree, model, attachment);
    }

    private static void Paint(LayersTreeView tree)
    {
        using var ctx = new HeadlessDrawingContext();
        tree.PaintForTest(ctx, Content);
        tree.PaintForegroundForTest(ctx, Content);
    }

    private static TreeNode NodeOf(LayersTreeView tree, uint id) => tree.Nodes.Single(n => (LayerId)n.Tag! == new LayerId(id));

    [Fact]
    public void AboveTheTopThirdOfARow_TheMarkIsTheGapBeforeIt()
    {
        using var rig = Build();
        rig.Tree.MouseDownForTest(MouseButton.Left, 120, 16);

        rig.Tree.MouseMoveForTest(120, 66); // row 2's top third
        Paint(rig.Tree);

        var (position, row) = Assert.NotNull(rig.Tree.DropMarkForTest);
        Assert.Equal(TreeDropPosition.Before, position);
        Assert.Equal(61, row.Y);
    }

    [Fact]
    public void OverTheMiddleOfAGroup_TheMarkOutlinesIt()
    {
        using var rig = Build();
        rig.Tree.MouseDownForTest(MouseButton.Left, 120, 16);

        rig.Tree.MouseMoveForTest(120, 76); // row 2's middle third
        Paint(rig.Tree);

        var (position, row) = Assert.NotNull(rig.Tree.DropMarkForTest);
        Assert.Equal(TreeDropPosition.Into, position);
        Assert.Equal(61, row.Y);
    }

    [Fact]
    public void TheDraggedRowLiftsUnderThePointer_AndItsSlotIsMarkedDragged()
    {
        using var rig = Build();
        rig.Tree.MouseDownForTest(MouseButton.Left, 120, 16);

        rig.Tree.MouseMoveForTest(120, 66);
        Paint(rig.Tree);

        Assert.Equal(new Rectangle(1, 51, 238, RowHeight), rig.Tree.LiftedRowForTest);
        Assert.True(rig.Tree.IsDragged(NodeOf(rig.Tree, 1)));
        Assert.False(rig.Tree.IsDragged(NodeOf(rig.Tree, 2)));
    }

    [Fact]
    public void TheLiftedCopy_LeavesTheRealRowsHitZonesAlone()
    {
        using var rig = Build();
        using (var ctx = new HeadlessDrawingContext())
            rig.Tree.PaintForTest(ctx, Content);
        var eye = rig.Tree.VisibilityRect(new LayerId(1));
        rig.Tree.MouseDownForTest(MouseButton.Left, 120, 16);

        rig.Tree.MouseMoveForTest(120, 120);
        Paint(rig.Tree);

        Assert.Equal(eye, rig.Tree.VisibilityRect(new LayerId(1)));
    }

    [Fact]
    public void AfterTheDrop_NothingLiftsAndNothingIsMarked()
    {
        using var rig = Build();
        rig.Tree.MouseDownForTest(MouseButton.Left, 120, 16);
        rig.Tree.MouseMoveForTest(120, 66);

        rig.Tree.MouseUpForTest(MouseButton.Left, 120, 66);
        Paint(rig.Tree);

        Assert.Null(rig.Tree.LiftedRowForTest);
        Assert.Null(rig.Tree.DropMarkForTest);
        Assert.False(rig.Tree.IsDragged(NodeOf(rig.Tree, 1)));
    }

    [Fact]
    public void ThePlateIsTheRaisedSurfaceUnderAShadow()
    {
        using var rig = Build();
        rig.Tree.MouseDownForTest(MouseButton.Left, 120, 16);
        rig.Tree.MouseMoveForTest(120, 66);
        var ctx = new RecordingDrawingContext();

        rig.Tree.PaintForegroundForTest(ctx, Content);

        Assert.Equal(0.35f, LayersTreeView.DraggedSlotOpacity);
        Assert.Contains(ctx.Texts, t => t.Value == "layer 1" && t.Y >= 51 && t.Y < 51 + RowHeight);
    }
}
