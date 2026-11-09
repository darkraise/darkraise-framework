using Darkraise.Imaging.Adjustments;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Editor;
using Darkraise.Imaging.Editor.Panels;
using Darkraise.Imaging.Editor.Ports;
using Darkraise.Imaging.Editor.Testing.Fakes;
using Xunit;

namespace Darkraise.Imaging.Editor.Tests;

/// <summary>
/// The rule task 9 exists to enforce: exactly one selected row whose <see
/// cref="LayerRowInfo.IsAdjustment"/> is true opens that layer's editor; zero, several, or a
/// non-adjustment row clears it. Exercised directly against <see cref="AdjustmentSelectionBinder"/>
/// with fakes rather than through the whole shipped shell — the binder's own doc comment records why it
/// is called from <c>ShellWindowBuilder.OnLayerSelectionChanged</c> rather than being a second
/// subscriber, but the RULE itself needs neither a real document nor a real window to prove.
/// </summary>
public sealed class AdjustmentSelectionTests
{
    private static LayerRowInfo Row(uint id, AdjustmentKind? adjustment = null, AdjustmentParameters? parameters = null) =>
        new(
            new LayerId(id),
            LayerId.Root,
            0,
            $"layer {id}",
            IsVisible: true,
            1f,
            BlendMode.Normal,
            LayerLocks.None,
            HasMask: false,
            ClipsToBelow: false,
            EffectCount: 0,
            IsGroup: false,
            adjustment,
            parameters
        );

    private static (LayersPanelViewModel Layers, FakeLayerTreeSource Tree) NewLayers() => BuildLayers(new FakeLayerTreeSource());

    private static (LayersPanelViewModel Layers, FakeLayerTreeSource Tree) BuildLayers(FakeLayerTreeSource tree) =>
        (new LayersPanelViewModel(tree, new FakeLayerEditPort(), null), tree);

    private static (PropertiesPanelViewModel Properties, FakeScrubPort Port) NewProperties() =>
        BuildProperties(new FakeScrubPort());

    private static (PropertiesPanelViewModel Properties, FakeScrubPort Port) BuildProperties(FakeScrubPort port) =>
        (new PropertiesPanelViewModel(port, new FakeHistogramPort()), port);

    [Fact]
    public async Task SelectingOneAdjustmentRowOpensItsEditor()
    {
        var (layers, tree) = NewLayers();
        var (properties, _) = NewProperties();
        var parameters = new VibranceParameters(30, -10);
        tree.Publish([Row(1, AdjustmentKind.Vibrance, parameters)]);
        layers.Select(new LayerId(1), additive: false);

        await AdjustmentSelectionBinder.SyncAsync(layers, properties, TestContext.Current.CancellationToken);

        Assert.Equal(new LayerId(1), properties.Layer);
        Assert.Equal(AdjustmentKind.Vibrance, properties.Kind);
        Assert.Same(parameters, properties.Parameters);
    }

    [Fact]
    public async Task SelectingARasterRowClearsTheEditor()
    {
        var (layers, tree) = NewLayers();
        var (properties, _) = NewProperties();
        tree.Publish([Row(1)]); // no Adjustment: an ordinary raster layer
        // Open the editor first so the test can prove Clear() actually undoes it, not merely that
        // it was never opened.
        properties.Select(new LayerId(9), AdjustmentKind.Invert, new InvertParameters());

        layers.Select(new LayerId(1), additive: false);
        await AdjustmentSelectionBinder.SyncAsync(layers, properties, TestContext.Current.CancellationToken);

        Assert.Null(properties.Layer);
        Assert.Null(properties.Kind);
        Assert.Null(properties.Parameters);
    }

    [Fact]
    public async Task SelectingSeveralRowsClearsTheEditor()
    {
        var (layers, tree) = NewLayers();
        var (properties, _) = NewProperties();
        var parameters = new VibranceParameters(30, -10);
        tree.Publish([Row(1, AdjustmentKind.Vibrance, parameters), Row(2, AdjustmentKind.Vibrance, parameters)]);
        layers.Select(new LayerId(1), additive: false);
        layers.Select(new LayerId(2), additive: true);

        await AdjustmentSelectionBinder.SyncAsync(layers, properties, TestContext.Current.CancellationToken);

        Assert.Null(properties.Layer);
        Assert.Null(properties.Kind);
    }

