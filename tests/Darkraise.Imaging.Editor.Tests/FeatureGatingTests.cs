using Darkraise.Imaging.Editor.Input;
using Darkraise.Imaging.Editor.Tools;
using Darkraise.Win32UI.Controls;
using Xunit;

namespace Darkraise.Imaging.Editor.Tests;

/// <summary>Spec §4: what a disabled flag owns is not built, per flag and at each shared piece's boundary.</summary>
public sealed class FeatureGatingTests
{
    public static TheoryData<EditorFeatures> EveryFlag() => FeatureExpectations.EveryFlag();

    public static TheoryData<CommandId, EditorFeatures, EditorFeatures> SharedPieces() => FeatureExpectations.SharedPieces();

    private static ToolId[] RailTools(ImageEditorWorkspace workspace) => [.. workspace.Tools.Rail.SelectMany(g => g.Variants)];

    [EditorTheory]
    [MemberData(nameof(EveryFlag))]
    public async Task AFlagBuildsItsToolsAndCommands_AndItsAbsenceLeavesThemOut(EditorFeatures flag)
    {
        await using (var on = new EditorTestHost(features: flag))
        {
            var workspace = on.AddWorkspace();
            var rail = RailTools(workspace);
            foreach (var tool in FeatureExpectations.ToolsOf(flag))
                Assert.Contains(tool, rail);
            foreach (var command in FeatureExpectations.RegisteredCommandsOf(flag))
                Assert.True(workspace.Commands.IsRegistered(command), $"{command} is not registered with only {flag}");
        }

        await using var off = new EditorTestHost(features: FeatureExpectations.Without(flag));
        var without = off.AddWorkspace();
        var railWithout = RailTools(without);
        foreach (var tool in FeatureExpectations.ToolsOf(flag))
            Assert.DoesNotContain(tool, railWithout);
        foreach (var command in FeatureExpectations.CommandsOf(flag))
            Assert.False(without.Commands.IsRegistered(command), $"{command} is registered without {flag}");
    }

    [EditorTheory]
    [MemberData(nameof(SharedPieces))]
    public async Task ASharedCommand_IsRegisteredWithTheLeastThatEnablesIt_AndNotWithEverythingElse(
        CommandId command,
        EditorFeatures on,
        EditorFeatures off
    )
    {
        await using (var enabled = new EditorTestHost(features: on))
            Assert.True(enabled.AddWorkspace().Commands.IsRegistered(command), $"{command} is not registered with {on}");

        await using var disabled = new EditorTestHost(features: off);
        Assert.False(disabled.AddWorkspace().Commands.IsRegistered(command), $"{command} is registered with {off}");
    }

    [EditorFact]
    public async Task AHostsOwnCommand_BindsUnlessItsFlagIsOff()
    {
        await using var baseline = new EditorTestHost(features: EditorFeatures.None);
        var plain = baseline.AddWorkspace();
        plain.Commands.Register(CommandId.Preferences, () => Task.CompletedTask);
        plain.Commands.Register(CommandId.Save, () => Task.CompletedTask);

        Assert.False(plain.Commands.IsRegistered(CommandId.Preferences));
        Assert.True(plain.Commands.IsRegistered(CommandId.Save));

        await using var withPreferences = new EditorTestHost(features: EditorFeatures.Preferences);
        var workspace = withPreferences.AddWorkspace();
        workspace.Commands.Register(CommandId.Preferences, () => Task.CompletedTask);

        Assert.True(workspace.Commands.IsRegistered(CommandId.Preferences));
    }

