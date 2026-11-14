using System.Reflection;
using Darkraise.Imaging.Editor.Input;
using Darkraise.Win32UI.Controls;
using Xunit;

namespace Darkraise.Imaging.Editor.Tests;

/// <summary>
/// Editor spec §5.2's key facts: the workspace never hooks a window, and <c>TryHandleKey</c> keeps the
/// three guards the shortcut manager always had — typing, the Develop scope and the modal dialog.
/// </summary>
public sealed class WorkspaceKeyTests
{
    [EditorFact]
    public async Task TheWorkspaceNeverHooksTheWindowsKeys()
    {
        await using var h = new EditorTestHost();
        var workspace = h.AddWorkspace();
        // In the window, so a hook made through any parent of the parts would show; EditorLayerTests' IL
        // scan is the static half of the same guard.
        h.Window.Add(workspace.CreateView());

        // Read through the event's backing field: a Window offers no public way to ask what listens.
        var field =
            typeof(Window).GetField("PreviewKeyDown", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public)
            ?? throw new InvalidOperationException("Window has no field-like PreviewKeyDown.");
        Assert.Null(field.GetValue(h.Window));
    }

    [EditorFact]
    public async Task ABareLetterTypedIntoATextBoxIsNotAToolChord()
    {
        await using var h = new EditorTestHost();
        var workspace = h.AddWorkspace();
        await h.OpenAsync(MinimalHostTests.Fixture());

        h.Focused = new TextBox();
        Assert.True(workspace.IsTextInputActive);
        Assert.False(workspace.TryHandleKey(KeyChord.Parse("B")));

        h.Focused = null;
        Assert.False(workspace.IsTextInputActive);
        Assert.True(workspace.TryHandleKey(KeyChord.Parse("B")));
    }

    [EditorFact]
    public async Task ARefusedChordOverAModalDialogSaysNothing()
    {
        await using var h = new EditorTestHost();
        var workspace = h.AddWorkspace();

        h.ModalOpen = true;
        Assert.False(workspace.TryHandleKey(KeyChord.Parse("Ctrl+Z")));
        Assert.Equal("", workspace.Status.Message);

        h.ModalOpen = false;
        Assert.False(workspace.TryHandleKey(KeyChord.Parse("Ctrl+Z")));
        Assert.Equal(Unavailable.Message(CommandId.Undo, "with no picture open"), workspace.Status.Message);
    }

    [EditorFact]
    public async Task ToolChordsGoQuietInDevelop()
    {
        await using var h = new EditorTestHost();
        var workspace = h.AddWorkspace();
        var a = await h.OpenAsync(MinimalHostTests.Fixture());
        Assert.True(workspace.TryHandleKey(KeyChord.Parse("B")));

        await workspace.Commands.InvokeAsync(CommandId.EnterDevelop);
        await workspace.DevelopSessions.DrainForTest();

        Assert.True(workspace.DevelopSessions.IsDeveloping(a));
        Assert.False(workspace.TryHandleKey(KeyChord.Parse("B")));
    }
}
