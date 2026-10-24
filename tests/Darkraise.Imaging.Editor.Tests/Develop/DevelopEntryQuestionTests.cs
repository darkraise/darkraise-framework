using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Editor.Canvas;
using Darkraise.Imaging.Editor.Input;
using Darkraise.Imaging.Editor.Ports;
using Darkraise.Imaging.Editor.Testing.Fakes;
using Xunit;

namespace Darkraise.Imaging.Editor.Tests.Develop;

public sealed class DevelopEntryQuestionTests
{
    private static LayerRowInfo Row(uint id) =>
        new(
            new LayerId(id),
            new LayerId(0),
            0,
            $"Layer {id}",
            true,
            1f,
            BlendMode.Normal,
            LayerLocks.None,
            false,
            false,
            0,
            false
        );

    private static (ImageEditorWorkspace Workspace, EditorDocument Document, FakeDocumentSurface Surface) Open(
        EditorTestHost h,
        bool painted,
        params uint[] rows
    )
    {
        var workspace = h.AddWorkspace();
        var surface = new FakeDocumentSurface { BaseLayerChangedSinceDevelop = painted };
        surface.LayerTree.Publish([.. (rows.Length == 0 ? [1u] : rows).Select(Row)]);
        var document = new EditorDocument(surface, "a.png", post: action => action());
        h.Documents.Add(document);
        return (workspace, document, surface);
    }

    [Theory]
    [InlineData(DevelopEntryChoice.Cancel, DocumentViewMode.Layers, 0, 0)]
    [InlineData(DevelopEntryChoice.DevelopOriginal, DocumentViewMode.Develop, 1, 0)]
    [InlineData(DevelopEntryChoice.StartFromCurrent, DocumentViewMode.Develop, 1, 1)]
    public async Task APaintedBaseLayer_AsksBeforeTheSessionOpens(
        DevelopEntryChoice choice,
        DocumentViewMode after,
        int opens,
        int fromCurrent
    )
    {
        await using var h = new EditorTestHost();
        var (workspace, document, surface) = Open(h, painted: true);
        int asked = 0;
        workspace.DevelopSessions.AskBaseLayerChanged = (_, _) =>
        {
            asked++;
            Assert.Equal(0, surface.BeginDevelopCount);
            return Task.FromResult(choice);
        };

        await workspace.Commands.InvokeAsync(CommandId.EnterDevelop);
        await workspace.DevelopSessions.DrainForTest();

        Assert.Equal(1, asked);
        Assert.Equal(after, document.ViewMode);
        Assert.Equal(opens, surface.BeginDevelopCount);
        Assert.Equal(fromCurrent, surface.BeginDevelopFromCurrentCount);
    }

    [Fact]
    public async Task AnUnpaintedBaseLayer_OpensWithoutAsking()
    {
        await using var h = new EditorTestHost();
        var (workspace, _, surface) = Open(h, painted: false);
        int asked = 0;
        workspace.DevelopSessions.AskBaseLayerChanged = (_, _) =>
        {
            asked++;
            return Task.FromResult(DevelopEntryChoice.Cancel);
        };

        await workspace.Commands.InvokeAsync(CommandId.EnterDevelop);
        await workspace.DevelopSessions.DrainForTest();

        Assert.Equal(0, asked);
        Assert.Equal(1, surface.BeginDevelopCount);
    }
}
