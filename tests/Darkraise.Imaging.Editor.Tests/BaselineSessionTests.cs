using Darkraise.Imaging.Editor.Input;
using Darkraise.Imaging.Editor.Tools;
using Darkraise.Win32UI.Controls;
using Xunit;

namespace Darkraise.Imaging.Editor.Tests;

/// <summary>Spec §2: what a session with no features has.</summary>
public sealed class BaselineSessionTests
{
    [Fact]
    public async Task WithNoFeatures_TheRailHasTheFourBaselineTools()
    {
        await using var h = new EditorTestHost(features: EditorFeatures.None);
        var workspace = h.AddWorkspace();

        Assert.Equal(FeatureExpectations.BaselineTools, workspace.Tools.Rail.SelectMany(g => g.Variants));
        Assert.Equal(4, workspace.Rail.Slots.Count);
        Assert.False(workspace.TryHandleKey(KeyChord.Parse("B")));
        Assert.Equal(ToolId.Move, workspace.Tools.Active.Id);

        Assert.True(workspace.TryHandleKey(KeyChord.Parse("C")));
        await workspace.Shortcuts.LastInvocation!;
        Assert.Equal(ToolId.Crop, workspace.Tools.Active.Id);
    }

    private static void BindTheBrushToCtrlShiftB(IEditorSettingsStore settings) =>
        settings.Update(s => s with { Shortcuts = s.Shortcuts.SetItem(nameof(CommandId.ToolBrush), "Ctrl+Shift+B") });

    [Fact]
    public async Task WithNoFeatures_TheShortcutMapHoldsOnlyBaselineCommands()
    {
        await using var h = new EditorTestHost(features: EditorFeatures.None);
        var workspace = h.AddWorkspace();
        var bound = workspace.Shortcuts.Effective.Select(e => e.Binding.Command).ToArray();

        CommandId[] disabled =
        [
            CommandId.ToolBrush,
            CommandId.ToggleGuides,
            CommandId.ToggleGrid,
            CommandId.Preferences,
            CommandId.NewLayer,
            CommandId.FreeTransform,
            CommandId.SelectAll,
        ];
        foreach (var command in disabled)
            Assert.DoesNotContain(command, bound);
        Assert.Contains(CommandId.Undo, bound);
        Assert.Contains(CommandId.ToolMove, bound);
        Assert.All(bound, id => Assert.Contains(id, FeatureExpectations.BaselineCommands));
    }

    [Fact]
    public async Task ASavedOverrideForADisabledCommand_StaysInTheSettings_AndItsChordIsNotHandled()
    {
        await using var h = new EditorTestHost(BindTheBrushToCtrlShiftB, EditorFeatures.None);
        var workspace = h.AddWorkspace();

        Assert.False(workspace.TryHandleKey(KeyChord.Parse("Ctrl+Shift+B")));
        Assert.DoesNotContain(workspace.Shortcuts.Effective, e => e.Binding.Command == CommandId.ToolBrush);

        h.Session.Dispose();

        Assert.Equal("Ctrl+Shift+B", h.Settings.Current.Shortcuts[nameof(CommandId.ToolBrush)]);
    }
}
