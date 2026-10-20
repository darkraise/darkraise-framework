using System.Reflection;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Editor.Canvas;
using Darkraise.Imaging.Editor.Controls;
using Darkraise.Imaging.Editor.Input;
using Darkraise.Imaging.Editor.Ports;
using Darkraise.Imaging.Editor.Testing.Fakes;
using Darkraise.Imaging.Editor.Tests.Dialogs;
using Darkraise.Win32UI.Controls;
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

    private static void RaiseClick(Control control)
    {
        var field = typeof(Control).GetField(nameof(Control.Click), BindingFlags.NonPublic | BindingFlags.Instance);
        ((Action?)field!.GetValue(control))?.Invoke();
    }

    [Fact]
    public async Task ItReusesTheSampleAllLayersTheFillDialogLastUsed()
    {
        await using var h = new EditorTestHost();
        var (workspace, selection, inpaint) = Open(h);
        selection.HasSelection = true;

        var fill = workspace.Commands.InvokeAsync(CommandId.Fill);
        var dialog = Assert.IsAssignableFrom<ModalDialog>(h.Window.Children[^1]);
        var controls = DialogFixtures.Descendants(dialog.Content!).ToList();
        controls.OfType<ComboBox>().Single(c => c.Name == "source").SelectedIndex = 3;
        controls.OfType<CheckBox>().Single(c => c.Name == "sampleAll").IsChecked = true;
        RaiseClick(DialogFixtures.Descendants(dialog.Footer!).OfType<Button>().Single(b => b.Text == "OK"));
        await fill;

        for (int i = 0; i < 1000 && !workspace.Commands.CanExecute(CommandId.ContentAwareFill); i++)
            await Task.Yield();
        Assert.True(workspace.Commands.CanExecute(CommandId.ContentAwareFill));
        inpaint.Requests.Clear();

        await workspace.Commands.InvokeAsync(CommandId.ContentAwareFill);

        Assert.True(Assert.Single(inpaint.Requests).SampleAllLayers);
    }

    [Fact]
    public async Task ItGreysInDevelop()
    {
        await using var h = new EditorTestHost();
        var (workspace, selection, _) = Open(h);
        selection.HasSelection = true;
        Assert.True(workspace.Commands.CanExecute(CommandId.ContentAwareFill));

        await workspace.Commands.InvokeAsync(CommandId.EnterDevelop);
        await workspace.DevelopSessions.DrainForTest();
        Assert.True(workspace.DevelopSessions.IsDeveloping(h.Documents.Active!));

        Assert.False(workspace.Commands.CanExecute(CommandId.ContentAwareFill));
    }

    [Fact]
    public async Task ItGreysWithSeveralLayersOrNoLayerSelected()
    {
        await using var h = new EditorTestHost();
        var workspace = h.AddWorkspace();
        var other = new LayerId(4);
        var surface = new FakeDocumentSurface
        {
            Selection = new FakeSelectionPort { HasSelection = true },
            Inpaint = new FakeInpaintPort(),
        };
        surface.LayerTree.Publish([Row(Layer), Row(other)]);
        h.Documents.Add(new EditorDocument(surface, "a.png", post: action => action()));
        var layers = workspace.LayersModelForTest!;
        layers.Select(Layer, additive: false);
        Assert.True(workspace.Commands.CanExecute(CommandId.ContentAwareFill));

        layers.Select(other, additive: true);
        Assert.Equal(2, layers.SelectedIds.Count);
        Assert.False(workspace.Commands.CanExecute(CommandId.ContentAwareFill));

        layers.Select(other, additive: true);
        layers.Select(Layer, additive: true);
        Assert.Empty(layers.SelectedIds);
        Assert.False(workspace.Commands.CanExecute(CommandId.ContentAwareFill));
    }

    [Fact]
    public async Task ItGreysWhileAFreeTransformIsLive()
    {
        await using var h = new EditorTestHost();
        var (workspace, selection, _) = Open(h);
        selection.HasSelection = true;
        Assert.True(workspace.Commands.CanExecute(CommandId.ContentAwareFill));

        await workspace.Commands.InvokeAsync(CommandId.FreeTransform);
        Assert.NotNull(workspace.Canvas.ActiveGesture);

        Assert.False(workspace.Commands.CanExecute(CommandId.ContentAwareFill));
    }

    [Fact]
    public async Task ItGreysWhileAFillRunsOnTheDocument()
    {
        await using var h = new EditorTestHost();
        var (workspace, selection, inpaint) = Open(h);
        selection.HasSelection = true;
        var fill = new TaskCompletionSource<CommandResult>();
        inpaint.Behaviour = (_, _) => fill.Task;

        await workspace.Commands.InvokeAsync(CommandId.ContentAwareFill);
        for (int i = 0; i < 1000 && inpaint.Requests.Count == 0; i++)
            await Task.Yield();
        Assert.Single(inpaint.Requests);

        Assert.False(workspace.Commands.CanExecute(CommandId.ContentAwareFill));

        fill.SetResult(CommandResult.Ok());
        for (int i = 0; i < 1000 && !workspace.Commands.CanExecute(CommandId.ContentAwareFill); i++)
            await Task.Yield();
        Assert.True(workspace.Commands.CanExecute(CommandId.ContentAwareFill));
    }

    [Fact]
    public async Task ItGreysInQuickMask()
    {
        await using var h = new EditorTestHost();
        var (workspace, selection, _) = Open(h);
        selection.HasSelection = true;
        Assert.True(workspace.Commands.CanExecute(CommandId.ContentAwareFill));

        selection.IsQuickMask = true;

        Assert.False(workspace.Commands.CanExecute(CommandId.ContentAwareFill));
    }
}
