using System.Collections.Immutable;
using Darkraise.Imaging;
using Darkraise.Imaging.Color;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Documents.Commands;
using Darkraise.Imaging.Editor.Ports;
using Darkraise.Imaging.Primitives;
using Xunit;

namespace Darkraise.Imaging.Editor.Tests.Ports;

/// <summary>
/// Slices are revision state like guides: they survive a <c>.dfp</c> save and reopen through the shipped save and
/// open ports, and the surface tells the host when they change, including through undo and redo.
/// </summary>
public sealed class SliceRoundTripTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static EngineRuntime NewEngine() =>
        global::Darkraise.Imaging.Testing.TestEngines.Create(new EngineOptions { WorkerThreads = 2, Gpu = GpuMode.Off });

    private static Slice S(uint id, string name, int x, int y, int w, int h) => new(new SliceId(id), name, new RectI(x, y, w, h));

    private static Task<Document> NewDocument(EngineRuntime engine) =>
        engine.Documents.CreateAsync(new SizeI(800, 600), 72.0, ColorDepth.Bpc8, ColorProfileId.SRgb, BackgroundFill.White, Ct);

    [Fact]
    public async Task SlicesSurviveASaveAndReopen_WithIdsOrderRepeatedNamesAndBoundsPastTheCanvas()
    {
        await using var engine = NewEngine();
        string path = Path.Combine(Path.GetTempPath(), $"df-slices-{Guid.NewGuid():N}.dfp");
        Slice[] expected =
        [
            S(12, "hat.tex", 0, 0, 64, 64),
            S(1, "hat.tex", -4, 10, 32, 32),
            S(7, "naïve 帽子.tex", 790, 590, 50, 50),
        ];
        try
        {
            var doc = await NewDocument(engine);
            var edit = new DocumentLayerEditPort(doc);
            Assert.True((await edit.ExecuteAsync(new SetSlicesCommand(expected.ToImmutableArray()), Ct)).Succeeded);
            await engine.Documents.SaveAsync(doc, path, ct: Ct);

            await using var reader = NewEngine();
            var opened = await new EngineDocumentOpenPort(reader).OpenAsync(path, null, Ct);

            Assert.Equal(expected, opened.Surface.Slices.ToArray());
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public async Task ADocumentSavedWithoutSlicesReopensWithNone()
    {
        await using var engine = NewEngine();
        string path = Path.Combine(Path.GetTempPath(), $"df-slices-{Guid.NewGuid():N}.dfp");
        try
        {
            var doc = await NewDocument(engine);
            await engine.Documents.SaveAsync(doc, path, ct: Ct);

            await using var reader = NewEngine();
            var opened = await new EngineDocumentOpenPort(reader).OpenAsync(path, null, Ct);

            Assert.False(opened.Surface.Slices.IsDefault);
            Assert.Empty(opened.Surface.Slices);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public async Task SlicesChanged_FiresForSliceEditsUndoAndRedo_ButNotForOtherEdits()
    {
        await using var engine = NewEngine();
        var doc = await NewDocument(engine);
        using var surface = new DocumentSurface(engine.Documents, engine, doc, a => a());
        int raised = 0;
        surface.SlicesChanged += () => Interlocked.Increment(ref raised);

        Assert.True((await surface.Edit.ExecuteAsync(new AddSliceCommand(S(1, "a", 0, 0, 10, 10)), Ct)).Succeeded);
        Assert.True(SpinWait.SpinUntil(() => Volatile.Read(ref raised) == 1, TimeSpan.FromSeconds(5)));
        Assert.Single(surface.Slices);

        Assert.True(
            (
                await surface.Edit.ExecuteAsync(new AddGuideCommand(new Guide(new GuideId(1), GuideOrientation.Vertical, 10)), Ct)
            ).Succeeded
        );
        await Task.Delay(150, Ct);
        Assert.Equal(1, Volatile.Read(ref raised));

        Assert.True((await surface.History.UndoAsync(Ct)).Succeeded); // the guide
        Assert.True((await surface.History.UndoAsync(Ct)).Succeeded); // the slice
        Assert.True(SpinWait.SpinUntil(() => Volatile.Read(ref raised) == 2, TimeSpan.FromSeconds(5)));
        Assert.Empty(surface.Slices);

        Assert.True((await surface.History.RedoAsync(Ct)).Succeeded); // the slice again
        Assert.True((await surface.History.RedoAsync(Ct)).Succeeded); // the guide
        Assert.True(SpinWait.SpinUntil(() => Volatile.Read(ref raised) == 3, TimeSpan.FromSeconds(5)));
        Assert.Single(surface.Slices);
    }
}
