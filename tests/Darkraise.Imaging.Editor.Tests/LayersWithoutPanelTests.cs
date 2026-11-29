using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Editor.Input;
using Darkraise.Imaging.Editor.Testing;
using Darkraise.Imaging.Editor.Tools;
using Darkraise.Imaging.Primitives;
using Darkraise.Win32UI.Controls;
using Xunit;

namespace Darkraise.Imaging.Editor.Tests;

/// <summary>Spec §4.1: a document has layers whether or not the Layers panel is shown.</summary>
public sealed class LayersWithoutPanelTests
{
    private static async Task<LayerId> PasteFixtureAsync(EditorTestHost h, ImageEditorWorkspace workspace)
    {
        var ct = TestContext.Current.CancellationToken;
        var model = workspace.LayersModelForTest!;
        var before = model.Rows.Select(r => r.Id).ToHashSet();

        h.ClipboardTransport.Paths = [MinimalHostTests.Fixture()];
        await workspace.Commands.InvokeAsync(CommandId.Paste);
        for (int i = 0; i < 200 && model.Rows.Count == before.Count; i++)
            await Task.Delay(25, ct);

        return Assert.Single(model.Rows.Select(r => r.Id), id => !before.Contains(id));
    }

    [EditorFact]
    public async Task WithoutTheLayersPanel_TheTopLayerIsTheTargetOnOpen_AndNoThumbnailIsRendered()
    {
        await using var h = new EditorTestHost(features: EditorFeatures.None);
        var workspace = h.AddWorkspace();
        await h.OpenAsync(MinimalHostTests.Fixture());

        var model = workspace.LayersModelForTest;

        Assert.NotNull(model);
        Assert.False(model.RendersThumbnails);
        Assert.Equal(model.Rows[0].Id, workspace.Tools.Context.GetTargetLayer());
        Assert.Empty(workspace.Panels.LayersHost.Children);
    }

    [EditorFact]
    public async Task WithTheLayersPanel_TheViewModelRendersThumbnails()
    {
        await using var h = new EditorTestHost(features: EditorFeatures.LayersPanel);
        var workspace = h.AddWorkspace();
        await h.OpenAsync(MinimalHostTests.Fixture());

        Assert.True(workspace.LayersModelForTest!.RendersThumbnails);
    }

    [EditorFact]
    public async Task WithoutTheLayersPanel_APastedLayerBecomesTheTarget()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var h = new EditorTestHost(features: EditorFeatures.None);
        var workspace = h.AddWorkspace();
        await h.OpenAsync(MinimalHostTests.Fixture());

        var pasted = await PasteFixtureAsync(h, workspace);
        for (int i = 0; i < 200 && workspace.Tools.Context.GetTargetLayer() != pasted; i++)
            await Task.Delay(25, ct);

        Assert.Equal(pasted, workspace.Tools.Context.GetTargetLayer());
        Assert.Empty(h.Errors);
    }

    [EditorTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AMovePressRetargetsToTheTopmostLayerUnderIt_OnlyWithoutTheLayersPanel(bool layersPanel)
    {
        await using var h = new EditorTestHost(features: layersPanel ? EditorFeatures.LayersPanel : EditorFeatures.None);
        var workspace = h.AddWorkspace();
        var document = await h.OpenAsync(MinimalHostTests.Fixture());
        var bottom = workspace.LayersModelForTest!.Rows[0].Id;
        var pasted = await PasteFixtureAsync(h, workspace);
        workspace.Tools.Context.SelectLayer!(bottom);
        Assert.Equal(bottom, workspace.Tools.Context.GetTargetLayer());

        var at = document.View.DocumentToScreen(new PointD(128, 128));
        int x = (int)Math.Round(at.X);
        int y = (int)Math.Round(at.Y);
        workspace.Canvas.HandleMouseDown(MouseButton.Left, x, y);
        workspace.Canvas.HandleMouseUp(MouseButton.Left, x, y);
        await Assert.IsType<MoveToolController>(workspace.Tools.Active).LastOperation;

        Assert.Equal(layersPanel ? bottom : pasted, workspace.Tools.Context.GetTargetLayer());
        h.Session.ToolSelection.Persist(h.Settings);
        Assert.False(h.Settings.Current.ToolOptions.Move.AutoSelect);
        Assert.Empty(h.Errors);
    }

    [EditorTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TheMoveStripOffersAutoSelect_OnlyWithTheLayersPanel(bool layersPanel)
    {
        await using var h = new EditorTestHost(features: layersPanel ? EditorFeatures.LayersPanel : EditorFeatures.None);
        var workspace = h.AddWorkspace();
        await h.OpenAsync(MinimalHostTests.Fixture());

        var autoSelect = ToolOptionsBarViewDriver
            .ControlsForTest<CheckBox>(workspace.Options)
            .Where(c => c.Text == "Auto-Select");

        Assert.Equal(layersPanel, autoSelect.Any());
    }
}
