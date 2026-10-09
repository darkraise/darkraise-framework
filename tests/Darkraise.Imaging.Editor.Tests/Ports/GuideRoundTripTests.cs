using Darkraise.Imaging;
using Darkraise.Imaging.Color;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Documents.Commands;
using Darkraise.Imaging.Editor.Ports;
using Darkraise.Imaging.Primitives;
using Xunit;

namespace Darkraise.Imaging.Editor.Tests.Ports;

/// <summary>
/// FR-UI-09's persistence clause: guides survive a <c>.dfp</c> save and reopen at the same positions.
///
/// <para><c>DfpGuideDto</c> has existed since S7-12c and the engine's own serializer suite already
/// round-trips a revision through it, so this is a proof rather than new ground — but v0.14's
/// equivalent test is exactly what found the corner-radius gap, where the DTO existed, the engine
/// suite passed, and the property was dropped on the way through the shipped path. That is why it is
/// driven through the SHIPPED save and open — <c>DocumentManager.SaveAsync</c> and the app's own
/// <c>IDocumentOpenPort</c> — and read back through <c>IDocumentSurface.Guides</c>, which is the
/// property the canvas actually paints from.</para>
/// </summary>
public sealed class GuideRoundTripTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static EngineRuntime NewEngine() =>
        global::Darkraise.Imaging.Testing.TestEngines.Create(new EngineOptions { WorkerThreads = 2, Gpu = GpuMode.Off });

    /// <summary>
    /// Both orientations, and fractional positions rather than round numbers: a serializer that wrote
    /// an integer would round these and be caught, where 100 and 200 would come back looking correct.
    /// </summary>
    private static readonly Guide[] Distinctive =
    [
        new(new GuideId(1), GuideOrientation.Horizontal, 137.25),
        new(new GuideId(2), GuideOrientation.Vertical, 412.75),
        new(new GuideId(9), GuideOrientation.Horizontal, 3.5),
    ];

    [Fact]
    public async Task GuidesSurviveASaveAndReopen()
    {
        await using var engine = NewEngine();
        string path = Path.Combine(Path.GetTempPath(), $"df-guides-{Guid.NewGuid():N}.dfp");

        try
        {
            var doc = await engine.Documents.CreateAsync(
                new SizeI(800, 600),
                72.0,
                ColorDepth.Bpc8,
                ColorProfileId.SRgb,
                BackgroundFill.White,
                Ct
            );
            var edit = new DocumentLayerEditPort(doc);
            foreach (var guide in Distinctive)
                Assert.True((await edit.ExecuteAsync(new AddGuideCommand(guide), Ct)).Succeeded);
            await engine.Documents.SaveAsync(doc, path, ct: Ct);

            // A SECOND runtime, so nothing about the reopened document can be shared with the one that
            // wrote it — the file is genuinely the only thing crossing between them.
            await using var reader = NewEngine();
            var opened = await new EngineDocumentOpenPort(reader).OpenAsync(path, null, Ct);

            var reopened = opened.Surface.Guides;
            Assert.Equal(Distinctive.Length, reopened.Length);
            foreach (var expected in Distinctive)
            {
                var actual = Assert.Single(reopened, g => g.Id == expected.Id);
                Assert.Equal(expected.Orientation, actual.Orientation);
                Assert.Equal(expected.Position, actual.Position, 6);
            }
        }
        finally
        {
            File.Delete(path);
        }
    }

    /// <summary>
    /// A guide deleted before the save must stay deleted, and the ids of the survivors must not shift.
    /// Writing the array by index rather than by id would pass the test above and renumber here, which
    /// would silently make the next Move Guide move the wrong line.
    /// </summary>
    [Fact]
    public async Task ADeletedGuideDoesNotComeBackAndTheIdsDoNotShift()
    {
        await using var engine = NewEngine();
        string path = Path.Combine(Path.GetTempPath(), $"df-guides-{Guid.NewGuid():N}.dfp");

        try
        {
            var doc = await engine.Documents.CreateAsync(
                new SizeI(800, 600),
                72.0,
                ColorDepth.Bpc8,
                ColorProfileId.SRgb,
                BackgroundFill.White,
                Ct
            );
            var edit = new DocumentLayerEditPort(doc);
            foreach (var guide in Distinctive)
                await edit.ExecuteAsync(new AddGuideCommand(guide), Ct);
            await edit.ExecuteAsync(new DeleteGuideCommand(new GuideId(2)), Ct);
            await engine.Documents.SaveAsync(doc, path, ct: Ct);

            await using var reader = NewEngine();
            var opened = await new EngineDocumentOpenPort(reader).OpenAsync(path, null, Ct);

            var reopened = opened.Surface.Guides;
            Assert.Equal(2, reopened.Length);
            Assert.DoesNotContain(reopened, g => g.Id == new GuideId(2));
            Assert.Equal(137.25, Assert.Single(reopened, g => g.Id == new GuideId(1)).Position, 6);
            Assert.Equal(3.5, Assert.Single(reopened, g => g.Id == new GuideId(9)).Position, 6);
        }
        finally
        {
            File.Delete(path);
        }
    }
}
