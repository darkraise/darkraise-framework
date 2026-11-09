using Darkraise.Imaging;
using Darkraise.Imaging.Color;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Transforms.Commands;
using Xunit;

namespace Darkraise.Imaging.Tests.History;

// A31's undo-step limit, at the engine: EngineOptions.UndoSteps caps every document's history.
public sealed class UndoStepLimitTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task ADocument_KeepsNoMoreStepsThanTheEngineAllows()
    {
        await using var engine = global::Darkraise.Imaging.Testing.TestEngines.Create(
            new EngineOptions
            {
                WorkerThreads = 1,
                Gpu = GpuMode.Off,
                UndoSteps = 3,
            }
        );
        var doc = await engine.Documents.CreateAsync(
            new SizeI(64, 64),
            72,
            ColorDepth.Bpc8,
            ColorProfileId.SRgb,
            BackgroundFill.White,
            Ct
        );

        for (int i = 0; i < 5; i++)
            Assert.True((await doc.ExecuteAsync(new SetPpiCommand(100 + i), ct: Ct)).Succeeded);

        Assert.Equal(3, doc.History.Capacity);
        Assert.Equal(3, doc.History.Snapshot.Entries.Length);
    }

    [Fact]
    public async Task WithNoLimitGiven_TheHistoryKeepsItsDefault()
    {
        await using var engine = global::Darkraise.Imaging.Testing.TestEngines.Create(
            new EngineOptions { WorkerThreads = 1, Gpu = GpuMode.Off }
        );
        var doc = await engine.Documents.CreateAsync(
            new SizeI(64, 64),
            72,
            ColorDepth.Bpc8,
            ColorProfileId.SRgb,
            BackgroundFill.White,
            Ct
        );

        Assert.Equal(1000, doc.History.Capacity);
    }
}
