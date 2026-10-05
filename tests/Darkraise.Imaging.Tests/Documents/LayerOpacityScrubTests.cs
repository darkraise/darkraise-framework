using Darkraise.Imaging;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Documents.Commands;
using Darkraise.Imaging.Color;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Tiles;
using Xunit;

namespace Darkraise.Imaging.Tests.Documents;

/// <summary>
/// The scrub seam behind v0.13's opacity slider. <see cref="InteractiveSession{TValue}"/> and its
/// contract already existed with exactly one implementation —
/// <see cref="AdjustmentScrubDescriptor"/>, driven by the Properties panel — so this is a sibling
/// descriptor rather than new machinery.
///
/// <para><b>What these tests are really pinning</b> is "one gesture, one history entry". A drag emits
/// dozens of values; every one of them must reach the canvas and none of them may reach the undo
/// stack, and the single entry that does land must be built from the session BASELINE rather than
/// from the previous preview — otherwise undo walks back through the drag one step at a time, which
/// is what a person notices.</para>
/// </summary>
public sealed class LayerOpacityScrubTests
{
    private static async Task<(Document Doc, LayerId Id)> NewDocWithLayerAsync(
        EngineRuntime e,
        CancellationToken ct
    )
    {
        var doc = await e.Documents.CreateAsync(
            new SizeI(64, 64),
            72,
            ColorDepth.Bpc8,
            ColorProfileId.SRgb,
            BackgroundFill.Transparent,
            ct
        );
        var id = new LayerId(30);
        var layer = new RasterLayer(
            new LayerCommon(
                id,
                "layer",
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
            TileSurface.CreateUniform(new SizeI(64, 64), TileFormat.Bgra8, 0xFF0000FFu),
            new PointI(0, 0)
        );
        var added = await doc.ExecuteAsync(
            new AddLayerCommand(layer, LayerInsertion.AboveTop),
            null,
            ct
        );
        Assert.True(added.Succeeded);
        return (doc, id);
    }

    private static float OpacityOf(Document doc, LayerId id) =>
        doc.CurrentRevision.FindLayer(id)!.Opacity;

    [Fact]
    public async Task Commit_LandsOneHistoryEntry_HoweverManyPreviewsPrecedeIt()
    {
        await using var e = EngineRuntime.Create(
            new EngineOptions { WorkerThreads = 1, Gpu = GpuMode.Off }
        );
        var ct = TestContext.Current.CancellationToken;
        var (doc, id) = await NewDocWithLayerAsync(e, ct);
        int before = doc.History.Snapshot.Entries.Length;

        var session = doc.BeginInteractive(new LayerOpacityScrubDescriptor(id));
        for (int i = 10; i <= 60; i += 10)
            await session.UpdateAsync(i / 100f, ct);
        var result = await session.CommitAsync(ct);

        Assert.True(result.Succeeded);
        Assert.Equal(0.6f, OpacityOf(doc, id));
        Assert.Equal(before + 1, doc.History.Snapshot.Entries.Length);
    }

    /// <summary>
    /// The baseline rule, stated as a person would notice it failing: ONE undo takes the whole drag
    /// back. A handler that built each command from the previous preview instead of the baseline would
    /// still commit one entry, and that entry would restore the second-to-last preview rather than the
    /// value the layer had before the gesture started.
    /// </summary>
    [Fact]
    public async Task Undo_AfterAScrub_RestoresThePreGestureValue()
    {
        await using var e = EngineRuntime.Create(
            new EngineOptions { WorkerThreads = 1, Gpu = GpuMode.Off }
        );
        var ct = TestContext.Current.CancellationToken;
        var (doc, id) = await NewDocWithLayerAsync(e, ct);
        await doc.ExecuteAsync(
            new SetLayerPropertiesCommand(id, new LayerPropertyChanges(Opacity: 0.8f)),
            null,
            ct
        );

        var session = doc.BeginInteractive(new LayerOpacityScrubDescriptor(id));
        await session.UpdateAsync(0.5f, ct);
        await session.UpdateAsync(0.3f, ct);
        await session.UpdateAsync(0.1f, ct);
        await session.CommitAsync(ct);
        Assert.Equal(0.1f, OpacityOf(doc, id));

        await doc.History.UndoAsync(ct);

        Assert.Equal(0.8f, OpacityOf(doc, id));
    }

    [Fact]
    public async Task Previews_DoNotEnterHistory()
    {
        await using var e = EngineRuntime.Create(
            new EngineOptions { WorkerThreads = 1, Gpu = GpuMode.Off }
        );
        var ct = TestContext.Current.CancellationToken;
        var (doc, id) = await NewDocWithLayerAsync(e, ct);
        int before = doc.History.Snapshot.Entries.Length;

        var session = doc.BeginInteractive(new LayerOpacityScrubDescriptor(id));
        for (int i = 0; i < 8; i++)
            await session.UpdateAsync(0.9f - (i * 0.1f), ct);

        Assert.Equal(before, doc.History.Snapshot.Entries.Length);
        await session.CancelAsync();
    }

    [Fact]
    public async Task Cancel_RestoresTheBaseline_AndFreesTheSlotForAnotherScrub()
    {
        await using var e = EngineRuntime.Create(
            new EngineOptions { WorkerThreads = 1, Gpu = GpuMode.Off }
        );
        var ct = TestContext.Current.CancellationToken;
        var (doc, id) = await NewDocWithLayerAsync(e, ct);

        var first = doc.BeginInteractive(new LayerOpacityScrubDescriptor(id));
        await first.UpdateAsync(0.2f, ct);
        await first.CancelAsync();

        Assert.Equal(1f, OpacityOf(doc, id)); // back to the pre-gesture value

        // The pin and the single-session slot must both have been released, or nothing can scrub again
        // for the document's lifetime — the leak a drag interrupted by capture loss would otherwise
        // cause, which is why the panel cancels unconditionally on teardown.
        var second = doc.BeginInteractive(new LayerOpacityScrubDescriptor(id));
        await second.UpdateAsync(0.4f, ct);
        await second.CommitAsync(ct);
        Assert.Equal(0.4f, OpacityOf(doc, id));
    }

    [Fact]
    public async Task UnknownLayer_IsRefusedBeforeTheSessionOpens()
    {
        await using var e = EngineRuntime.Create(
            new EngineOptions { WorkerThreads = 1, Gpu = GpuMode.Off }
        );
        var ct = TestContext.Current.CancellationToken;
        var (doc, _) = await NewDocWithLayerAsync(e, ct);

        Assert.Throws<InvalidLayerOperationException>(() =>
            doc.BeginInteractive(new LayerOpacityScrubDescriptor(new LayerId(999)))
        );

        // The refusal must not have consumed the slot: BeginInteractive undoes its own pin when
        // CreateHandler throws, and a leak here would be invisible until the next real gesture.
        var ok = doc.BeginInteractive(new LayerOpacityScrubDescriptor(new LayerId(30)));
        await ok.UpdateAsync(0.5f, ct);
        await ok.CommitAsync(ct);
        Assert.Equal(0.5f, OpacityOf(doc, new LayerId(30)));
    }
}
