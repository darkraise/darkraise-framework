using System.Collections.Immutable;
using Darkraise.Imaging;
using Darkraise.Imaging.Adjustments;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Editor.Canvas;
using Darkraise.Imaging.Editor.Ports;
using Darkraise.Imaging.Editor.Testing.Fakes;
using Darkraise.Imaging.Primitives;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Controls.LayoutPrimitives;
using Xunit;

namespace Darkraise.Imaging.Editor.Tests;

/// <summary>Spec §5.3: what a collapsed panel's header says.</summary>
public sealed class PanelSummariesTests
{
    private static LayerRowInfo Row(
        uint id,
        string name,
        bool isGroup = false,
        AdjustmentKind? adjustment = null,
        bool isRaster = true
    ) =>
        new(
            new LayerId(id),
            LayerId.Root,
            0,
            name,
            IsVisible: true,
            1f,
            BlendMode.Normal,
            LayerLocks.None,
            HasMask: false,
            ClipsToBelow: false,
            EffectCount: 0,
            IsGroup: isGroup,
            adjustment,
            IsRaster: isRaster
        );

    private static HistoryEntryInfo Entry(ulong id, string name) =>
        new(new HistoryEntryId(id), name, HistoryEntryKind.Raster, DateTime.UnixEpoch, 0, false);

    [EditorFact]
    public void Layers_CountsTheRows_AndNamesTheActiveOne()
    {
        ImmutableArray<LayerRowInfo> two = [Row(1, "Sky"), Row(2, "Background")];

        Assert.Equal("2 layers · Sky", PanelSummaries.Layers(two, new LayerId(1)));
        Assert.Equal("2 layers", PanelSummaries.Layers(two, null));
        Assert.Equal("2 layers", PanelSummaries.Layers(two, new LayerId(9)));
        Assert.Equal("1 layer · Background", PanelSummaries.Layers([Row(2, "Background")], new LayerId(2)));
        Assert.Equal("No layers", PanelSummaries.Layers([], null));
    }

    [EditorFact]
    public void History_NamesTheCurrentStep_OrTheOpenRowAtTheStart()
    {
        var log = new HistorySnapshot([Entry(1, "Brush"), Entry(2, "Move")], 0, 0, 0);

        Assert.Equal("Brush", PanelSummaries.History(log));
        Assert.Equal("Open", PanelSummaries.History(log with { CurrentIndex = -1 }));
        Assert.Equal("", PanelSummaries.History(null));
    }

    [EditorFact]
    public void Color_IsLowercaseHexWithoutAlpha()
    {
        Assert.Equal("#ab01ff", PanelSummaries.Color(new ColorRgba(0xAB, 0x01, 0xFF, 0x40)));
    }

    [EditorFact]
    public void Properties_NamesTheActiveLayerAndItsKind()
    {
        ImmutableArray<LayerRowInfo> rows =
        [
            Row(1, "Tone", adjustment: AdjustmentKind.Curves),
            Row(2, "Group 1", isGroup: true),
            Row(3, "Sky"),
            Row(4, "Title", isRaster: false),
        ];

        Assert.Equal("Tone · Curves", PanelSummaries.Properties(rows, new LayerId(1)));
        Assert.Equal("Group 1 · group", PanelSummaries.Properties(rows, new LayerId(2)));
        Assert.Equal("Sky · pixel layer", PanelSummaries.Properties(rows, new LayerId(3)));
        Assert.Equal("Title · layer", PanelSummaries.Properties(rows, new LayerId(4)));
        Assert.Equal("", PanelSummaries.Properties(rows, null));
    }

