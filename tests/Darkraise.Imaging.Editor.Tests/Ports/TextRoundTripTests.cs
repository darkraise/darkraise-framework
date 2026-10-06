// tests/Darkraise.Imaging.Editor.Tests/Ports/TextRoundTripTests.cs
using Darkraise.Imaging.Editor.Ports;
using Darkraise.Imaging.Editor.Tools;
using Darkraise.Imaging;
using Darkraise.Imaging.Color;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Text;
using Xunit;

namespace Darkraise.Imaging.Editor.Tests.Ports;

/// <summary>
/// FR-TXT-02's second acceptance clause — "all properties persist and re-edit after save/reload" — and
/// FR-DOC-11's text half. It is the one claim in this version that no single layer can make on its own:
/// the strip has to produce a style, the session has to carry it, <c>.dfp</c> has to write and read it,
/// and <c>ForLayer</c> has to hand it back. A gap anywhere is invisible to every other test here.
///
/// <para>Driven through the SHIPPED save and open paths — <c>DocumentManager.SaveAsync</c> and the app's
/// own <c>IDocumentOpenPort</c> — rather than the serializer directly, so a file this suite writes is a
/// file the application would write.</para>
/// </summary>
public sealed class TextRoundTripTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static EngineRuntime NewEngine() =>
        EngineRuntime.Create(new EngineOptions { WorkerThreads = 2, Gpu = GpuMode.Off });

    /// <summary>
    /// Every one of the eight properties set to something OTHER than its default, so a property that
    /// silently failed to persist would come back as the default and be caught, rather than matching by
    /// accident. Segoe UI because it is the one family Windows always ships.
    /// </summary>
    private static TextStyle DistinctiveStyle() =>
        new()
        {
            FontFamily = "Segoe UI",
            Weight = new FontWeight(FontWeights.SemiBold),
            Style = FontStyle.Italic,
            SizePt = 37.5,
            Color = new ColorRgba(12, 34, 56, 210),
            Alignment = TextAlignment.Justify,
            LineHeightFactor = 1.75,
            TrackingPerMille = -22,
        };

    [Fact]
    public async Task EveryStyledProperty_SurvivesASaveAndReload_AndTheLayerIsEditableAgain()
    {
        await using var engine = NewEngine();
        string path = Path.Combine(Path.GetTempPath(), $"df-text-{Guid.NewGuid():N}.dfp");
        var style = DistinctiveStyle();

        try
        {
            var doc = await engine.Documents.CreateAsync(
                new SizeI(400, 200),
                72.0,
                ColorDepth.Bpc8,
                ColorProfileId.SRgb,
                BackgroundFill.White,
                Ct
            );
            using (
                var session = new DocumentTextPort(doc).BeginParagraphText(
                    new RectD(20, 30, 200, 120),
                    style
                )
            )
            {
                session.InsertText("words on a picture");
                Assert.True((await session.CommitAsync(Ct)).Succeeded);
            }
            await engine.Documents.SaveAsync(doc, path, ct: Ct);

            // A SECOND runtime, so nothing about the reopened document can be shared with the one that
            // wrote it — the file is genuinely the only thing crossing between them.
            await using var reader = NewEngine();
            var opened = await new EngineDocumentOpenPort(reader).OpenAsync(path, null, Ct);
            var reopened = Assert.IsType<TextLayer>(LastLayerOf(reader, opened));

            Assert.Equal("words on a picture", reopened.Content.Text);
            Assert.Equal(TextKind.Paragraph, reopened.Content.Kind);
            Assert.Equal(new SizeD(200, 120), reopened.Content.BoxSize);
            Assert.Equal(style, reopened.Content.Style);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public async Task AReloadedLayer_ReOpensForEditing_WithItsOwnStyleIntact()
    {
        // The "re-edit" half. A layer whose text survived but which ForLayer refuses would satisfy the
        // persistence clause and fail the requirement.
        await using var engine = NewEngine();
        string path = Path.Combine(Path.GetTempPath(), $"df-text-{Guid.NewGuid():N}.dfp");
        var style = DistinctiveStyle();

        try
        {
            var doc = await engine.Documents.CreateAsync(
                new SizeI(400, 200),
                72.0,
                ColorDepth.Bpc8,
                ColorProfileId.SRgb,
                BackgroundFill.White,
                Ct
            );
            using (
                var session = new DocumentTextPort(doc).BeginPointText(new PointD(40, 90), style)
            )
            {
                session.InsertText("hello");
                await session.CommitAsync(Ct);
            }
            await engine.Documents.SaveAsync(doc, path, ct: Ct);

            await using var reader = NewEngine();
            var opened = await new EngineDocumentOpenPort(reader).OpenAsync(path, null, Ct);
            var reopenedDoc = DocumentBehind(reader);
            var layerId = reopenedDoc.CurrentRevision.Root.Children[^1].Id;
            var port = new DocumentTextPort(reopenedDoc);

            var start = port.BeginExistingLayer(layerId, new PointD(45, 90));

            Assert.Null(start.RefusalReason);
            using var again = start.Handle!;
            Assert.True(again.HasInk);
            Assert.Equal(TextKind.Point, again.Kind);
            // The strip is filled from exactly this on re-entry, so a style that came back wrong here
            // would be written over the layer the moment anything was adjusted.
            Assert.Equal(style, again.Style);

            // And it is still a live edit, not a read-only view. The caret is moved to the end first
            // because ForLayer put it where the hit point resolved - (45,90) is a few pixels into
            // "hello", so it landed at the start, which is the gesture working rather than failing.
            again.MoveCaret(CaretMove.DocEnd, extend: false);
            again.InsertText("!");
            Assert.True((await again.CommitAsync(Ct)).Succeeded);
            var final = Assert.IsType<TextLayer>(reopenedDoc.CurrentRevision.Root.Children[^1]);
            Assert.Equal("hello!", final.Content.Text);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public async Task TheStripRebuildsTheSameStyleItStartedWith_AfterTheRoundTrip()
    {
        // Closes the loop the other two leave open: the properties survive the file, and the strip's
        // own projection of them survives too. LineHeightFactor is the one that could quietly break —
        // it is nullable in the engine and a plain double in the strip.
        await using var engine = NewEngine();
        string path = Path.Combine(Path.GetTempPath(), $"df-text-{Guid.NewGuid():N}.dfp");
        var strip = new TextOptionsViewModel();
        strip.LoadFrom(DistinctiveStyle());

        try
        {
            var doc = await engine.Documents.CreateAsync(
                new SizeI(400, 200),
                72.0,
                ColorDepth.Bpc8,
                ColorProfileId.SRgb,
                BackgroundFill.White,
                Ct
            );
            using (
                var session = new DocumentTextPort(doc).BeginPointText(
                    new PointD(40, 90),
                    strip.ToStyle()
                )
            )
            {
                session.InsertText("hello");
                await session.CommitAsync(Ct);
            }
            await engine.Documents.SaveAsync(doc, path, ct: Ct);

            await using var reader = NewEngine();
            _ = await new EngineDocumentOpenPort(reader).OpenAsync(path, null, Ct);
            var reopenedDoc = DocumentBehind(reader);
            var layerId = reopenedDoc.CurrentRevision.Root.Children[^1].Id;
            using var again = new DocumentTextPort(reopenedDoc).BeginExistingLayer(layerId).Handle!;

            var reloadedStrip = new TextOptionsViewModel();
            reloadedStrip.LoadFrom(again.Style);

            Assert.Equal(strip.FontFamily, reloadedStrip.FontFamily);
            Assert.Equal(strip.SizePt, reloadedStrip.SizePt);
            Assert.Equal(strip.Weight, reloadedStrip.Weight);
            Assert.Equal(strip.Style, reloadedStrip.Style);
            Assert.Equal(strip.Color, reloadedStrip.Color);
            Assert.Equal(strip.Alignment, reloadedStrip.Alignment);
            Assert.Equal(strip.LineHeightFactor, reloadedStrip.LineHeightFactor);
            Assert.Equal(strip.TrackingPerMille, reloadedStrip.TrackingPerMille);
            again.Cancel();
        }
        finally
        {
            File.Delete(path);
        }
    }

    private static LayerNode LastLayerOf(EngineRuntime engine, OpenedDocument opened)
    {
        _ = opened;
        return DocumentBehind(engine).CurrentRevision.Root.Children[^1];
    }

    /// <summary>
    /// The reopened document itself. <see cref="IDocumentOpenPort"/> deliberately hands back only an
    /// <see cref="IDocumentSurface"/> — <c>OpenResult</c> carries a Document, which the H2-01 canon
    /// keeps out of app signatures — so this reaches past it to the manager's own registry, which is
    /// the only place a test can get the engine object the assertions need.
    /// </summary>
    private static Document DocumentBehind(EngineRuntime engine) =>
        engine.Documents.OpenDocuments[^1];
}
