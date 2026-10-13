using Darkraise.Imaging;
using Darkraise.Imaging.Color;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Documents.Commands;
using Darkraise.Imaging.Primitives;
using Xunit;

namespace Darkraise.Imaging.Tests.Documents;

public sealed class GuideAndDepthTests : IAsyncDisposable
{
    private readonly List<EngineRuntime> _engines = [];

    public async ValueTask DisposeAsync()
    {
        foreach (var engine in _engines)
            await engine.DisposeAsync();
    }

    private async Task<Document> Doc(ColorDepth d, CancellationToken ct)
    {
        var e = global::Darkraise.Imaging.Testing.TestEngines.Create(new EngineOptions { WorkerThreads = 2, Gpu = GpuMode.Off });
        _engines.Add(e);
        return await e.Documents.CreateAsync(new SizeI(300, 200), 72, d, ColorProfileId.SRgb, BackgroundFill.White, ct);
    }

    [Fact]
    public async Task Guides_Add_Move_Delete()
    {
        var ct = TestContext.Current.CancellationToken;
        var doc = await Doc(ColorDepth.Bpc8, ct);
        await doc.ExecuteAsync(new AddGuideCommand(new Guide(new GuideId(1), GuideOrientation.Vertical, 100)), null, ct);
        Assert.Single(doc.CurrentRevision.Guides);
        await doc.ExecuteAsync(new MoveGuideCommand(new GuideId(1), 150), null, ct);
        Assert.Equal(150, doc.CurrentRevision.Guides[0].Position);
        await doc.ExecuteAsync(new DeleteGuideCommand(new GuideId(1)), null, ct);
        Assert.Empty(doc.CurrentRevision.Guides);
    }

    [Fact]
    public async Task ConvertDepth_8To16_SetsDepthAndFormat()
    {
        var ct = TestContext.Current.CancellationToken;
        var doc = await Doc(ColorDepth.Bpc8, ct);
        var r = await doc.ExecuteAsync(new ConvertDepthCommand(ColorDepth.Bpc16), null, ct);
        Assert.True(r.Succeeded);
        Assert.Equal(ColorDepth.Bpc16, doc.CurrentRevision.Depth);
        Assert.Equal(PixelDepth.Unorm16, doc.CurrentRevision.Format.Depth);
    }

    // Regression: ConvertDepthCommand's Apply returns ctx.Revision unchanged when already at the
    // target depth (doc 02 §Depth conversion). Document.ExecuteAsync must special-case that no-op
    // instead of publishing it — publishing next == current would make RevisionChain.Publish's
    // previous.Release() drop the live revision's own publishing reference, freeing its tree
    // out from under the document.
    [Fact]
    public async Task ConvertDepth_SameDepth_IsNoOp_PreservesRefcountAndSucceedsAfterward()
    {
        var ct = TestContext.Current.CancellationToken;
        var doc = await Doc(ColorDepth.Bpc8, ct);
        var before = doc.CurrentRevision;
        var refCountBefore = before.RefCount;

        var r = await doc.ExecuteAsync(new ConvertDepthCommand(ColorDepth.Bpc8), null, ct);

        Assert.True(r.Succeeded);
        Assert.Same(before, doc.CurrentRevision); // no new revision was published
        Assert.Equal(before.Id, doc.CurrentRevision.Id);
        Assert.Equal(refCountBefore, doc.CurrentRevision.RefCount); // publishing ref untouched

        // The document must still function normally afterward — a corrupted refcount would
        // surface here as a crash, a hang, or a silently broken tree.
        var follow = await doc.ExecuteAsync(
            new AddGuideCommand(new Guide(new GuideId(1), GuideOrientation.Vertical, 10)),
            null,
            ct
        );
        Assert.True(follow.Succeeded);
        Assert.Single(doc.CurrentRevision.Guides);
    }
}
