using Darkraise.Imaging.Editor.Input;
using Darkraise.Imaging.Editor.Tools;
using Darkraise.Imaging.Primitives;
using Darkraise.Win32UI.Controls;
using Xunit;

namespace Darkraise.Imaging.Editor.Tests;

/// <summary>Spec §2: what a session with no features has.</summary>
public sealed class BaselineSessionTests
{
    [EditorFact]
    public async Task WithNoFeatures_TheRailHasTheFourBaselineTools()
    {
        await using var h = new EditorTestHost(features: EditorFeatures.None);
        var workspace = h.AddWorkspace();
        await h.OpenAsync(MinimalHostTests.Fixture());

        Assert.Equal(FeatureExpectations.BaselineTools, workspace.Tools.Rail.SelectMany(g => g.Variants));
        Assert.Equal(4, workspace.Rail.Slots.Count);
        Assert.False(workspace.TryHandleKey(KeyChord.Parse("B")));
        Assert.Equal(ToolId.Move, workspace.Tools.Active.Id);

        Assert.True(workspace.TryHandleKey(KeyChord.Parse("C")));
        await workspace.Shortcuts.LastInvocation!;
        Assert.Equal(ToolId.Crop, workspace.Tools.Active.Id);
    }

    private static void BindTheBrushToCtrlShiftB(IEditorSettingsStore settings) =>
        settings.Update(s => s with { Shortcuts = s.Shortcuts.SetItem(nameof(CommandId.ToolBrush), "Ctrl+Shift+B") });

    [EditorFact]
    public async Task WithNoFeatures_TheShortcutMapHoldsOnlyBaselineCommands()
    {
        await using var h = new EditorTestHost(features: EditorFeatures.None);
        var workspace = h.AddWorkspace();
        var bound = workspace.Shortcuts.Effective.Select(e => e.Binding.Command).ToArray();

        CommandId[] disabled =
        [
            CommandId.ToolBrush,
            CommandId.ToggleGuides,
            CommandId.ToggleGrid,
            CommandId.Preferences,
            CommandId.NewLayer,
            CommandId.FreeTransform,
            CommandId.SelectAll,
        ];
        foreach (var command in disabled)
            Assert.DoesNotContain(command, bound);
        Assert.Contains(CommandId.Undo, bound);
        Assert.Contains(CommandId.ToolMove, bound);
        Assert.All(bound, id => Assert.Contains(id, FeatureExpectations.BaselineCommands));
    }

    [EditorFact]
    public async Task ASavedOverrideForADisabledCommand_StaysInTheSettings_AndItsChordIsNotHandled()
    {
        await using var h = new EditorTestHost(BindTheBrushToCtrlShiftB, EditorFeatures.None);
        var workspace = h.AddWorkspace();

        Assert.False(workspace.TryHandleKey(KeyChord.Parse("Ctrl+Shift+B")));
        Assert.DoesNotContain(workspace.Shortcuts.Effective, e => e.Binding.Command == CommandId.ToolBrush);

        h.Session.Dispose();

        Assert.Equal("Ctrl+Shift+B", h.Settings.Current.Shortcuts[nameof(CommandId.ToolBrush)]);
    }

    [EditorFact]
    public async Task WithNoFeatures_ADocumentOpensCropsUndoesPastesAndFlattens()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var h = new EditorTestHost(features: EditorFeatures.None);
        var workspace = h.AddWorkspace();

        Assert.Equal(4, workspace.Rail.Slots.Count);
        Assert.False(workspace.Panels.Pane.Visible);
        Assert.False(workspace.RulerTop.Visible);
        Assert.False(workspace.RulerLeft.Visible);
        Assert.Equal(["Edit", "Image", "View"], EditorMenus.Build(workspace, _ => null).Select(m => m.Text));

        var document = await h.OpenAsync(MinimalHostTests.Fixture());
        var original = new SizeI(256, 256);
        Assert.Equal(original, document.Surface.CanvasSize);

        Assert.True(workspace.TryHandleKey(KeyChord.Parse("C")));
        await workspace.Shortcuts.LastInvocation!;
        var crop = Assert.IsType<CropToolController>(workspace.Tools.Active);
        var from = document.View.DocumentToScreen(new PointD(64, 64));
        var to = document.View.DocumentToScreen(new PointD(192, 160));
        int toX = (int)Math.Round(to.X);
        int toY = (int)Math.Round(to.Y);
        workspace.Canvas.HandleMouseDown(MouseButton.Left, (int)Math.Round(from.X), (int)Math.Round(from.Y));
        workspace.Canvas.HandleMouseMove(toX, toY);
        workspace.Canvas.HandleMouseUp(MouseButton.Left, toX, toY);
        Assert.True(workspace.Canvas.HandleKeyDown(0x0D));
        await crop.LastOperation;
        for (int i = 0; i < 200 && document.Surface.CanvasSize == original; i++)
            await Task.Delay(25, ct);
        var cropped = document.Surface.CanvasSize;
        Assert.True(
            cropped.Width < original.Width && cropped.Height < original.Height,
            $"the crop left the canvas at {cropped.Width} x {cropped.Height}"
        );

        await workspace.Commands.InvokeAsync(CommandId.Undo);
        for (int i = 0; i < 200 && document.Surface.CanvasSize != original; i++)
            await Task.Delay(25, ct);
        Assert.Equal(original, document.Surface.CanvasSize);

        h.ClipboardTransport.Paths = [MinimalHostTests.Fixture()];
        await workspace.Commands.InvokeAsync(CommandId.Paste);
        for (int i = 0; i < 200 && workspace.LayersModelForTest!.Rows.Count < 2; i++)
            await Task.Delay(25, ct);
        Assert.Equal(2, workspace.LayersModelForTest!.Rows.Count);

        var flattened = await document.Surface.Export.FlattenToRgba8Async(ct);
        Assert.Equal(original, flattened.Size);
        Assert.Equal(256 * 256 * 4, flattened.Rgba.Length);
        Assert.Empty(h.Errors);
    }
}
