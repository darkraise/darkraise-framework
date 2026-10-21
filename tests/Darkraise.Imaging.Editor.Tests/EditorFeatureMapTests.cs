using Darkraise.Imaging.Editor.Input;
using Darkraise.Imaging.Editor.Tools;
using Xunit;

namespace Darkraise.Imaging.Editor.Tests;

public sealed class EditorFeatureMapTests
{
    public static TheoryData<EditorFeatures> EveryFlag() => FeatureExpectations.EveryFlag();

    public static TheoryData<CommandId, EditorFeatures, EditorFeatures> SharedPieces() => FeatureExpectations.SharedPieces();

    [Fact]
    public void EveryToolAndEveryCommandHasAnEntry()
    {
        foreach (var tool in Enum.GetValues<ToolId>())
            Assert.True(EditorFeatureMap.IsEnabled(tool, EditorFeatures.All), $"{tool} is off with every feature on");
        foreach (var command in Enum.GetValues<CommandId>())
            Assert.True(EditorFeatureMap.IsEnabled(command, EditorFeatures.All), $"{command} is off with every feature on");
    }

    [Fact]
    public void WithNoFeatures_TheToolsAndCommandsAreTheBaseline()
    {
        var tools = Enum.GetValues<ToolId>().Where(t => EditorFeatureMap.IsEnabled(t, EditorFeatures.None));
        var commands = Enum.GetValues<CommandId>().Where(c => EditorFeatureMap.IsEnabled(c, EditorFeatures.None));

        Assert.Equal(FeatureExpectations.BaselineTools, tools);
        Assert.Equal(FeatureExpectations.BaselineCommands.Order(), commands.Order());
    }

    [Theory]
    [MemberData(nameof(EveryFlag))]
    public void AFlagTurnsOnWhatItOwns_AndItsAbsenceTurnsItOff(EditorFeatures flag)
    {
        var without = FeatureExpectations.Without(flag);

        foreach (var tool in FeatureExpectations.ToolsOf(flag))
        {
            Assert.True(EditorFeatureMap.IsEnabled(tool, flag), $"{tool} is off with only {flag}");
            Assert.False(EditorFeatureMap.IsEnabled(tool, without), $"{tool} is on without {flag}");
        }
        foreach (var command in FeatureExpectations.CommandsOf(flag))
        {
            Assert.True(EditorFeatureMap.IsEnabled(command, flag), $"{command} is off with only {flag}");
            Assert.False(EditorFeatureMap.IsEnabled(command, without), $"{command} is on without {flag}");
        }
        foreach (string panel in FeatureExpectations.PanelsOf(flag))
        {
            Assert.True(EditorFeatureMap.IsPanelEnabled(panel, flag), $"{panel} is off with only {flag}");
            Assert.False(EditorFeatureMap.IsPanelEnabled(panel, without), $"{panel} is on without {flag}");
        }
    }

    [Theory]
    [MemberData(nameof(SharedPieces))]
    public void ASharedCommand_IsOnWithTheLeastThatEnablesIt_AndOffWithEverythingElse(
        CommandId command,
        EditorFeatures on,
        EditorFeatures off
    )
    {
        Assert.True(EditorFeatureMap.IsEnabled(command, on));
        Assert.False(EditorFeatureMap.IsEnabled(command, off));
    }

    [Fact]
    public void TheInpaintRunnerIsNeededForContentAwareFillOrSpotHealing()
    {
        Assert.True(EditorFeatureMap.NeedsInpaint(EditorFeatures.ContentAwareFill));
        Assert.True(EditorFeatureMap.NeedsInpaint(EditorFeatures.SpotHealing));
        Assert.False(
            EditorFeatureMap.NeedsInpaint(
                FeatureExpectations.WithoutAny(EditorFeatures.ContentAwareFill, EditorFeatures.SpotHealing)
            )
        );
    }

    [Fact]
    public void AnUnknownPanelIdIsRefused()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => EditorFeatureMap.IsPanelEnabled("nope", EditorFeatures.All));
    }
}
