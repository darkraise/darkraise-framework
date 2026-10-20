using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Editor.Panels;
using Darkraise.Imaging.Editor.Ports;
using Darkraise.Imaging.Editor.Testing.Fakes;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;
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

    private static Rig Build(int firstLayerEffects = 0)
    {
        var source = new FakeLayerTreeSource();
        var model = new LayersPanelViewModel(source, new FakeLayerEditPort(), null);
        source.Publish([Row(1) with { EffectCount = firstLayerEffects }, Row(2), Row(3, isGroup: true)]);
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
    public void TheDropLine_PaintsOverTheLiftedRow()
    {
        using var rig = Build();
        rig.Tree.MouseDownForTest(MouseButton.Left, 120, 16);
        rig.Tree.MouseMoveForTest(120, 66); // the gap before row 2, which the lifted row centred on y 66 covers
        var ctx = new RecordingDrawingContext();

        rig.Tree.PaintForTest(ctx, Content);
        rig.Tree.PaintForegroundForTest(ctx, Content);

        var accent = ThemeManager.Current.Primary.Base;
        int plate = ctx.Calls.FindIndex(c =>
            c is RecordingDrawingContext.RoundedFill f && f.Color == ThemeManager.Current.Surface2
        );
        int line = ctx.Calls.FindIndex(c => c is RecordingDrawingContext.Line l && l.Color == accent && l.Y1 == 61);
        Assert.True(plate >= 0, "no lifted plate");
        Assert.True(line > plate, $"drop line at call {line}, lifted plate at call {plate}");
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

        Assert.Contains(ctx.Texts, t => t.Value == "layer 1" && t.Y >= 51 && t.Y < 51 + RowHeight);
        Assert.Contains(ctx.Shadows, s => s.X == 1 && s.Y == 51 && s.W == 238 && s.H == RowHeight && s.Value == BoxShadow.Md);
        Assert.Contains(
            ctx.RoundedFills,
            f => f.X == 1 && f.Y == 51 && f.W == 238 && f.H == RowHeight && f.Color == ThemeManager.Current.Surface2
        );
    }

    [Fact]
    public void TheLiftedCopy_LinesUpWithItsSlot()
    {
        using var rig = Build();
        rig.Tree.MouseDownForTest(MouseButton.Left, 120, 16);
        rig.Tree.MouseMoveForTest(120, 66);
        var ctx = new RecordingDrawingContext();

        rig.Tree.PaintForTest(ctx, Content);
        rig.Tree.PaintForegroundForTest(ctx, Content);

        var names = ctx.Texts.Where(t => t.Value == "layer 1").ToList();
        Assert.Equal(2, names.Count);
        Assert.Equal(names[0].X, names[1].X);
    }

    [Fact]
    public void OnlyTheRealSlotIsDragged_NotTheLiftedCopy()
    {
        using var rig = Build();
        rig.Tree.MouseDownForTest(MouseButton.Left, 120, 16);
        var original = rig.Tree.ItemTemplate!;
        var calls = new List<(Rectangle Bounds, bool Dragged, bool Lifting)>();
        rig.Tree.ItemTemplate = (ctx, c) =>
        {
            if ((LayerId)c.Node.Tag! == new LayerId(1))
                calls.Add((c.Bounds, rig.Tree.IsDragged(c.Node), rig.Tree.PaintingLifted));
            original(ctx, c);
        };
        rig.Tree.MouseMoveForTest(120, 66);

        Paint(rig.Tree);

        var lifted = calls.Single(c => c.Lifting);
        Assert.False(lifted.Dragged);
        Assert.True(lifted.Lifting);
        var slot = calls.Single(c => !c.Lifting);
        Assert.True(slot.Dragged);
        Assert.False(slot.Lifting);
    }

    [Fact]
    public void TheGapMark_IsARingAtTheLeadingEndOfALineAlongTheGap()
    {
        using var rig = Build();
        rig.Tree.MouseDownForTest(MouseButton.Left, 120, 16);
        rig.Tree.MouseMoveForTest(120, 66); // the gap before row 2, whose top edge is y 61
        var ctx = new RecordingDrawingContext();

        rig.Tree.PaintForegroundForTest(ctx, Content);

        var accent = ThemeManager.Current.Primary.Base;
        float ring = EditorMetrics.SmallGlyph / 2f;
        Assert.Equal(
            new RecordingDrawingContext.Ellipse(2, 61 - (ring / 2f), ring, ring, accent, 2f, Filled: false),
            Assert.Single(ctx.Ellipses, e => e.Color == accent)
        );
        Assert.Equal(
            new RecordingDrawingContext.Line(2 + ring, 61, 239, 61, accent, 2f),
            Assert.Single(ctx.Lines, l => l.Color == accent)
        );
    }

    [Fact]
    public void TheIntoMark_OutlinesTheRowInsideItsEdges()
    {
        using var rig = Build();
        rig.Tree.MouseDownForTest(MouseButton.Left, 120, 16);
        rig.Tree.MouseMoveForTest(120, 76); // row 2's middle third: into the group
        var ctx = new RecordingDrawingContext();

        rig.Tree.PaintForegroundForTest(ctx, Content);

        var accent = ThemeManager.Current.Primary.Base;
        Assert.Equal(
            new RecordingDrawingContext.Outline(2, 62, 236, RowHeight - 2, accent, 2f),
            Assert.Single(ctx.RoundedOutlines, o => o.Color == accent)
        );
    }

    [Fact]
    public void TheLiftedCopy_LeavesTheRealRowsFocusSquaresAndBadgeAlone()
    {
        using var rig = Build(firstLayerEffects: 1);
        using (var ctx = new HeadlessDrawingContext())
            rig.Tree.PaintForTest(ctx, Content);
        var squares = Assert.NotNull(rig.Tree.FocusRects(new LayerId(1)));
        var badge = Assert.NotNull(rig.Tree.EffectBadgeRect(new LayerId(1)));
        rig.Tree.MouseDownForTest(MouseButton.Left, 120, 16);

        rig.Tree.MouseMoveForTest(120, 120);
        Paint(rig.Tree);

        Assert.Equal(squares, rig.Tree.FocusRects(new LayerId(1)));
        Assert.Equal(badge, rig.Tree.EffectBadgeRect(new LayerId(1)));
    }

    [Fact]
    public void TheLiftedRowAndTheDropMark_ClipToTheListsRoundedInside()
    {
        using var rig = Build();
        rig.Tree.MouseDownForTest(MouseButton.Left, 120, 16);
        rig.Tree.MouseMoveForTest(120, 66);
        var ctx = new RecordingDrawingContext();

        rig.Tree.PaintForegroundForTest(ctx, Content);

        Assert.True(ThemeManager.Current.RadiusLg > 1);
        var inside = new RecordingDrawingContext.RoundedClip(
            1,
            1,
            238,
            198,
            new CornerRadius(ThemeManager.Current.RadiusLg - 1f)
        );
        var accent = ThemeManager.Current.Primary.Base;
        int shadow = ctx.Calls.FindIndex(c => c is RecordingDrawingContext.Shadow);
        int ring = ctx.Calls.FindIndex(c => c is RecordingDrawingContext.Ellipse e && e.Color == accent);
        Assert.True(shadow > 0 && ring > 0, $"shadow at call {shadow}, ring at call {ring}");
        Assert.Equal(inside, ctx.Calls[shadow - 1]);
        Assert.Equal(inside, ctx.Calls[ring - 1]);
    }
}
