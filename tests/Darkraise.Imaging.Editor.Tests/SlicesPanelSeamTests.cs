using System.Collections.Immutable;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Documents.Commands;
using Darkraise.Imaging.Editor.Canvas;
using Darkraise.Imaging.Editor.Input;
using Darkraise.Imaging.Primitives;
using Xunit;

namespace Darkraise.Imaging.Editor.Tests;

public sealed class SlicesPanelSeamTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private const string EmptyText = "No regions. Add a PNG, or draw one with the Slice tool (K).";

    private static ImmutableArray<Slice> Many(int count, params string[] firstNames) =>
        [
            .. Enumerable
                .Range(0, count)
                .Select(i => new Slice(
                    new SliceId((uint)i + 1),
                    i < firstNames.Length ? firstNames[i] : $"s{i}",
                    new RectI(0, 0, 2, 2)
                )),
        ];

    private static async Task<(EditorTestHost Host, ImageEditorWorkspace Workspace, EditorDocument Document)> OpenAsync(
        EditorFeatures features
    )
    {
        var host = new EditorTestHost(features: features);
        var workspace = host.AddWorkspace();
        var document = await host.OpenAsync(MinimalHostTests.Fixture());
        return (host, workspace, document);
    }

    [EditorFact]
    public async Task WithTheFlagOn_TheSlicesGroupIsShownOpenByDefault_AboveLayers()
    {
        var (host, workspace, _) = await OpenAsync(EditorFeatures.Slices | EditorFeatures.LayersPanel);
        await using var _h = host;

        var groups = workspace.Panels.Groups.Children.ToList();
        int slices = groups.IndexOf(workspace.Panels.SlicesGroup);
        int layers = groups.IndexOf(workspace.Panels.LayersGroup);

        Assert.True(workspace.Panels.SlicesGroup.Visible);
        Assert.True(workspace.Panels.SlicesGroup.IsOpen);
        Assert.True(workspace.IsChecked(CommandId.TogglePanelSlices));
        Assert.InRange(slices, 0, layers - 1);
    }

    [EditorFact]
    public async Task WithTheFlagOff_TheSeamsReadAsAnUnboundPanel()
    {
        var (host, workspace, document) = await OpenAsync(EditorFeatures.None);
        await using var _h = host;
        await document.Surface.Edit.ExecuteAsync(new SetSlicesCommand(Many(3)), Ct);

        Assert.Equal("", workspace.SlicesPanel.CountHeaderText);
        Assert.Empty(workspace.SlicesPanel.RowTexts);
        Assert.Null(workspace.SlicesPanel.EmptyStateText);
        workspace.SlicesPanel.FilterText = "s1";
        Assert.Equal("", workspace.SlicesPanel.FilterText);
    }

    [EditorFact]
    public async Task ADocumentWithNoSlicesShowsTheEmptyStateAndNoRows_AndLosesTheStateWhenOneArrives()
    {
        var (host, workspace, document) = await OpenAsync(EditorFeatures.Slices);
        await using var _h = host;

        Assert.Equal(EmptyText, workspace.SlicesPanel.EmptyStateText);
        Assert.Equal("0 regions", workspace.SlicesPanel.CountHeaderText);
        Assert.Empty(workspace.SlicesPanel.RowTexts);

        await document.Surface.Edit.ExecuteAsync(new AddSliceCommand(Many(1)[0]), Ct);

        Assert.Null(workspace.SlicesPanel.EmptyStateText);
        Assert.Equal(["s0"], workspace.SlicesPanel.RowTexts);
    }

    [EditorTheory]
    [InlineData(1, "1 region")]
    [InlineData(2, "2 regions")]
    [InlineData(999, "999 regions")]
    [InlineData(1024, "1,024 regions")]
    public async Task TheCountHeaderIsSingularOrPlural_WithAThousandsSeparator(int count, string expected)
    {
        var (host, workspace, document) = await OpenAsync(EditorFeatures.Slices);
        await using var _h = host;

        await document.Surface.Edit.ExecuteAsync(new SetSlicesCommand(Many(count)), Ct);

        Assert.Equal(expected, workspace.SlicesPanel.CountHeaderText);
        Assert.Equal(count, workspace.SlicesPanel.RowTexts.Count);
    }

    [EditorFact]
    public async Task TheFilterNarrowsTheRows_AndTheCountHeaderTakesTheFilteredForm()
    {
        var (host, workspace, document) = await OpenAsync(EditorFeatures.Slices);
        await using var _h = host;
        await document.Surface.Edit.ExecuteAsync(new SetSlicesCommand(Many(1024, "hat0", "hat1", "hat2")), Ct);
        var panel = workspace.SlicesPanel;

        panel.FilterText = "hat";

        Assert.Equal("hat", panel.FilterText);
        Assert.Equal(["hat0", "hat1", "hat2"], panel.RowTexts);
        Assert.Equal("3 of 1,024", panel.CountHeaderText);

        panel.FilterText = "HAT1";
        Assert.Equal(["hat1"], panel.RowTexts);
        Assert.Equal("1 of 1,024", panel.CountHeaderText);

        panel.FilterText = "zzz";
        Assert.Empty(panel.RowTexts);
        Assert.Equal("0 of 1,024", panel.CountHeaderText);
        Assert.Null(panel.EmptyStateText);

        panel.FilterText = "   ";
        Assert.Equal(1024, panel.RowTexts.Count);
        Assert.Equal("1,024 regions", panel.CountHeaderText);
    }
}