    [EditorFact]
    public async Task WithNoFeatures_TheOptionalPartsAreAbsent_AndTheirAccessorsAreSafe()
    {
        await using var h = new EditorTestHost(features: EditorFeatures.None);
        var workspace = h.AddWorkspace();
        var document = await h.OpenAsync(MinimalHostTests.Fixture());

        var ex = Assert.Throws<InvalidOperationException>(() => workspace.QuickMask);
        Assert.Contains("QuickMask", ex.Message, StringComparison.Ordinal);
        Assert.Null(workspace.Rail.QuickMaskButton);
        Assert.False(workspace.IsChecked(CommandId.ToolQuickMask));
        Assert.False(workspace.IsTransformLive);
        workspace.EndLiveTransform();
        await workspace.ReleaseDocumentAsync(document);
        Assert.Empty(h.Errors);
    }

    [EditorFact]
    public async Task WithQuickMask_TheToggleAndItsRailButtonExist()
    {
        await using var h = new EditorTestHost(features: EditorFeatures.QuickMask);
        var workspace = h.AddWorkspace();

        Assert.NotNull(workspace.QuickMask);
        Assert.NotNull(workspace.Rail.QuickMaskButton);
    }

    public static TheoryData<EditorFeatures> PanelFlags() =>
        [
            EditorFeatures.LayersPanel,
            EditorFeatures.HistoryPanel,
            EditorFeatures.ColorPanel,
            EditorFeatures.AdjustmentLayers,
            EditorFeatures.Slices,
        ];

    private static (Collapsible Group, Panel Host) PanelOf(PanelRegion region, string panelId) =>
        panelId switch
        {
            PanelRegionView.LayersPanelId => (region.LayersGroup, region.LayersHost),
            PanelRegionView.HistoryPanelId => (region.HistoryGroup, region.HistoryHost),
            PanelRegionView.ColorPanelId => (region.ColorGroup, region.ColorHost),
            PanelRegionView.PropertiesPanelId => (region.PropertiesGroup, region.PropertiesHost),
            PanelRegionView.AdjustmentsPanelId => (region.AdjustmentsGroup, region.AdjustmentsHost),
            PanelRegionView.HistogramPanelId => (region.HistogramGroup, region.HistogramHost),
            PanelRegionView.SlicesPanelId => (region.SlicesGroup, region.SlicesHost),
            _ => throw new ArgumentOutOfRangeException(nameof(panelId), panelId, "Not a panel this theory covers."),
        };

    [EditorTheory]
    [MemberData(nameof(PanelFlags))]
    public async Task APanelIsBuiltOnlyWithItsFlag(EditorFeatures flag)
    {
        await using (var on = new EditorTestHost(features: flag))
        {
            var workspace = on.AddWorkspace();
            await on.OpenAsync(MinimalHostTests.Fixture());

            Assert.True(workspace.Panels.Pane.Visible);
            foreach (string panel in FeatureExpectations.PanelsOf(flag))
            {
                var (group, host) = PanelOf(workspace.Panels, panel);
                Assert.Contains(workspace.Panels.Groups.Children, c => ReferenceEquals(c, group));
                Assert.NotEmpty(host.Children);
            }
        }

        await using var off = new EditorTestHost(features: FeatureExpectations.Without(flag));
        var without = off.AddWorkspace();
        await off.OpenAsync(MinimalHostTests.Fixture());

        foreach (string panel in FeatureExpectations.PanelsOf(flag))
        {
            var (group, host) = PanelOf(without.Panels, panel);
            Assert.DoesNotContain(without.Panels.Groups.Children, c => ReferenceEquals(c, group));
            Assert.Empty(host.Children);
        }
    }

    [EditorFact]
    public async Task WithNoPanelFlag_TheColumnIsHidden_AndTheColorHandleIsInert()
    {
        await using var h = new EditorTestHost(features: EditorFeatures.Brush);
        var workspace = h.AddWorkspace();
        await h.OpenAsync(MinimalHostTests.Fixture());

        Assert.False(workspace.Panels.Pane.Visible);
        Assert.Empty(workspace.Panels.Groups.Children);
        Assert.Empty(workspace.Panels.ColorHost.Children);
        workspace.ColorPanelAttachment.Dispose();
        workspace.ColorPanelAttachment.Dispose();
    }
}