    [Fact]
    public async Task SelectingNothingClearsTheEditor()
    {
        var (layers, tree) = NewLayers();
        var (properties, _) = NewProperties();
        var parameters = new VibranceParameters(30, -10);
        tree.Publish([Row(1, AdjustmentKind.Vibrance, parameters)]);
        layers.Select(new LayerId(1), additive: false);
        await AdjustmentSelectionBinder.SyncAsync(layers, properties, TestContext.Current.CancellationToken);
        Assert.NotNull(properties.Layer); // sanity: the editor really was open first

        layers.Select(new LayerId(1), additive: true); // toggling the only selected id off leaves none selected

        await AdjustmentSelectionBinder.SyncAsync(layers, properties, TestContext.Current.CancellationToken);

        Assert.Null(properties.Layer);
    }

    /// <summary>
    /// A scrub is never left open across a selection change (design spec §4): it holds the document's
    /// one interactive slot, pinned to the layer it started on, and a commit made after the selection
    /// has already moved on would land in that OLD layer's history rather than the one it was actually
    /// editing.
    /// </summary>
    [Fact]
    public async Task ChangingSelectionMidScrubReleasesFirst()
    {
        var (layers, tree) = NewLayers();
        var (properties, port) = NewProperties();
        var ct = TestContext.Current.CancellationToken;
        tree.Publish([
            Row(1, AdjustmentKind.BrightnessContrast, new BrightnessContrastParameters(0, 0)),
            Row(2, AdjustmentKind.BrightnessContrast, new BrightnessContrastParameters(0, 0)),
        ]);
        layers.Select(new LayerId(1), additive: false);
        await AdjustmentSelectionBinder.SyncAsync(layers, properties, ct);

        // Simulate a live drag on layer 1: opens a session and leaves it uncommitted.
        Assert.True(await properties.ScrubAsync(new BrightnessContrastParameters(50, 0), ct));
        Assert.True(port.SessionActive);
        Assert.Equal(new LayerId(1), port.LastLayer);
        Assert.Equal(0, port.CommitCount);

        layers.Select(new LayerId(2), additive: false);
        await AdjustmentSelectionBinder.SyncAsync(layers, properties, ct);

        // Released (committed) against the layer the scrub actually belonged to, before the switch.
        Assert.Equal(1, port.CommitCount);
        Assert.Equal(new LayerId(1), port.LastLayer);
        Assert.False(port.SessionActive);
        // And the new selection now drives the panel.
        Assert.Equal(new LayerId(2), properties.Layer);
    }

    [Fact]
    public async Task AfterUndo_TheEditorShowsTheUndoneValue_AndTheNextEditStartsFromIt()
    {
        var (layers, tree) = NewLayers();
        var (properties, port) = NewProperties();
        var ct = TestContext.Current.CancellationToken;
        var undone = new BrightnessContrastParameters(0, 0);
        tree.Publish([Row(1, AdjustmentKind.BrightnessContrast, new BrightnessContrastParameters(50, 0))]);
        layers.Select(new LayerId(1), additive: false);
        await AdjustmentSelectionBinder.SyncAsync(layers, properties, ct);

        tree.Publish([Row(1, AdjustmentKind.BrightnessContrast, undone)]);
        AdjustmentSelectionBinder.ResyncValues(layers, properties);

        Assert.Equal(undone, properties.Parameters);
        var contrast = properties.Fields.OfType<SliderField>().Single(f => f.Label == "Contrast");
        Assert.True(await properties.ScrubFieldAsync(contrast, 25, ct));
        Assert.Equal(new BrightnessContrastParameters(0, 25), port.LastValue);
    }

    [Fact]
    public async Task ADragInProgress_IsNotOverwrittenByARefresh()
    {
        var (layers, tree) = NewLayers();
        var (properties, _) = NewProperties();
        var ct = TestContext.Current.CancellationToken;
        tree.Publish([Row(1, AdjustmentKind.BrightnessContrast, new BrightnessContrastParameters(0, 0))]);
        layers.Select(new LayerId(1), additive: false);
        await AdjustmentSelectionBinder.SyncAsync(layers, properties, ct);
        var brightness = properties.Fields.OfType<SliderField>().Single(f => f.Label == "Brightness");
        Assert.True(await properties.ScrubFieldAsync(brightness, 40, ct));

        tree.Publish([Row(1, AdjustmentKind.BrightnessContrast, new BrightnessContrastParameters(10, 0))]);
        AdjustmentSelectionBinder.ResyncValues(layers, properties);

        Assert.Equal(new BrightnessContrastParameters(40, 0), properties.Parameters);
    }
}
