using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Editor.Canvas;
using Darkraise.Imaging.Editor.Input;
using Darkraise.Imaging.Editor.Ports;
using Darkraise.Imaging.Editor.Testing.Fakes;
using Darkraise.Imaging.Primitives;
using Xunit;

namespace Darkraise.Imaging.Editor.Tests;

/// <summary>D139: Crop and Layer Mask ▸ From Selection refuse in Quick Mask, and entering Develop leaves it first.</summary>
public sealed class QuickMaskRuleTests
{
    private static LayerRowInfo Row() =>
        new(new LayerId(3), new LayerId(0), 0, "Layer", true, 1f, BlendMode.Normal, LayerLocks.None, false, false, 0, false);

    private static (ImageEditorWorkspace Workspace, EditorDocument Document, FakeSelectionPort Selection) Open(EditorTestHost h)
    {
        var workspace = h.AddWorkspace();
        var selection = new FakeSelectionPort
        {
            HasSelection = true,
            SelectionBounds = new RectI(0, 0, 2, 2),
            IsQuickMask = true,
        };
        var surface = new FakeDocumentSurface { Selection = selection };
        surface.LayerTree.Publish([Row()]);
        var document = new EditorDocument(surface, "a.png", post: action => action());
        h.Documents.Add(document);
        return (workspace, document, selection);
    }

    [EditorTheory]
    [InlineData(CommandId.Crop)]
    [InlineData(CommandId.AddLayerMaskFromSelection)]
    public async Task InQuickMask_TheCommandIsRefused_AndSaysWhy(CommandId id)
    {
        await using var h = new EditorTestHost();
        var (workspace, _, selection) = Open(h);

        Assert.False(workspace.Commands.CanExecute(id));
        await workspace.Commands.InvokeAsync(id);
        Assert.Contains("while Quick Mask is on", workspace.Status.Message);

        selection.IsQuickMask = false;
        Assert.True(workspace.Commands.CanExecute(id));
    }

    [EditorFact]
    public async Task EnteringDevelop_TurnsQuickMaskOff_AndKeepsItsSelection()
    {
        await using var h = new EditorTestHost();
        var (workspace, document, selection) = Open(h);

        await workspace.Commands.InvokeAsync(CommandId.EnterDevelop);
        await workspace.DevelopSessions.DrainForTest();

        Assert.False(selection.IsQuickMask);
        Assert.True(selection.HasSelection);
        Assert.Equal(DocumentViewMode.Develop, document.ViewMode);
    }
}
