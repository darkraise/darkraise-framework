using System.Collections.Immutable;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Editor.Canvas;
using Darkraise.Imaging.Editor.Dialogs;
using Darkraise.Imaging.Editor.Input;
using Darkraise.Imaging.Editor.Ports;
using Darkraise.Imaging.Editor.Testing.Fakes;
using Darkraise.Win32UI.Controls;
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

    [EditorTheory]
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

    [EditorFact]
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

    [EditorFact]
    public async Task WithTwoLayersAboveTheBase_ThePanelSaysTheyAreHidden()
    {
        await using var h = new EditorTestHost();
        var (workspace, _, _) = Open(h, painted: false, 3, 2, 1);

        await workspace.Commands.InvokeAsync(CommandId.EnterDevelop);
        await workspace.DevelopSessions.DrainForTest();

        var notice = Assert.Single(workspace.Panels.DevelopHost.Children.OfType<Label>());
        Assert.Equal("Developing the bottom layer. 2 layers above it are hidden in Develop.", notice.Text);
    }

    [EditorTheory]
    [InlineData(1, null)]
    [InlineData(2, "Developing the bottom layer. 1 layer above it is hidden in Develop.")]
    [InlineData(4, "Developing the bottom layer. 3 layers above it are hidden in Develop.")]
    public void TheNoticeCountsTheLayersAboveTheBase(int layers, string? expected)
    {
        ImmutableArray<LayerRowInfo> rows = [.. Enumerable.Range(1, layers).Select(i => Row((uint)i))];
        Assert.Equal(expected, DevelopSessionCoordinator.HiddenLayersNotice(rows));
    }

    [EditorFact]
    public void TheQuestion_NamesThePictureAndBothOutcomes_WithCancelFirst()
    {
        Assert.Equal(DevelopEntryChoice.Cancel, DevelopEntryDialog.Order[0].Choice);
        string message = DevelopEntryDialog.Message("a.png");
        Assert.Contains("\"a.png\"", message);
        Assert.Contains("keeps the paint", message);
        Assert.EndsWith(".", message);
    }
}
