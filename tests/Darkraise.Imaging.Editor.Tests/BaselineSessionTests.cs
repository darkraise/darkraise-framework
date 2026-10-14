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
}
