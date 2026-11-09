using Darkraise.Imaging;
using Darkraise.Imaging.Color;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Editor.Ports;
using Darkraise.Imaging.Primitives;
using Xunit;

namespace Darkraise.Imaging.Editor.Tests.Ports;

// A29: a selection command the engine refuses comes back as a refusal, never as success.
public sealed class DocumentSelectionPortTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static EngineRuntime NewEngine() =>
        global::Darkraise.Imaging.Testing.TestEngines.Create(new EngineOptions { WorkerThreads = 2, Gpu = GpuMode.Off });

    [Fact]
    public async Task ReselectWithNothingStored_IsRefused_WithTheEnginesReason()
    {
        await using var engine = NewEngine();
        var doc = await engine.Documents.CreateAsync(
            new SizeI(32, 32),
            72,
            ColorDepth.Bpc8,
            ColorProfileId.SRgb,
            BackgroundFill.White,
            Ct
        );
        var port = new DocumentSelectionPort(doc);

        var result = await port.ReselectAsync();

        Assert.False(result.Applied);
        Assert.Equal("No stored selection to reselect.", result.RefusalReason);
    }

    [Fact]
    public async Task SelectAll_StillSucceeds()
    {
        await using var engine = NewEngine();
        var doc = await engine.Documents.CreateAsync(
            new SizeI(32, 32),
            72,
            ColorDepth.Bpc8,
            ColorProfileId.SRgb,
            BackgroundFill.White,
            Ct
        );
        var port = new DocumentSelectionPort(doc);

        var result = await port.SelectAllAsync();

        Assert.True(result.Applied);
        Assert.True(port.HasSelection);
    }
}
