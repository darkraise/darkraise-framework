using Darkraise.Imaging;
using Darkraise.Imaging.Color;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Editor.Ports;
using Darkraise.Imaging.Ops.Paint.Inpainting;
using Darkraise.Imaging.Primitives;
using Xunit;

namespace Darkraise.Imaging.Editor.Tests.Ports;

public sealed class DocumentInpaintPortTests
{
    [Fact]
    public async Task TheAdapterPassesTheEnginesRefusalThrough()
    {
        await using var engine = global::Darkraise.Imaging.Testing.TestEngines.Create(
            new EngineOptions { WorkerThreads = 2, Gpu = GpuMode.Off }
        );
        var doc = await engine.Documents.CreateAsync(
            new SizeI(64, 64),
            72,
            ColorDepth.Bpc8,
            ColorProfileId.SRgb,
            BackgroundFill.White,
            TestContext.Current.CancellationToken
        );
        var port = new DocumentInpaintPort(doc);

        var result = await port.FillAsync(
            new ContentAwareFillRequest(doc.CurrentRevision.Root.Children[0].Id, false, 1f),
            null,
            TestContext.Current.CancellationToken
        );

        Assert.Equal("NoSelection", result.Failure!.Code);
    }
}
