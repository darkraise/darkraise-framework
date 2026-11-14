using System.Reflection;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Editor.Canvas;
using Darkraise.Imaging.Editor.Input;
using Darkraise.Imaging.Editor.Panels;
using Darkraise.Imaging.Editor.Ports;
using Darkraise.Imaging.Editor.Testing.Fakes;
using Darkraise.Imaging.Editor.Tools;
using Darkraise.Imaging.Ops.Paint;
using Darkraise.Imaging.Ops.Paint.Commands;
using Darkraise.Imaging.Primitives;
using Darkraise.Win32UI.Controls;
using Xunit;

namespace Darkraise.Imaging.Editor.Tests.Tools;

/// <summary>D138: the tools act on the target the Layers panel shows, and refuse what that target cannot take.</summary>
public sealed class TargetRuleTests
{
    private static readonly LayerId Layer = new(3);

    private static LayerRowInfo Row(bool visible = true, bool hasMask = false) =>
        new(Layer, new LayerId(0), 0, "Layer", visible, 1f, BlendMode.Normal, LayerLocks.None, hasMask, false, 0, false);

    private static (ImageEditorWorkspace Workspace, FakeDocumentSurface Surface) Open(EditorTestHost h, LayerRowInfo row)
    {
        var workspace = h.AddWorkspace();
        var surface = new FakeDocumentSurface();
        surface.LayerTree.Publish([row]);
        h.Documents.Add(new EditorDocument(surface, "a.png", post: action => action()));
        return (workspace, surface);
    }

    [EditorFact]
    public void TheGradient_DrawsOnTheTargetTheContextNames()
    {
        var port = new FakeGradientPort();
        var tool = new GradientToolController(ToolId.Gradient, new GradientOptionsViewModel());
        tool.Activate(
            new ToolContext(
                () => new CanvasViewState(1.0, new PointD(0, 0)),
                _ => { },
                new ToolColorState(),
                () => null,
                () => Layer,
                GetPaintTarget: () => PaintTargetKind.LayerMask,
                GetGradient: () => port
            )
        );

        tool.PointerDown(new CanvasPointerEvent(new PointD(1, 1), new PointD(1, 1), PointerButton.Left, KeyModifiers.None, 1));

        Assert.Contains("target:LayerMask", port.Log);
    }

    [EditorTheory]
    [InlineData(ToolId.Brush)]
    [InlineData(ToolId.Eraser)]
    [InlineData(ToolId.PaintBucket)]
    [InlineData(ToolId.Gradient)]
    [InlineData(ToolId.Move)]
    [InlineData(ToolId.Clone)]
    public async Task APressOnAHiddenLayer_IsRefused_AndSaysTheLayerIsHidden(ToolId tool)
    {
        await using var h = new EditorTestHost();
        var (workspace, _) = Open(h, Row(visible: false));

        Assert.True(workspace.Canvas.RefusePointerDown!(tool));

        Assert.Contains("is hidden", workspace.Status.Message);
    }

    [EditorTheory]
    [InlineData(ToolId.Clone)]
    [InlineData(ToolId.HealingBrush)]
    [InlineData(ToolId.SpotHeal)]
    public async Task WithTheMaskFocused_CloningAndHealing_AreRefusedWithAReason(ToolId tool)
    {
        await using var h = new EditorTestHost();
        var (workspace, _) = Open(h, Row(hasMask: true));
        workspace.LayersModelForTest!.SetFocus(Layer, MaskFocus.Mask);

        Assert.True(workspace.Canvas.RefusePointerDown!(tool));

        Assert.Contains("mask", workspace.Status.Message);
    }

    [EditorTheory]
    [InlineData(ToolId.Gradient)]
    [InlineData(ToolId.PaintBucket)]
    [InlineData(ToolId.Brush)]
    public async Task WithTheMaskFocused_TheFillingTools_TakeThePress(ToolId tool)
    {
        await using var h = new EditorTestHost();
        var (workspace, _) = Open(h, Row(hasMask: true));
        workspace.LayersModelForTest!.SetFocus(Layer, MaskFocus.Mask);

        Assert.False(workspace.Canvas.RefusePointerDown!(tool));
    }

    [EditorFact]
    public void TheBucket_FillsTheTargetTheContextNames()
    {
        var edit = new FakeLayerEditPort();
        var tool = new PaintBucketToolController(ToolId.PaintBucket, new BucketOptionsViewModel());
        tool.Activate(
            new ToolContext(
                () => new CanvasViewState(1.0, new PointD(0, 0)),
                _ => { },
                new ToolColorState(),
                () => null,
                () => Layer,
                GetPaintTarget: () => PaintTargetKind.LayerMask,
                GetEdit: () => edit
            )
        );

        tool.PointerDown(new CanvasPointerEvent(new PointD(1, 1), new PointD(1, 1), PointerButton.Left, KeyModifiers.None, 1));

        var command = Assert.IsType<BucketFillCommand>(Assert.Single(edit.Commands));
        var target = typeof(BucketFillCommand)
            .GetFields(BindingFlags.NonPublic | BindingFlags.Instance)
            .Single(f => f.FieldType == typeof(PaintTargetKind));
        Assert.Equal(PaintTargetKind.LayerMask, target.GetValue(command));
    }

    [EditorFact]
    public async Task CutWithNothingSelected_IsGreyed_AndSaysWhy()
    {
        await using var h = new EditorTestHost();
        var (workspace, surface) = Open(h, Row());
        var selection = (FakeSelectionPort)surface.Selection;

        Assert.False(workspace.Commands.CanExecute(CommandId.Cut));
        await workspace.Commands.InvokeAsync(CommandId.Cut);
        Assert.Empty(surface.EditPort.Commands);
        Assert.Contains("with nothing selected", workspace.Status.Message);

        selection.HasSelection = true;
        Assert.True(workspace.Commands.CanExecute(CommandId.Cut));
        Assert.True(workspace.Commands.CanExecute(CommandId.Copy));
    }
}
