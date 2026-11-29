using Darkraise.Imaging.Editor.Input;
using Darkraise.Imaging.Editor.Testing;
using Darkraise.Imaging.Editor.Tools;
using Darkraise.Win32UI.Controls;
using Xunit;

namespace Darkraise.Imaging.Editor.Tests;

/// <summary>Spec §3.4: a session without the Develop flag builds no Develop anywhere in its workspaces.</summary>
public sealed class HiddenDevelopTests
{
    private static readonly CommandId[] DevelopCommands =
    [
        CommandId.EnterDevelop,
        CommandId.ExitDevelop,
        CommandId.CommitDevelop,
        CommandId.ResetDevelop,
        CommandId.ToggleDevelopCompare,
        CommandId.ToggleDevelopCrop,
        CommandId.ToggleClippingOverlay,
    ];

    private static EditorFeatures Features(bool showDevelop) =>
        showDevelop ? EditorFeatures.All : EditorFeatures.All & ~EditorFeatures.Develop;

    [EditorFact]
    public async Task WithDevelopHidden_TheWorkspaceBuildsNoDevelop()
    {
        await using var h = new EditorTestHost(features: Features(showDevelop: false));
        var workspace = h.AddWorkspace();

        Assert.False(workspace.Features.HasFlag(EditorFeatures.Develop));
        foreach (var id in DevelopCommands)
            Assert.False(workspace.Commands.IsRegistered(id), $"{id} is registered");
        Assert.Throws<InvalidOperationException>(() => workspace.DevelopSessions);
        Assert.Throws<InvalidOperationException>(() => workspace.DevelopCommands);
        Assert.DoesNotContain(workspace.Panels.Groups.Children, c => ReferenceEquals(c, workspace.Panels.DevelopGroup));
    }

    [EditorFact]
    public async Task WithDevelopShown_TheWorkspaceRegistersEveryDevelopCommand()
    {
        await using var h = new EditorTestHost();
        var workspace = h.AddWorkspace();

        Assert.Equal(EditorFeatures.All, workspace.Features);
        foreach (var id in DevelopCommands)
            Assert.True(workspace.Commands.IsRegistered(id), $"{id} is not registered");
        Assert.Contains(workspace.Panels.Groups.Children, c => ReferenceEquals(c, workspace.Panels.DevelopGroup));
    }

    // The smallest TIFF the probe calls camera raw under a raw extension: II*\0, IFD0 at 8, one entry,
    // Make (0x010F, ASCII, 4 bytes inline "Sony"), no next IFD.
    private static readonly byte[] CameraRawHeader =
    [
        0x49,
        0x49,
        0x2A,
        0x00,
        0x08,
        0x00,
        0x00,
        0x00,
        0x01,
        0x00,
        0x0F,
        0x01,
        0x02,
        0x00,
        0x04,
        0x00,
        0x00,
        0x00,
        0x53,
        0x6F,
        0x6E,
        0x79,
        0x00,
        0x00,
        0x00,
        0x00,
    ];

    [EditorTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task PastingACameraRawFile_SaysDevelopIsNotShown_OnlyWhenItIsHidden(bool showDevelop)
    {
        await using var h = new EditorTestHost(features: Features(showDevelop));
        var workspace = h.AddWorkspace();
        await h.OpenAsync(MinimalHostTests.Fixture());
        string raw = Path.Combine(h.TempPath, "camera.arw");
        await File.WriteAllBytesAsync(raw, CameraRawHeader, TestContext.Current.CancellationToken);
        h.ClipboardTransport.Paths = [raw];

        Assert.True(workspace.Commands.CanExecute(CommandId.Paste));
        await workspace.Commands.InvokeAsync(CommandId.Paste);

        if (showDevelop)
            Assert.Contains("camera-raw", workspace.Status.Message, StringComparison.Ordinal);
        else
            Assert.Equal(ImageEditorWorkspace.DevelopHiddenRawMessage, workspace.Status.Message);
    }

    [EditorTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TheOptionsBarCarriesTheLayersDevelopSwitch_OnlyWhenDevelopIsShown(bool showDevelop)
    {
        await using var h = new EditorTestHost(features: Features(showDevelop));
        var workspace = h.AddWorkspace();
        await h.OpenAsync(MinimalHostTests.Fixture());

        var commits = ToolOptionsBarViewDriver
            .ControlsForTest<Button>(workspace.Options)
            .Where(b => b.Text == ToolOptionsBarViewDriver.DevelopCommitText);

        Assert.Equal(showDevelop, commits.Any());
    }

    [EditorFact]
    public async Task WithDevelopHidden_UndoAndToolChordsStillWork()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var h = new EditorTestHost(features: Features(showDevelop: false));
        var workspace = h.AddWorkspace();
        var document = await h.OpenAsync(MinimalHostTests.Fixture());

        Assert.True(workspace.TryHandleKey(KeyChord.Parse("B")));
        await workspace.Shortcuts.LastInvocation!;
        Assert.Equal(ToolId.Brush, workspace.Tools.Active.Id);

        await workspace.Commands.InvokeAsync(CommandId.NewLayer);
        for (int i = 0; i < 200 && !document.Surface.History.CanUndo; i++)
            await Task.Delay(25, ct);
        Assert.True(workspace.Commands.CanExecute(CommandId.Undo));

        await workspace.Commands.InvokeAsync(CommandId.Undo);
        for (int i = 0; i < 200 && document.Surface.History.CanUndo; i++)
            await Task.Delay(25, ct);
        Assert.False(document.Surface.History.CanUndo);
        Assert.Empty(h.Errors);
    }
}
