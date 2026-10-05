using Darkraise.Imaging;
using Darkraise.Imaging.Adjustments;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Documents.Commands;
using Darkraise.Imaging.Color;
using Darkraise.Imaging.Primitives;
using Xunit;

namespace Darkraise.Imaging.Tests.Documents;

public sealed class AdjustmentEditTests
{
    private static EngineRuntime NewEngine() =>
        EngineRuntime.Create(new EngineOptions { WorkerThreads = 2, Gpu = GpuMode.Off });

    private static async Task<(Document doc, LayerId id)> DocWithLevels(
        EngineRuntime e,
        CancellationToken ct
    )
    {
        var doc = await e.Documents.CreateAsync(
            new SizeI(64, 64),
            72,
            ColorDepth.Bpc8,
            ColorProfileId.SRgb,
            BackgroundFill.White,
            ct
        );
        var adj = new AdjustmentLayer(
            new LayerCommon(
                new LayerId(50),
                "lv",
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
            new LevelsParameters(new LevelsChannel(0, 1, 1, 0, 1), null, null, null)
        );
        await doc.ExecuteAsync(new AddLayerCommand(adj, LayerInsertion.AboveTop), null, ct);
        return (doc, new LayerId(50));
    }

    private static LevelsParameters Gamma(double gamma) =>
        new(new LevelsChannel(0, 1, gamma, 0, 1), null, null, null);

    [Fact]
    public async Task SetAdjustmentParameters_ReplacesParameters()
    {
        await using var e = NewEngine();
        var (doc, id) = await DocWithLevels(e, TestContext.Current.CancellationToken);
        var r = await doc.ExecuteAsync(
            new SetAdjustmentParametersCommand(id, Gamma(2.0)),
            null,
            TestContext.Current.CancellationToken
        );
        Assert.True(r.Succeeded);
        var a = (AdjustmentLayer)doc.CurrentRevision.FindLayer(id)!;
        Assert.Equal(2.0, ((LevelsParameters)a.Parameters).Composite.Gamma);
    }

    [Fact]
    public async Task SetAdjustmentParameters_KindMismatch_Rejected()
    {
        await using var e = NewEngine();
        var (doc, id) = await DocWithLevels(e, TestContext.Current.CancellationToken);
        var r = await doc.ExecuteAsync(
            new SetAdjustmentParametersCommand(id, new InvertParameters()),
            null,
            TestContext.Current.CancellationToken
        );
        Assert.False(r.Succeeded);
        Assert.Equal(nameof(AdjustmentParameterException), r.Failure!.Code);
    }

    [Fact]
    public async Task SetAdjustmentParameters_NonAdjustmentTarget_Rejected()
    {
        await using var e = NewEngine();
        var (doc, _) = await DocWithLevels(e, TestContext.Current.CancellationToken);
        var bg = doc.CurrentRevision.Root.Children[0].Id; // background raster
        var r = await doc.ExecuteAsync(
            new SetAdjustmentParametersCommand(bg, Gamma(1.0)),
            null,
            TestContext.Current.CancellationToken
        );
        Assert.Equal(nameof(LayerOperationError.NotAnAdjustment), r.Failure!.Code);
    }

    [Fact]
    public async Task Scrub_UpdateThenCommit_AppliesFinalValue()
    {
        await using var e = NewEngine();
        var (doc, id) = await DocWithLevels(e, TestContext.Current.CancellationToken);
        await using var scrub = doc.BeginInteractive(new AdjustmentScrubDescriptor(id));
        await scrub.UpdateAsync(Gamma(1.25), TestContext.Current.CancellationToken);
        await scrub.UpdateAsync(Gamma(1.75), TestContext.Current.CancellationToken);
        var res = await scrub.CommitAsync(TestContext.Current.CancellationToken);
        Assert.True(res.Succeeded);
        var a = (AdjustmentLayer)doc.CurrentRevision.FindLayer(id)!;
        Assert.Equal(1.75, ((LevelsParameters)a.Parameters).Composite.Gamma);
    }

    [Fact]
    public async Task Scrub_UpdateThenCancel_RestoresBaseline()
    {
        await using var e = NewEngine();
        var (doc, id) = await DocWithLevels(e, TestContext.Current.CancellationToken);
        var before = doc.CurrentRevision;
        await using (var scrub = doc.BeginInteractive(new AdjustmentScrubDescriptor(id)))
        {
            await scrub.UpdateAsync(Gamma(1.25), TestContext.Current.CancellationToken);
            await scrub.UpdateAsync(Gamma(1.75), TestContext.Current.CancellationToken);
            await scrub.CancelAsync();
        }

        // Baseline restored exactly: same revision object, original gamma untouched.
        Assert.Same(before, doc.CurrentRevision);
        var a = (AdjustmentLayer)doc.CurrentRevision.FindLayer(id)!;
        Assert.Equal(1.0, ((LevelsParameters)a.Parameters).Composite.Gamma);

        // A subsequent normal command still works — no refcount corruption from the cancelled scrub.
        var r = await doc.ExecuteAsync(
            new SetAdjustmentParametersCommand(id, Gamma(2.0)),
            null,
            TestContext.Current.CancellationToken
        );
        Assert.True(r.Succeeded);
        var a2 = (AdjustmentLayer)doc.CurrentRevision.FindLayer(id)!;
        Assert.Equal(2.0, ((LevelsParameters)a2.Parameters).Composite.Gamma);
    }

    [Fact]
    public async Task BeginInteractive_PinsBaseline_AndCommitKeepsDocumentFunctional()
    {
        await using var e = NewEngine();
        var (doc, id) = await DocWithLevels(e, TestContext.Current.CancellationToken);
        var before = doc.CurrentRevision;
        var beforeRc = before.RefCount;
        await using (var scrub = doc.BeginInteractive(new AdjustmentScrubDescriptor(id)))
        {
            // Pinned: publishing reference + the session's baseline pin.
            Assert.Equal(beforeRc + 1, before.RefCount);
            await scrub.UpdateAsync(Gamma(1.5), TestContext.Current.CancellationToken);
            var res = await scrub.CommitAsync(TestContext.Current.CancellationToken);
            Assert.True(res.Succeeded);
        }

        // Pin released exactly once — the document is still functional (no leak, no use-after-free).
        var r = await doc.ExecuteAsync(
            new SetAdjustmentParametersCommand(id, Gamma(2.0)),
            null,
            TestContext.Current.CancellationToken
        );
        Assert.True(r.Succeeded);
        var a = (AdjustmentLayer)doc.CurrentRevision.FindLayer(id)!;
        Assert.Equal(2.0, ((LevelsParameters)a.Parameters).Composite.Gamma);
    }

    [Fact]
    public async Task Scrub_CommitWithoutUpdate_ThrowsAndLeavesSessionCancellable()
    {
        await using var e = NewEngine();
        var (doc, id) = await DocWithLevels(e, TestContext.Current.CancellationToken);
        var before = doc.CurrentRevision;
        var beforeRc = before.RefCount;

        // Scoped disposal (not an explicit CancelAsync call): this is the path that actually wedges
        // pre-fix, since DisposeAsync short-circuits to a no-op once `_closed` is set, and the buggy
        // CommitAsync set `_closed` before the guard threw.
        await using (var scrub = doc.BeginInteractive(new AdjustmentScrubDescriptor(id)))
        {
            // Pinned: publishing reference + the session's baseline pin.
            Assert.Equal(beforeRc + 1, before.RefCount);
            await Assert.ThrowsAsync<InvalidOperationException>(() =>
                scrub.CommitAsync(TestContext.Current.CancellationToken)
            );
        }

        // The throw must leave the session open so disposal still rolls back and releases the
        // baseline pin — otherwise the pin, and every subsequent BeginInteractive, leak/wedge for
        // the document's lifetime.
        Assert.Equal(beforeRc, before.RefCount);

        // A fresh session must succeed — no "already active" from a stranded _interactiveActive.
        await using var scrub2 = doc.BeginInteractive(new AdjustmentScrubDescriptor(id));
        await scrub2.UpdateAsync(Gamma(1.5), TestContext.Current.CancellationToken);
        var res = await scrub2.CommitAsync(TestContext.Current.CancellationToken);
        Assert.True(res.Succeeded);
        var a = (AdjustmentLayer)doc.CurrentRevision.FindLayer(id)!;
        Assert.Equal(1.5, ((LevelsParameters)a.Parameters).Composite.Gamma);
    }

    [Fact]
    public async Task Scrub_UpdateAfterCommit_ThrowsAndDoesNotOverwriteCommittedRevision()
    {
        await using var e = NewEngine();
        var (doc, id) = await DocWithLevels(e, TestContext.Current.CancellationToken);
        await using var scrub = doc.BeginInteractive(new AdjustmentScrubDescriptor(id));
        await scrub.UpdateAsync(Gamma(1.25), TestContext.Current.CancellationToken);
        var res = await scrub.CommitAsync(TestContext.Current.CancellationToken);
        Assert.True(res.Succeeded);
        var committed = doc.CurrentRevision;

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            scrub.UpdateAsync(Gamma(9.0), TestContext.Current.CancellationToken)
        );

        // The committed revision must still be current — a post-commit Update must not silently
        // replace it with an un-undoable preview.
        Assert.Same(committed, doc.CurrentRevision);
        var a = (AdjustmentLayer)doc.CurrentRevision.FindLayer(id)!;
        Assert.Equal(1.25, ((LevelsParameters)a.Parameters).Composite.Gamma);
    }

    [Fact]
    public async Task Scrub_DoubleCancel_SecondThrows()
    {
        await using var e = NewEngine();
        var (doc, id) = await DocWithLevels(e, TestContext.Current.CancellationToken);
        await using var scrub = doc.BeginInteractive(new AdjustmentScrubDescriptor(id));
        await scrub.UpdateAsync(Gamma(1.25), TestContext.Current.CancellationToken);
        await scrub.CancelAsync();

        await Assert.ThrowsAsync<InvalidOperationException>(() => scrub.CancelAsync());
    }
}
