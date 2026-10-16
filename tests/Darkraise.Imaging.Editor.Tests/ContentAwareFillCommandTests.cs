using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Editor.Canvas;
using Darkraise.Imaging.Editor.Input;
using Darkraise.Imaging.Editor.Ports;
using Darkraise.Imaging.Editor.Testing.Fakes;
using Xunit;

namespace Darkraise.Imaging.Editor.Tests;

/// <summary>
/// The context bar's Content-Aware Fill (spec §7.6): the Fill dialog's content-aware choice as a command of its own,
/// so the bar, the command search and a host's menu can bind it.
/// </summary>
public sealed class ContentAwareFillCommandTests
{
    private static readonly LayerId Layer = new(3);

    private static LayerRowInfo Row(LayerId id) =>
        new(id, new LayerId(0), 0, "Layer", true, 1f, BlendMode.Normal, LayerLocks.None, false, false, 0, false);

    private static (ImageEditorWorkspace Workspace, FakeSelectionPort Selection, FakeInpaintPort Inpaint) Open(EditorTestHost h)
    {
        var workspace = h.AddWorkspace();
        var selection = new FakeSelectionPort();
        var inpaint = new FakeInpaintPort();
        var surface = new FakeDocumentSurface { Selection = selection, Inpaint = inpaint };
        surface.LayerTree.Publish([Row(Layer)]);
        h.Documents.Add(new EditorDocument(surface, "a.png", post: action => action()));
        return (workspace, selection, inpaint);
    }

    [Fact]
    public async Task ItGreysWithoutASelection_BecauseTheSelectionIsTheHole()
    {
        await using var h = new EditorTestHost();
        var (workspace, selection, _) = Open(h);

        Assert.True(workspace.Commands.IsRegistered(CommandId.ContentAwareFill));
        Assert.False(workspace.Commands.CanExecute(CommandId.ContentAwareFill));

        selection.HasSelection = true;
        Assert.True(workspace.Commands.CanExecute(CommandId.ContentAwareFill));
    }

    [Fact]
    public async Task ItFillsTheSelectedLayer_WithoutOpeningTheDialog()
    {
        await using var h = new EditorTestHost();
        var (workspace, selection, inpaint) = Open(h);
        selection.HasSelection = true;

        await workspace.Commands.InvokeAsync(CommandId.ContentAwareFill);

        var request = Assert.Single(inpaint.Requests);
        Assert.Equal(Layer, request.Target);
        Assert.False(request.SampleAllLayers);
        Assert.Equal(1f, request.Opacity);
        Assert.Empty(h.Errors);
    }

    [Fact]
    public async Task WithoutTheFeature_TheIdIsNotRegistered()
    {
        await using var h = new EditorTestHost(features: FeatureExpectations.Without(EditorFeatures.ContentAwareFill));
        var workspace = h.AddWorkspace();

        Assert.False(workspace.Commands.IsRegistered(CommandId.ContentAwareFill));
        Assert.True(workspace.Commands.IsRegistered(CommandId.Fill));
    }
}
