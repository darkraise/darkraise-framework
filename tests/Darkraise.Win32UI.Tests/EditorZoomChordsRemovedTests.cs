namespace Darkraise.Win32UI.Tests;

using System.Linq;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Theming;
using Xunit;

/// <summary>
/// The editor's font-zoom commands never take a chord the application claims: Ctrl+=/Ctrl+-/Ctrl+0
/// are app-wide zoom, so a default binding there would promise a shortcut the editor can never be
/// handed. Only the Visual Studio preset binds them, to Visual Studio's own free chords.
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
    public void OnlyTheVisualStudioPreset_BindsZoom_ToVisualStudiosOwnChords()
    {
        // Current follows VS Code, which has no default editor font zoom: its Ctrl+= zooms the window,
        // and the application owns that chord. Visual Studio's own zoom chords are free.
        static bool IsZoom(CodeEditorBinding b) =>
            b.Command is CodeEditorCommand.ZoomIn or CodeEditorCommand.ZoomOut or CodeEditorCommand.ResetZoom;

        Assert.DoesNotContain(CodeEditorKeymapPresets.Current, IsZoom);

        var vs = CodeEditorKeymapPresets.VisualStudio2022.Where(IsZoom).ToList();
        Assert.Equal(2, vs.Count);
        Assert.Contains(
            vs,
            b =>
                b.Command == CodeEditorCommand.ZoomIn
                && b.Sequence.First == KeyChord.Parse("Ctrl+Shift+.")
                && b.Sequence.Second is null
        );
        Assert.Contains(
            vs,
            b =>
                b.Command == CodeEditorCommand.ZoomOut
                && b.Sequence.First == KeyChord.Parse("Ctrl+Shift+,")
                && b.Sequence.Second is null
        );
    }

    [Fact]
    public void TheVisualStudioZoomChords_ReachTheZoomRequest()
    {
        var editor = new CodeDisplay
        {
            Code = "alpha",
            Width = 600,
            Height = 400,
        };
        editor.ApplyBindings(
            CodeEditorPreset.VisualStudio2022,
            CodeEditorKeymapPresets.VisualStudio2022,
            new System.Collections.Generic.HashSet<CodeEditorCommand>()
        );
        var requests = new System.Collections.Generic.List<CodeZoomRequest>();
        editor.ZoomRequested += requests.Add;

        Assert.True(editor.HandleKey(0xBE, ctrl: true, shift: true)); // Ctrl+Shift+.
        Assert.True(editor.HandleKey(0xBC, ctrl: true, shift: true)); // Ctrl+Shift+,

        Assert.Equal(new[] { CodeZoomRequest.In, CodeZoomRequest.Out }, requests);
    }
}