    [EditorFact]
    public async Task EachGroupSaysWhatItHolds_AndFollowsTheChanges()
    {
        await using var h = new EditorTestHost();
        var workspace = h.AddWorkspace();
        var document = await h.OpenAsync(MinimalHostTests.Fixture());
        var panels = workspace.Panels;
        var rows = document.Surface.Layers.Rows;
        var active = workspace.LayersModelForTest!.SelectedIds[0];

        Assert.Equal(PanelSummaries.Layers(rows, active), panels.LayersGroup.HeaderSummary);
        Assert.Equal(PanelSummaries.Properties(rows, active), panels.PropertiesGroup.HeaderSummary);
        Assert.Equal(PanelSummaries.Adjustments, panels.AdjustmentsGroup.HeaderSummary);
        Assert.Null(panels.ColorGroup.HeaderSummary);
        var summary = Assert.IsType<Inline>(panels.ColorGroup.HeaderSummaryContent);
        var swatch = Assert.IsType<Panel>(summary.Children[0]);
        var hex = Assert.IsType<Label>(summary.Children[1]);
        Assert.Equal("#000000", hex.Text);

        workspace.Session.ToolColors.Foreground = new ColorRgba(255, 0, 0, 255);

        Assert.Equal("#ff0000", hex.Text);
        Assert.Equal(new Darkraise.Win32UI.Graphics.Color(255, 0, 0), swatch.BackgroundColor);
        Assert.False(summary.IsHitTestVisible);
        Assert.False(swatch.IsHitTestVisible);
        Assert.False(hex.IsHitTestVisible);

        // The shared group speaks for the tab it shows.
        panels.LayersTabs!.Select(PanelRegionView.HistoryPanelId);

        Assert.Equal(PanelSummaries.History(document.Surface.History.Snapshot), panels.LayersGroup.HeaderSummary);
    }

    [EditorFact]
    public async Task TheLayersSummaryFollowsTheLayerTree_WithoutASelectionChange()
    {
        await using var h = new EditorTestHost();
        var workspace = h.AddWorkspace();
        var surface = new FakeDocumentSurface();
        await using var document = new EditorDocument(surface, "photo.png", post: a => a());
        h.Documents.Add(document);

        surface.LayerTree.Publish([Row(1, "Sky"), Row(2, "Background")]);

        Assert.Empty(workspace.LayersModelForTest!.SelectedIds);
        Assert.Equal("2 layers", workspace.Panels.LayersGroup.HeaderSummary);
    }

    [EditorFact]
    public async Task TheHistorySummaryFollowsTheLog()
    {
        await using var h = new EditorTestHost();
        var workspace = h.AddWorkspace();
        var surface = new FakeDocumentSurface();
        await using var document = new EditorDocument(surface, "photo.png", post: a => a());
        h.Documents.Add(document);
        workspace.Panels.LayersTabs!.Select(PanelRegionView.HistoryPanelId);
        Assert.Equal("Open", workspace.Panels.LayersGroup.HeaderSummary);

        surface.HistoryFeed.Publish(FakeHistoryFeed.SnapshotOf(1, "Brush", "Move"));

        Assert.Equal("Move", workspace.Panels.LayersGroup.HeaderSummary);
    }

    [EditorFact]
    public async Task TheLayersAndPropertiesSummariesFollowTheSelection()
    {
        await using var h = new EditorTestHost();
        var workspace = h.AddWorkspace();
        var surface = new FakeDocumentSurface();
        await using var document = new EditorDocument(surface, "photo.png", post: a => a());
        h.Documents.Add(document);
        surface.LayerTree.Publish([Row(1, "Sky"), Row(2, "Background")]);

        workspace.LayersModelForTest!.Select(new LayerId(2), additive: false);

        Assert.Equal("2 layers · Background", workspace.Panels.LayersGroup.HeaderSummary);
        Assert.Equal("Background · pixel layer", workspace.Panels.PropertiesGroup.HeaderSummary);
    }

    [EditorFact]
    public async Task TheColorSwatch_IsOutlined_SoABlackForegroundShowsOnADarkHeader()
    {
        await using var h = new EditorTestHost();
        var workspace = h.AddWorkspace();

        var summary = Assert.IsType<Inline>(workspace.Panels.ColorGroup.HeaderSummaryContent);
        var swatch = Assert.IsType<Panel>(summary.Children[0]);

        Assert.True(swatch.ShowBorder);
        Assert.Equal((EditorMetrics.ChipSize, EditorMetrics.ChipSize), (swatch.Width, swatch.Height));
    }
}
