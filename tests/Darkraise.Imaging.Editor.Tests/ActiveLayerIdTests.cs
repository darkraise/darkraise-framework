using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Editor.Panels;
using Xunit;

namespace Darkraise.Imaging.Editor.Tests;

public sealed class ActiveLayerIdTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static async Task<List<LayerId>> TwoLayersAsync(ImageEditorWorkspace workspace)
    {
        var model = workspace.LayersModelForTest!;
        Assert.True((await model.AddEmptyLayerAsync(Ct)).Succeeded);
        for (int i = 0; i < 200 && model.Rows.Count < 2; i++)
            await Task.Delay(25, Ct);
        Assert.Equal(2, model.Rows.Count);
        return [.. model.Rows.Select(r => r.Id)];
    }

    [EditorFact]
    public async Task WithNoDocumentThereIsNoActiveLayer()
    {
        await using var h = new EditorTestHost(features: EditorFeatures.LayersPanel);
        var workspace = h.AddWorkspace();

        Assert.Null(workspace.ActiveLayerId);
    }

    [EditorTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ItIsTheSoleSelectedLayer_AndNullForNoneOrSeveral(bool layersPanel)
    {
        await using var h = new EditorTestHost(features: layersPanel ? EditorFeatures.LayersPanel : EditorFeatures.None);
        var workspace = h.AddWorkspace();
        await h.OpenAsync(MinimalHostTests.Fixture());
        var ids = await TwoLayersAsync(workspace);
        var model = workspace.LayersModelForTest!;

        model.Select(ids[0], additive: false);
        Assert.Equal(ids[0], workspace.ActiveLayerId);
        Assert.Equal(workspace.Tools.Context.GetTargetLayer(), workspace.ActiveLayerId);

        model.Select(ids[1], additive: false);
        Assert.Equal(ids[1], workspace.ActiveLayerId);
        Assert.Equal(workspace.Tools.Context.GetTargetLayer(), workspace.ActiveLayerId);

        model.Select(ids[0], additive: true);
        Assert.Null(workspace.ActiveLayerId);
    }

    [EditorFact]
    public async Task ClickingARowInTheLayersPanelMovesIt()
    {
        await using var h = new EditorTestHost(features: EditorFeatures.LayersPanel);
        var workspace = h.AddWorkspace();
        await h.OpenAsync(MinimalHostTests.Fixture());
        await TwoLayersAsync(workspace);
        var tree = workspace.Panels.LayersHost.Children.OfType<LayersTreeView>().Single();

        foreach (var node in tree.Nodes.ToList())
        {
            tree.SelectedNode = node;
            Assert.Equal((LayerId)node.Tag!, workspace.ActiveLayerId);
        }

        Assert.Equal(2, tree.Nodes.Count);
    }
}
