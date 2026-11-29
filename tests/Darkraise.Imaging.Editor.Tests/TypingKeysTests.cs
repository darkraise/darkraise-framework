using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Editor.Canvas;
using Darkraise.Imaging.Editor.Input;
using Darkraise.Imaging.Editor.Ports;
using Darkraise.Imaging.Editor.Testing.Fakes;
using Darkraise.Imaging.Editor.Tools;
using Darkraise.Imaging.Primitives;
using Darkraise.Win32UI.Controls;
using Xunit;

namespace Darkraise.Imaging.Editor.Tests;

/// <summary>D136: while text is being typed, Ctrl+A, C, X and V act on that text, Ctrl+S commits and saves, and Ctrl+Z
/// and Ctrl+Y change nothing in the document and say why.</summary>
public sealed class TypingKeysTests
{
    private static LayerRowInfo Row(LayerId id) =>
        new(id, new LayerId(0), 0, "Layer", true, 1f, BlendMode.Normal, LayerLocks.None, false, false, 0, false);

    private static CanvasPointerEvent At(double x, double y) =>
        new(new PointD(x, y), new PointD(x, y), PointerButton.Left, KeyModifiers.None, 1);

    private static (ImageEditorWorkspace Workspace, FakeDocumentSurface Surface, FakeTextEditHandle Handle) Typing(
        EditorTestHost h
    )
    {
        var workspace = h.AddWorkspace();
        var surface = new FakeDocumentSurface { Selection = new FakeSelectionPort() };
        surface.LayerTree.Publish([Row(new LayerId(3))]);
        h.Documents.Add(new EditorDocument(surface, "a.png", post: action => action()));
        workspace.Tools.Select(ToolId.Type);
        workspace.Tools.Active.PointerDown(At(10, 10));
        workspace.Tools.Active.PointerUp(At(10, 10));
        workspace.Tools.Active.HandleChar('a');
        return (workspace, surface, ((FakeDocumentTextPort)surface.Text).LastHandle!);
    }

    private static async Task Press(ImageEditorWorkspace workspace, string chord)
    {
        workspace.TryHandleKey(KeyChord.Parse(chord));
        if (workspace.Shortcuts.LastInvocation is { } running)
            await running;
    }

    [EditorFact]
    public async Task CtrlA_SelectsTheTextBeingTyped_NotThePicture()
    {
        await using var h = new EditorTestHost();
        var (workspace, surface, handle) = Typing(h);

        await Press(workspace, "Ctrl+A");

        Assert.Equal(1, handle.SelectAlls);
        Assert.DoesNotContain("SelectAll", ((FakeSelectionPort)surface.Selection).Globals);
    }

    [EditorFact]
    public async Task CtrlC_CopiesTheSelectedText()
    {
        await using var h = new EditorTestHost();
        var (workspace, _, handle) = Typing(h);
        handle.SelectedText = "a";

        await Press(workspace, "Ctrl+C");

        Assert.Equal("a", h.ClipboardTransport.Text);
    }

    [EditorFact]
    public async Task CtrlX_CopiesAndRemovesTheSelectedText()
    {
        await using var h = new EditorTestHost();
        var (workspace, _, handle) = Typing(h);
        handle.SelectedText = "a";

        await Press(workspace, "Ctrl+X");

        Assert.Equal("a", h.ClipboardTransport.Text);
        Assert.Equal(1, handle.Backspaces);
    }

    [EditorFact]
    public async Task CtrlV_PastesClipboardTextIntoTheText()
    {
        await using var h = new EditorTestHost();
        var (workspace, _, handle) = Typing(h);
        h.ClipboardTransport.Text = "yz";

        await Press(workspace, "Ctrl+V");

        Assert.Equal("ayz", handle.Inserted);
    }

    [EditorTheory]
    [InlineData("Ctrl+Z")]
    [InlineData("Ctrl+Y")]
    public async Task UndoAndRedo_ChangeNothing_AndSayWhileTyping(string chord)
    {
        await using var h = new EditorTestHost();
        var (workspace, surface, handle) = Typing(h);

        await Press(workspace, chord);

        Assert.Empty(surface.HistoryFeed.Calls);
        Assert.Equal(0, handle.Commits);
        Assert.Contains("while typing", workspace.Status.Message);
    }

    [EditorFact]
    public async Task CtrlS_CommitsTheTextThenSaves()
    {
        await using var h = new EditorTestHost();
        var (workspace, _, handle) = Typing(h);
        int commitsAtSave = -1;
        workspace.Commands.Register(
            CommandId.Save,
            () =>
            {
                commitsAtSave = handle.Commits;
                return Task.CompletedTask;
            }
        );

        await Press(workspace, "Ctrl+S");

        Assert.Equal(1, commitsAtSave);
    }
}
