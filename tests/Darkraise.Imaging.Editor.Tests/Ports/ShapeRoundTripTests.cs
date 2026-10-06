using Darkraise.Imaging.Editor.Ports;
using Darkraise.Imaging.Editor.Tools;
using Darkraise.Imaging;
using Darkraise.Imaging.Color;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Transforms;
using Darkraise.Imaging.Vector;
using Xunit;

namespace Darkraise.Imaging.Editor.Tests.Ports;

/// <summary>
/// FR-DOC-11's shape half — "shape layers remain editable indefinitely until explicitly rasterized" —
/// which no single layer can claim on its own: the strip has to produce a descriptor, the session has
/// to carry it, <c>.dfp</c> has to write and read it, and <c>BeginShapeEdit</c> has to hand it back. A
/// gap anywhere is invisible to every other test here.
///
/// <para>Driven through the SHIPPED save and open paths rather than the serializer directly, so a file
/// this suite writes is a file the application would write. <c>DfpShapeDto</c> shipped with the vector
/// stack, so this is a proof rather than a feature — and had it failed, it would have been a
/// persistence bug this version FOUND rather than one it caused.</para>
/// </summary>
public sealed class ShapeRoundTripTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static EngineRuntime NewEngine() =>
        EngineRuntime.Create(new EngineOptions { WorkerThreads = 2, Gpu = GpuMode.Off });

    private static Task<Document> NewDoc(EngineRuntime e) =>
        e.Documents.CreateAsync(
            new SizeI(400, 200),
            72.0,
            ColorDepth.Bpc8,
            ColorProfileId.SRgb,
            BackgroundFill.White,
            Ct
        );

    /// <summary>
    /// Every option set to something OTHER than its default, so a property that silently failed to
    /// persist would come back as the default and be caught rather than matching by accident.
    /// </summary>
    private static ShapeOptionsViewModel DistinctiveStrip() =>
        new()
        {
            Kind = ShapeKind.Rectangle,
            Fill = new ColorRgba(12, 34, 56, 210),
            HasFill = true,
            Stroke = new ColorRgba(200, 90, 40, 255),
            HasStroke = true,
            StrokeWidth = 7.5,
            CornerRadius = 9,
        };

    [Fact]
    public async Task AShapeSurvivesASaveAndReload_WithEveryOptionIntact()
    {
        await using var engine = NewEngine();
        string path = Path.Combine(Path.GetTempPath(), $"df-shape-{Guid.NewGuid():N}.dfp");
        var strip = DistinctiveStrip();

        try
        {
            var doc = await NewDoc(engine);
            await using (
                var session = new DocumentShapePort(doc).BeginCreate(
                    strip.ToDescriptor(),
                    new PointD(20, 30)
                )
            )
            {
                await session.DragToAsync(
                    new PointD(220, 150),
                    constrain: false,
                    fromCentre: false,
                    Ct
                );
                Assert.True((await session.CommitAsync(Ct)).Succeeded);
            }
            await engine.Documents.SaveAsync(doc, path, ct: Ct);

            // A SECOND runtime, so nothing about the reopened document can be shared with the one that
            // wrote it — the file is genuinely the only thing crossing between them.
            await using var reader = NewEngine();
            _ = await new EngineDocumentOpenPort(reader).OpenAsync(path, null, Ct);
            var reopened = Assert.IsType<ShapeLayer>(LastLayerOf(reader));

            var rect = Assert.IsType<RectangleGeometry>(reopened.Content.Geometry);
            Assert.Equal(200, rect.Rect.Width, 1);
            Assert.Equal(120, rect.Rect.Height, 1);
            Assert.Equal(9, rect.CornerRadius);
            Assert.Equal(strip.Fill, Assert.IsType<SolidPaint>(reopened.Content.Fill).Color);
            Assert.NotNull(reopened.Content.Stroke);
            Assert.Equal(7.5, reopened.Content.Stroke.Width);
            Assert.Equal(
                strip.Stroke,
                Assert.IsType<SolidPaint>(reopened.Content.Stroke.Paint).Color
            );
        }
        finally
        {
            File.Delete(path);
        }
    }

    /// <summary>
    /// The "re-edit" half. A shape whose geometry survived but which <c>BeginShapeEdit</c> refuses
    /// would satisfy the persistence clause and fail the requirement — FR-DOC-11 is about staying
    /// EDITABLE, not merely about surviving.
    /// </summary>
    [Fact]
    public async Task AReloadedShape_ReOpensForEditing_AndAcceptsAChange()
    {
        await using var engine = NewEngine();
        string path = Path.Combine(Path.GetTempPath(), $"df-shape-{Guid.NewGuid():N}.dfp");

        try
        {
            var doc = await NewDoc(engine);
            await using (
                var session = new DocumentShapePort(doc).BeginCreate(
                    DistinctiveStrip().ToDescriptor(),
                    new PointD(20, 30)
                )
            )
            {
                await session.DragToAsync(
                    new PointD(220, 150),
                    constrain: false,
                    fromCentre: false,
                    Ct
                );
                await session.CommitAsync(Ct);
            }
            await engine.Documents.SaveAsync(doc, path, ct: Ct);

            await using var reader = NewEngine();
            _ = await new EngineDocumentOpenPort(reader).OpenAsync(path, null, Ct);
            var reopenedDoc = DocumentBehind(reader);
            var layerId = reopenedDoc.CurrentRevision.Root.Children[^1].Id;
            var port = new DocumentShapePort(reopenedDoc);

            var start = port.BeginEdit(layerId);

            Assert.Equal(ShapeEditRefusal.None, start.Refusal);
            Assert.NotNull(start.Handle);
            await using var again = start.Handle;

            // A live edit, not a read-only view.
            await again.SetCornerRadiusAsync(21, Ct);
            Assert.True((await again.CommitAsync(Ct)).Succeeded);

            var final = Assert.IsType<ShapeLayer>(reopenedDoc.CurrentRevision.Root.Children[^1]);
            Assert.Equal(21, Assert.IsType<RectangleGeometry>(final.Content.Geometry).CornerRadius);
        }
        finally
        {
            File.Delete(path);
        }
    }

    /// <summary>
    /// Closes the loop the other two leave open: the options survive the file, and the STRIP's own
    /// projection of them survives too. HasFill is the one that could quietly break — it is a null
    /// paint in the engine and a bool in the strip, so a round trip that turned "no fill" into a
    /// transparent one would still composite identically and read wrong here.
    /// </summary>
    [Fact]
    public async Task TheStripRebuildsWhatItStartedWith_AfterTheRoundTrip()
    {
        await using var engine = NewEngine();
        string path = Path.Combine(Path.GetTempPath(), $"df-shape-{Guid.NewGuid():N}.dfp");
        var strip = DistinctiveStrip();
        strip.HasFill = false; // stroke-only, the case a transparent fill would impersonate

        try
        {
            var doc = await NewDoc(engine);
            await using (
                var session = new DocumentShapePort(doc).BeginCreate(
                    strip.ToDescriptor(),
                    new PointD(20, 30)
                )
            )
            {
                await session.DragToAsync(
                    new PointD(220, 150),
                    constrain: false,
                    fromCentre: false,
                    Ct
                );
                await session.CommitAsync(Ct);
            }
            await engine.Documents.SaveAsync(doc, path, ct: Ct);

            await using var reader = NewEngine();
            _ = await new EngineDocumentOpenPort(reader).OpenAsync(path, null, Ct);
            var reopened = Assert.IsType<ShapeLayer>(LastLayerOf(reader));

            var rebuilt = new ShapeOptionsViewModel();
            rebuilt.LoadFrom(reopened.Content);

            Assert.False(rebuilt.HasFill);
            Assert.True(rebuilt.HasStroke);
            Assert.Equal(strip.Kind, rebuilt.Kind);
            Assert.Equal(strip.Stroke, rebuilt.Stroke);
            Assert.Equal(strip.StrokeWidth, rebuilt.StrokeWidth);
            Assert.Equal(strip.CornerRadius, rebuilt.CornerRadius);
        }
        finally
        {
            File.Delete(path);
        }
    }

    private static LayerNode LastLayerOf(EngineRuntime engine) =>
        DocumentBehind(engine).CurrentRevision.Root.Children[^1];

    private static Document DocumentBehind(EngineRuntime engine) =>
        engine.Documents.OpenDocuments[^1];
}
