using System.Collections.Immutable;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Ops.Paint.Inpainting;
using Darkraise.Imaging.Selections;
using Darkraise.Imaging.Selections.Commands;
using Darkraise.Imaging.Transforms;
using Darkraise.Imaging.Color;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Tiles;
using Xunit;
using static Darkraise.Imaging.Tests.Paint.Inpainting.InpaintTestDocs;

namespace Darkraise.Imaging.Tests.Paint.Inpainting;

/// <summary>
/// Content-aware fill against a real document (FR-TOOL-10, spec §5.1): what it writes, what it refuses,
/// and that computing off the write gate can neither lose a fill nor wedge the document.
/// </summary>
public sealed class ContentAwareFillTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static ContentAwareFillRequest Req(uint target, bool all = false) =>
        new(new LayerId(target), all, 1f);

    [Fact]
    public async Task OnlySelectedPixelsChangeAndTheObjectIsGone()
    {
        await using var engine = NewEngine();
        var canvas = new SizeI(160, 160);
        var doc = DocWith(engine, canvas, Striped(1, canvas, engine.Store));
        await Select(doc, new RectD(38, 38, 20, 20));
        var outside = Px(doc, 1, 10, 10);
        var justOutside = Px(doc, 1, 60, 60);

        var result = await ContentAwareFill.RunAsync(doc, Req(1), null, Ct);

        Assert.True(result.Succeeded, result.Failure?.Message);
        for (int y = 38; y < 58; y++)
        for (int x = 38; x < 58; x++)
            Assert.NotEqual(Magenta, Px(doc, 1, x, y));
        Assert.Equal(outside, Px(doc, 1, 10, 10));
        Assert.Equal(justOutside, Px(doc, 1, 60, 60));
    }

    [Fact]
    public async Task OneUndoRestoresThePictureAndHistoryNamesTheFill()
    {
        await using var engine = NewEngine();
        var canvas = new SizeI(160, 160);
        var doc = DocWith(engine, canvas, Striped(1, canvas, engine.Store));
        await Select(doc, new RectD(38, 38, 20, 20));

        await ContentAwareFill.RunAsync(doc, Req(1), null, Ct);

        Assert.Equal("Content-Aware Fill", doc.History.Snapshot.Entries[^1].DisplayName);
        Assert.True((await doc.History.UndoAsync(Ct)).Succeeded);
        Assert.Equal(Magenta, Px(doc, 1, 45, 45));
    }

    [Fact]
    public async Task SampleAllLayersWritesOnlyTheEmptyLayerInsideTheSelection()
    {
        await using var engine = NewEngine();
        var canvas = new SizeI(160, 160);
        var doc = DocWith(
            engine,
            canvas,
            Striped(1, canvas, engine.Store),
            Empty(2, canvas, engine.Store)
        );
        await Select(doc, new RectD(38, 38, 20, 20));
        var baseBefore = Px(doc, 1, 45, 45);

        var result = await ContentAwareFill.RunAsync(doc, Req(2, all: true), null, Ct);

        Assert.True(result.Succeeded, result.Failure?.Message);
        Assert.Equal(255, Px(doc, 2, 45, 45).A);
        Assert.NotEqual(Magenta, Px(doc, 2, 45, 45));
        Assert.Equal(0, Px(doc, 2, 10, 10).A);
        Assert.Equal(baseBefore, Px(doc, 1, 45, 45));
    }

    [Fact]
    public async Task LayerOnlySamplingOverAHalfTransparentLayerLeavesNoTraceOfTheObject()
    {
        await using var engine = NewEngine();
        var canvas = new SizeI(160, 160);
        var doc = DocWith(engine, canvas, Striped(1, canvas, engine.Store, alpha: 128));
        await Select(doc, new RectD(38, 38, 20, 20));

        await ContentAwareFill.RunAsync(doc, Req(1), null, Ct);

        var (b, g, r, a) = Px(doc, 1, 47, 47);
        Assert.InRange(a, 118, 138);
        Assert.False(r == 255 && b == 255 && g == 0, "the magenta object still shows");
    }

    [Fact]
    public async Task AHalfCoveredObjectPixelIsPartOfTheHole()
    {
        await using var engine = NewEngine();
        var canvas = new SizeI(160, 160);
        var doc = DocWith(engine, canvas, Striped(1, canvas, engine.Store));
        await Select(doc, new RectD(40.5, 40.5, 15, 15), antiAlias: true);

        await ContentAwareFill.RunAsync(doc, Req(1), null, Ct);

        // Half covered: halfway between the magenta object (green 0) and the bright stripe the fill
        // puts there (green 128). All the way to either end would mean the coverage lerp is lost.
        var (_, g, _, _) = Px(doc, 1, 40, 47);
        Assert.InRange(g, 20, 110);
    }

    [Theory]
    [InlineData("none", "NoSelection")]
    [InlineData("locked", "LayerLockedException")]
    [InlineData("toolarge", "SelectionTooLarge")]
    [InlineData("everything", "NothingToSample")]
    public async Task RefusalsDoNoWork(string kind, string code)
    {
        await using var engine = NewEngine();
        var canvas = kind == "toolarge" ? new SizeI(4000, 3200) : new SizeI(160, 160);
        var layer = Striped(
            1,
            canvas,
            engine.Store,
            locks: kind == "locked" ? LayerLocks.Pixels : LayerLocks.None
        );
        var doc = DocWith(engine, canvas, layer);
        if (kind == "toolarge")
            await Select(doc, new RectD(100, 100, 3800, 3000));
        else if (kind == "everything")
            await Select(doc, new RectD(0, 0, 160, 160));
        else if (kind == "locked")
            await Select(doc, new RectD(38, 38, 20, 20));
        int entries = doc.History.Snapshot.Entries.Length;

        var result = await ContentAwareFill.RunAsync(doc, Req(1), null, Ct);

        Assert.False(result.Succeeded);
        Assert.Equal(code, result.Failure!.Code);
        Assert.Equal(entries, doc.History.Snapshot.Entries.Length);
    }

    [Fact]
    public async Task InDevelopTheFillRefusesBeforeAnyWork()
    {
        await using var engine = NewEngine();
        var canvas = new SizeI(160, 160);
        var doc = DocWith(engine, canvas, Striped(1, canvas, engine.Store));
        await Select(doc, new RectD(38, 38, 20, 20));
        await using var develop = await doc.BeginDevelopAsync(Ct);

        var result = await ContentAwareFill.RunAsync(doc, Req(1), null, Ct);

        Assert.Equal("InDevelop", result.Failure!.Code);
    }

    [Fact]
    public async Task AnEditDuringTheComputeMakesTheFillRefuse()
    {
        await using var engine = NewEngine();
        var canvas = new SizeI(160, 160);
        var doc = DocWith(engine, canvas, Striped(1, canvas, engine.Store));
        await Select(doc, new RectD(38, 38, 20, 20));

        var result = await ContentAwareFill.RunAsync(
            doc,
            Req(1),
            null,
            afterCompute: () => Select(doc, new RectD(0, 0, 10, 10)),
            Ct
        );

        Assert.False(result.Succeeded);
        Assert.Equal("DocumentChanged", result.Failure!.Code);
        Assert.Equal(Magenta, Px(doc, 1, 45, 45));
    }

    [Fact]
    public async Task AGestureLiveAtCommitMakesTheFillRefuse()
    {
        await using var engine = NewEngine();
        var canvas = new SizeI(160, 160);
        var doc = DocWith(engine, canvas, Striped(1, canvas, engine.Store));
        await Select(doc, new RectD(38, 38, 20, 20));
        ITransformSession? session = null;

        var result = await ContentAwareFill.RunAsync(
            doc,
            Req(1),
            null,
            afterCompute: () =>
            {
                session = doc.BeginTransform(
                    new TransformDescriptor { Target = TransformTarget.Layers([new LayerId(1)]) }
                );
                return Task.CompletedTask;
            },
            Ct
        );
        session!.Cancel();

        Assert.Equal("DocumentChanged", result.Failure!.Code);
        Assert.DoesNotContain(
            doc.History.Snapshot.Entries,
            e => e.DisplayName == "Content-Aware Fill"
        );
    }

    [Fact]
    public async Task ACancelAfterTheComputeDoesNotWedgeTheDocument()
    {
        await using var engine = NewEngine();
        var canvas = new SizeI(160, 160);
        var doc = DocWith(engine, canvas, Striped(1, canvas, engine.Store));
        await Select(doc, new RectD(38, 38, 20, 20));
        using var cts = new CancellationTokenSource();

        var result = await ContentAwareFill.RunAsync(
            doc,
            Req(1),
            null,
            afterCompute: () =>
            {
                cts.Cancel();
                return Task.CompletedTask;
            },
            cts.Token
        );
        var next = await Select(doc, new RectD(0, 0, 4, 4)).WaitAsync(TimeSpan.FromSeconds(10), Ct);

        Assert.True(result.Succeeded, result.Failure?.Message);
        Assert.True(next.Succeeded);
    }

    [Fact]
    public async Task ThePinIsReleasedWhenTheRunIsCancelled()
    {
        await using var engine = NewEngine();
        var canvas = new SizeI(160, 160);
        var doc = DocWith(engine, canvas, Striped(1, canvas, engine.Store));
        await Select(doc, new RectD(38, 38, 20, 20));
        var before = doc.CurrentRevision;
        int refs = before.RefCount;
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            ContentAwareFill.RunAsync(doc, Req(1), null, cts.Token)
        );

        Assert.Equal(refs, before.RefCount);
    }

    [Fact]
    public async Task ThePinIsReleasedWhenTheFillRefuses()
    {
        await using var engine = NewEngine();
        var canvas = new SizeI(160, 160);
        var doc = DocWith(engine, canvas, Striped(1, canvas, engine.Store));
        var before = doc.CurrentRevision;
        int refs = before.RefCount;

        var result = await ContentAwareFill.RunAsync(doc, Req(1), null, Ct);

        Assert.Equal("NoSelection", result.Failure!.Code);
        Assert.Equal(refs, before.RefCount);
    }
}
