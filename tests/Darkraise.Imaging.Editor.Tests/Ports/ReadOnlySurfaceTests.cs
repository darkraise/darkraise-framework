using Darkraise.Imaging;
using Darkraise.Imaging.Color;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Documents.Commands;
using Darkraise.Imaging.Editor.Canvas;
using Darkraise.Imaging.Editor.Ports;
using Darkraise.Imaging.Ops.Paint;
using Darkraise.Imaging.Primitives;
using Xunit;

namespace Darkraise.Imaging.Editor.Tests.Ports;

public sealed class ReadOnlySurfaceTests
{
    private const string Reason = "Workshop content is read-only. Copy into mod to edit.";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static async Task<(EngineRuntime Engine, Document Document, DocumentSurface Surface)> OpenAsync()
    {
        var engine = global::Darkraise.Imaging.Testing.TestEngines.Create(
            new EngineOptions { WorkerThreads = 2, Gpu = GpuMode.Off }
        );
        var document = await engine.Documents.CreateAsync(
            new SizeI(32, 32),
            72.0,
            ColorDepth.Bpc8,
            ColorProfileId.SRgb,
            BackgroundFill.White,
            Ct
        );
        return (engine, document, new DocumentSurface(engine.Documents, engine, document, a => a()));
    }

    [Fact]
    public async Task TheSurfaceMirrorsTheEngineDocument_AndEditsThroughItAreRefused()
    {
        var (engine, document, surface) = await OpenAsync();
        await using var _ = engine;
        using var __ = surface;

        surface.ReadOnlyReason = Reason;

        Assert.Equal(Reason, document.ReadOnlyReason);
        Assert.Equal(Reason, surface.ReadOnlyReason);
        var result = await surface.Edit.ExecuteAsync(
            new AddGuideCommand(new Guide(new GuideId(1), GuideOrientation.Vertical, 4)),
            Ct
        );
        Assert.False(result.Succeeded);
        Assert.Equal("read-only", result.Failure!.Code);
    }

    [Fact]
    public async Task TheEditorDocumentPushesItsReasonToTheSurface()
    {
        var (engine, document, surface) = await OpenAsync();
        await using var _ = engine;
        using var __ = surface;
        var editorDocument = new EditorDocument(surface, "hat.tex", post: a => a());

        editorDocument.ReadOnlyReason = Reason;
        Assert.Equal(Reason, document.ReadOnlyReason);

        editorDocument.ReadOnlyReason = null;
        Assert.Null(document.ReadOnlyReason);
    }

    [Fact]
    public async Task ABrushStrokeOnAReadOnlySurface_IsRefusedWithTheReason_NotThrown()
    {
        var (engine, document, surface) = await OpenAsync();
        await using var _ = engine;
        using var __ = surface;
        surface.ReadOnlyReason = Reason;
        var before = document.CurrentRevision;

        var start = surface.Paint.BeginStroke(
            new StrokeSpec
            {
                Tool = BrushToolKind.Brush,
                TargetLayer = document.CurrentRevision.Root.Children[0].Id,
                Brush = new BrushParameters
                {
                    DiameterPx = 8,
                    Hardness = 1,
                    Opacity = 1f,
                    Flow = 1f,
                    SpacingFraction = 0.1f,
                },
            }
        );

        Assert.Equal(Reason, start.RefusalReason);
        Assert.Null(start.Handle);
        Assert.Same(before, document.CurrentRevision);
    }
}
