using Darkraise.Imaging.Editor.Input;
using Darkraise.Imaging.Testing;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Core;
using Xunit;

namespace Darkraise.Imaging.Editor.Tests;

/// <summary>
/// Editor spec §5.2's minimal host: a session and workspace built from test doubles, with no darkfoto shell
/// code and no realized window, open a picture, paint on it, undo, switch documents and save a .dfp. It is
/// the proof that EditorHost is enough before a second application exists.
/// </summary>
public sealed class MinimalHostTests
{
    internal static string Fixture() =>
        Path.Combine(
            VerificationAssets.Locate().Root,
            "golden",
            "blend-modes",
            "inputs",
            "source.png"
        );

    [Fact]
    public async Task AHostOfTestDoublesOpensPaintsUndoesSwitchesAndSaves()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var h = new EditorTestHost();
        var workspace = h.AddWorkspace();

        var a = await h.OpenAsync(Fixture());
        Assert.Same(a, workspace.ActiveDocument);
        Assert.Same(a, workspace.Canvas.Workspace);
        Assert.True(workspace.Canvas.Visible);

        // Opening selects the top layer, which is what lets B-then-drag paint with nothing clicked.
        Assert.True(workspace.TryHandleKey(KeyChord.Parse("B")));
        await workspace.Shortcuts.LastInvocation!;
        workspace.Canvas.HandleMouseDown(MouseButton.Left, 100, 100);
        workspace.Canvas.HandleMouseMove(150, 120);
        workspace.Canvas.HandleMouseUp(MouseButton.Left, 150, 120);
        var history = a.Surface.History;
        for (int i = 0; i < 200 && !history.CanUndo; i++)
            await Task.Delay(25, ct);
        Assert.True(history.CanUndo, "the drag left no committed step in the history log");

        await h.Session.Commands.InvokeAsync(CommandId.Undo);
        for (int i = 0; i < 200 && history.CanUndo; i++)
            await Task.Delay(25, ct);
        Assert.False(history.CanUndo);
        Assert.True(history.CanRedo);

        var b = await h.OpenAsync(Fixture());
        Assert.Same(b, workspace.Canvas.Workspace);
        h.Documents.SetActive(a);
        Assert.Same(a, workspace.ActiveDocument);
        Assert.Same(a, workspace.Canvas.Workspace);

        string dfp = Path.Combine(h.TempPath, "minimal-host.dfp");
        var outcome = await a.Surface.Save.SaveAsync(dfp, null, ct);
        Assert.False(outcome.WasCancelled);
        Assert.Null(outcome.RefusalReason);
        Assert.True(File.Exists(dfp));
        Assert.Empty(h.Errors);
    }
}
