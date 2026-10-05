using Darkraise.Imaging;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Testing;
using Darkraise.Imaging.Primitives;
using Xunit;

namespace Darkraise.Imaging.Tests.Verification;

public sealed class ReferenceDocumentFactoryTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static EngineRuntime NewEngine() =>
        EngineRuntime.Create(new EngineOptions { WorkerThreads = 2, Gpu = GpuMode.Off });

    private static int CountNodes(LayerNode node)
    {
        int total = 1;
        if (node is GroupLayer g)
            foreach (var child in g.Children)
                total += CountNodes(child);
        return total;
    }

    [Fact]
    public async Task Ref24Mp10Layer_HasExpectedCanvasSizeAndLayerCount()
    {
        await using var engine = NewEngine();
        var doc = await ReferenceDocumentFactory.Ref24Mp10Layer(engine, Ct);

        Assert.Equal(new SizeI(6000, 4000), doc.CurrentRevision.CanvasSize);
        // Root + background + 9 added layers = 11 nodes; 10 of them are actual layers.
        int nodeCount = CountNodes(doc.CurrentRevision.Root);
        Assert.Equal(11, nodeCount);
        Assert.Equal(10, doc.CurrentRevision.Root.Children.Length);
    }

    // Unlike Ref24Mp10Layer, this kind's construction issues no ExecuteAsync at all, so its history
    // log starts empty — the shape SessionPlayer's ≥200-step scripted session needs so its own forward
    // steps are the ONLY entries in the log (no pre-existing structural-setup entries to confound the
    // exact-count assertion).
    [Fact]
    public async Task Canvas24MpSingleLayer_HasExpectedCanvasSize_AndEmptyHistory()
    {
        await using var engine = NewEngine();
        var doc = await ReferenceDocumentFactory.Canvas24MpSingleLayer(engine, Ct);

        Assert.Equal(new SizeI(6000, 4000), doc.CurrentRevision.CanvasSize);
        Assert.Single(doc.CurrentRevision.Root.Children);
        Assert.Empty(doc.History.Snapshot.Entries);
    }

    [Fact]
    public async Task Canvas4x4Synthetic_IsDeterministic_AcrossSeparateBuilds()
    {
        await using var engineA = NewEngine();
        await using var engineB = NewEngine();
        var docA = await ReferenceDocumentFactory.Canvas4x4Synthetic(engineA, Ct);
        var docB = await ReferenceDocumentFactory.Canvas4x4Synthetic(engineB, Ct);

        var size = docA.CurrentRevision.CanvasSize;
        Assert.Equal(new SizeI(4, 4), size);
        var region = new Darkraise.Imaging.Primitives.RectI(0, 0, size.Width, size.Height);
        var bufferA = RenderProbe.RenderRegion(docA, region, ct: Ct);
        var bufferB = RenderProbe.RenderRegion(docB, region, ct: Ct);
        string hashA = Convert.ToHexString(
            System.Security.Cryptography.SHA256.HashData(bufferA.Data)
        );
        string hashB = Convert.ToHexString(
            System.Security.Cryptography.SHA256.HashData(bufferB.Data)
        );
        Assert.Equal(hashA, hashB);
    }

    [Fact]
    public async Task Ref100Mp_ThrowsNotSupported_NamingTheDeferringStage()
    {
        await using var engine = NewEngine();
        var ex = await Assert.ThrowsAsync<NotSupportedException>(() =>
            ReferenceDocumentFactory.CreateAsync(ReferenceDocumentKind.Ref100Mp, engine, Ct)
        );
        Assert.Contains("scale.100mp", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Ref200Mp16BitMultiLayer_ThrowsNotSupported_NamingTheDeferringStage()
    {
        await using var engine = NewEngine();
        var ex = await Assert.ThrowsAsync<NotSupportedException>(() =>
            ReferenceDocumentFactory.CreateAsync(
                ReferenceDocumentKind.Ref200Mp16BitMultiLayer,
                engine,
                Ct
            )
        );
        Assert.Contains("scale.200mp", ex.Message, StringComparison.Ordinal);
    }
}
