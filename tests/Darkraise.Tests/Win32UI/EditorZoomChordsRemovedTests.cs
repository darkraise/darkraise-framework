namespace Darkraise.Tests.Win32UI;

using System.Linq;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Theming;
using Xunit;

/// <summary>
/// The editor's font-zoom commands keep their identity but lose their DEFAULT chords: the
/// application claims Ctrl+=/Ctrl+-/Ctrl+0 for app-wide zoom, so a default binding here would
/// promise a shortcut the editor can never be handed.
/// </summary>
[Collection("ThemeManager")]
public class EditorZoomChordsRemovedTests
{
    public EditorZoomChordsRemovedTests() => ThemeManager.Initialize();

    private static readonly string[] AppClaimedChords = ["Ctrl+=", "Ctrl+NumpadAdd", "Ctrl+-", "Ctrl+NumpadSubtract", "Ctrl+0"];

    [Fact]
    public void NoPreset_BindsAChordTheApplicationClaims()
    {
        foreach (var preset in System.Enum.GetValues<CodeEditorPreset>())
        {
            var bindings = CodeEditorKeymapPresets.For(preset);
            foreach (string text in AppClaimedChords)
            {
                Assert.True(KeyChord.TryParse(text, out var chord), $"unparsable chord {text}");
                Assert.DoesNotContain(bindings, b => b.Sequence.First == chord);
            }
        }
    }

    [Fact]
    public void TheBuiltInChordRules_NoLongerMapZoom()
    {
        // These are the rules that actually fire at runtime, independently of any preset: a preset
        // with no zoom binding would still zoom without this.
        Assert.DoesNotContain(
            CodeDisplay.LegacyBindingsForTest,
            b => b.Command is CodeEditorCommand.ZoomIn or CodeEditorCommand.ZoomOut or CodeEditorCommand.ResetZoom
        );
    }

    [Fact]
    public void NoPreset_BindsTheZoomCommands()
    {
        // Unbound, not removed: the commands and their handlers stay (CodeDisplayCommandDispatchTests
        // still dispatches all three), so a user can bind them to a chord of their own.
        foreach (var preset in System.Enum.GetValues<CodeEditorPreset>())
        {
            var bindings = CodeEditorKeymapPresets.For(preset);
            Assert.DoesNotContain(
                bindings,
                b => b.Command is CodeEditorCommand.ZoomIn or CodeEditorCommand.ZoomOut or CodeEditorCommand.ResetZoom
            );
        }
    }
}
