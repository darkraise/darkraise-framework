using Darkraise.Imaging.Editor.Panels;
using Darkraise.Imaging.Editor.Ports;
using Darkraise.Imaging;
using Darkraise.Imaging.Adjustments;
using Darkraise.Imaging.Color;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Documents.Commands;
using Darkraise.Imaging.Primitives;
using Xunit;

namespace Darkraise.Imaging.Editor.Tests.Panels;

public sealed class AdjustmentScrubIntegrationTests
{
    [Fact]
    public async Task ThreeUpdatesAndARelease_AddExactlyOneHistoryEntry()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var engine = EngineRuntime.Create(
            new EngineOptions { WorkerThreads = 2, Gpu = GpuMode.Off }
        );
        var document = await engine.Documents.CreateAsync(
            new SizeI(64, 64),
            72,
            ColorDepth.Bpc8,
            ColorProfileId.SRgb,
            BackgroundFill.White,
            ct
        );
        var layer = new LayerId(50);
        var adjustment = new AdjustmentLayer(
            new LayerCommon(
                layer,
                "levels",
                true,
                1f,
                1f,
                BlendMode.Normal,
                LayerLocks.None,
                false,
                null,
                LayerEffectStack.Empty,
                0
            ),
            AdjustmentKind.Levels,
            Levels(1.0)
        );
        await document.ExecuteAsync(
            new AddLayerCommand(adjustment, LayerInsertion.AboveTop),
            null,
            ct
        );
        int before = document.History.Snapshot.Entries.Length;

        var binder = new AdjustmentScrubBinder(new DocumentScrubPort(document));
        await binder.EditAsync(layer, Levels(1.2), ct);
        await binder.EditAsync(layer, Levels(1.5), ct);
        await binder.EditAsync(layer, Levels(1.8), ct);
        await binder.ReleaseAsync(ct);

        Assert.Equal(before + 1, document.History.Snapshot.Entries.Length);
        var applied = (AdjustmentLayer)document.CurrentRevision.FindLayer(layer)!;
        Assert.Equal(1.8, ((LevelsParameters)applied.Parameters).Composite.Gamma);
    }

    [Fact]
    public async Task ASecondScrubAfterARelease_ReusesTheDocumentsSingleSlot()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var engine = EngineRuntime.Create(
            new EngineOptions { WorkerThreads = 2, Gpu = GpuMode.Off }
        );
        var (document, layer) = await DocumentWithLevels(engine, ct);
        var binder = new AdjustmentScrubBinder(new DocumentScrubPort(document));

        await binder.EditAsync(layer, Levels(1.2), ct);
        await binder.CancelAsync();

        // The engine's CAS refuses a second BeginInteractive unless the first released its pin, so
        // this only succeeds if Cancel actually closed the gesture.
        await binder.EditAsync(layer, Levels(1.5), ct);
        await binder.ReleaseAsync(ct);

        var applied = (AdjustmentLayer)document.CurrentRevision.FindLayer(layer)!;
        Assert.Equal(1.5, ((LevelsParameters)applied.Parameters).Composite.Gamma);
    }

    [Fact]
    public async Task ACancelledScrub_RestoresTheBaselineAndRecordsNothing()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var engine = EngineRuntime.Create(
            new EngineOptions { WorkerThreads = 2, Gpu = GpuMode.Off }
        );
        var (document, layer) = await DocumentWithLevels(engine, ct);
        int before = document.History.Snapshot.Entries.Length;

        var binder = new AdjustmentScrubBinder(new DocumentScrubPort(document));
        await binder.EditAsync(layer, Levels(2.5), ct);
        await binder.CancelAsync();

        Assert.Equal(before, document.History.Snapshot.Entries.Length);
        var applied = (AdjustmentLayer)document.CurrentRevision.FindLayer(layer)!;
        Assert.Equal(1.0, ((LevelsParameters)applied.Parameters).Composite.Gamma);
    }

    private static async Task<(Document Document, LayerId Layer)> DocumentWithLevels(
        EngineRuntime engine,
        CancellationToken ct
    )
    {
        var document = await engine.Documents.CreateAsync(
            new SizeI(64, 64),
            72,
            ColorDepth.Bpc8,
            ColorProfileId.SRgb,
            BackgroundFill.White,
            ct
        );
        var layer = new LayerId(50);
        var adjustment = new AdjustmentLayer(
            new LayerCommon(
                layer,
                "levels",
                true,
                1f,
                1f,
                BlendMode.Normal,
                LayerLocks.None,
                false,
                null,
                LayerEffectStack.Empty,
                0
            ),
            AdjustmentKind.Levels,
            Levels(1.0)
        );
        await document.ExecuteAsync(
            new AddLayerCommand(adjustment, LayerInsertion.AboveTop),
            null,
            ct
        );
        return (document, layer);
    }

    private static LevelsParameters Levels(double gamma) =>
        new(new LevelsChannel(0, 1, gamma, 0, 1), null, null, null);
}
