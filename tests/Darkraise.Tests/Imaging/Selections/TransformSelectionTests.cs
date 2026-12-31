using System.Collections.Immutable;
using System.Numerics;
using Darkraise.Imaging;
using Darkraise.Imaging.Color;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Selections;
using Darkraise.Imaging.Selections.Commands;
using Darkraise.Imaging.Tiles;
using Xunit;

namespace Darkraise.Imaging.Tests.Selections;

// FR-XFRM-10 Transform selection + nudge (doc 08): the marching-ants preview transforms the outline
// polylines cached at Begin (no mask resample mid-gesture); commit inverse-maps the mask exactly once.
file sealed class CancelAtFirstReport(List<double?> steps, CancellationTokenSource stop) : IProgress<OperationProgress>
{
    public void Report(OperationProgress value)
    {
        lock (steps)
            steps.Add(value.Fraction);
        stop.Cancel();
    }
}

public sealed class TransformSelectionTests
{
    private const int TileSize = TileFormat.TileSize;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static EngineRuntime NewEngine() =>
        global::Darkraise.Imaging.Testing.TestEngines.Create(new EngineOptions { WorkerThreads = 2, Gpu = GpuMode.Off });

    private static async Task<Document> DocWithRectSelection(EngineRuntime engine, SizeI canvas, RectI rect)
    {
        var doc = await engine.Documents.CreateAsync(canvas, 72, ColorDepth.Bpc8, ColorProfileId.SRgb, BackgroundFill.White, Ct);
        await doc.ExecuteAsync(
            new SetSelectionShapeCommand(
                new RectangleShape(new RectD(rect.X, rect.Y, rect.Width, rect.Height)),
                SelectionCombineMode.Replace,
                antiAlias: false
            ),
            null,
            Ct
        );
        return doc;
    }

    // ── Step 1 brief tests (adapted per amendment 1: ctx.PublishOutline does not exist; the preview is
    // read back through Document.GetSelectionOutline, the real S8 delivery hook) ──────────────────────

    [Fact]
    public async Task TransformSelection_PreviewOutline_MatchesCommittedMaskOutline_Within1px()
    {
        await using var engine = NewEngine();
        var canvas = new SizeI(300, 300);
        var doc = await DocWithRectSelection(engine, canvas, new RectI(20, 20, 80, 60));
        var canvasRect = new RectI(0, 0, canvas.Width, canvas.Height);

        using var s = doc.BeginTransformSelection(new TransformSelectionDescriptor(SelectionTransformKind.Affine));
        var m = Matrix3x2D.Translation(30, 10) * Matrix3x2D.Scale(1.5, 1.0);
        s.SetMatrix(m);

        var preview = doc.GetSelectionOutline(doc.CurrentRevision, canvasRect, 0);
        Assert.NotNull(preview);
        var previewBounds = Bounds(preview!);

        var result = await s.CommitAsync(Ct);
        Assert.True(result.Succeeded);

        var committed = SelectionOutlineExtractor.Extract(doc.CurrentRevision, canvasRect, level: 0);
        var committedBounds = Bounds(committed);

        // Bounding-box agreement of the two outlines within 1 px — the preview is the exact affine image
        // of the begin-time polylines, the committed outline re-extracts marching squares on the
        // resampled mask; both describe the same transformed rectangle.
        Assert.InRange(previewBounds.MinX - committedBounds.MinX, -1.0, 1.0);
        Assert.InRange(previewBounds.MinY - committedBounds.MinY, -1.0, 1.0);
        Assert.InRange(previewBounds.MaxX - committedBounds.MaxX, -1.0, 1.0);
        Assert.InRange(previewBounds.MaxY - committedBounds.MaxY, -1.0, 1.0);
    }

    // ── Regression: hook must clear before the terminal fold publishes (task-S7-review.md Finding 1) ──

    [Fact]
    public async Task TransformSelection_Commit_ClearsPreviewHook_BeforeTerminalFoldPublishes()
    {
        await using var engine = NewEngine();
        var canvas = new SizeI(200, 200);
        var doc = await DocWithRectSelection(engine, canvas, new RectI(20, 20, 40, 30));
        var canvasRect = new RectI(0, 0, canvas.Width, canvas.Height);

        using var s = doc.BeginTransformSelection(new TransformSelectionDescriptor(SelectionTransformKind.Affine));
        s.SetMatrix(Matrix3x2D.Translation(50, 50));

        // CommitAsync's synchronous prefix — the terminal CAS, then ClearActiveTransformSelection —
        // runs to completion before the method's first genuine await point (a C# async-method
        // guarantee, not a timing race): the terminal fold itself needs a worker-pool thread hop to
        // publish, so this call always returns a still-pending Task, but only AFTER the hook has
        // already been cleared on this thread.
        var duringRevision = doc.CurrentRevision;
        var commitTask = s.CommitAsync(Ct);

        // With the hook cleared, GetSelectionOutline must already have fallen through to the S8
        // cache path for `duringRevision` (still the pinned pre-commit baseline at this instant),
        // NOT the session's live (translated) preview outline — that would be the stale-preview bug
        // Finding 1 described. Passing the same captured revision to both sides keeps this comparison
        // itself race-free regardless of how fast the background fold job runs.
        var expectedDuring = SelectionOutlineExtractor.Extract(duringRevision, canvasRect, level: 0);
        var duringCommit = doc.GetSelectionOutline(duringRevision, canvasRect, 0);
        Assert.NotNull(duringCommit);
        Assert.Equal(Bounds(expectedDuring), Bounds(duringCommit!));

        var result = await commitTask;
        Assert.True(result.Succeeded);

        // After the await, the hook must reflect the freshly committed revision, not the mid-commit
        // (still-pinned) one used above.
        var committedRevision = doc.CurrentRevision;
        var expectedAfter = SelectionOutlineExtractor.Extract(committedRevision, canvasRect, level: 0);
        var afterCommit = doc.GetSelectionOutline(committedRevision, canvasRect, 0);
        Assert.NotNull(afterCommit);
        Assert.Equal(Bounds(expectedAfter), Bounds(afterCommit!));
        Assert.NotEqual(Bounds(expectedDuring), Bounds(expectedAfter)); // sanity: commit actually moved it
    }

    [Fact]
    public async Task TranslateByTileMultiple_ShiftsBoundsByDelta()
    {
        await using var engine = NewEngine();
        var canvas = new SizeI(768, 512);
        var doc = await DocWithRectSelection(engine, canvas, new RectI(0, 0, 256, 256)); // tile-aligned

        var result = await doc.ExecuteAsync(
            new TranslateSelectionCommand(new PointI(256, 0)), // one tile east
            null,
            Ct
        );

        Assert.True(result.Succeeded);
        Assert.True(doc.CurrentRevision.Selection.Active.IsActive);
        Assert.Equal(new RectI(256, 0, 256, 256), doc.CurrentRevision.Selection.Active.Bounds);
    }

    // ── Non-tile-multiple translate correctness ────────────────────────────────────────────────────

    [Fact]
    public async Task TranslateSelection_NonTileMultipleDelta_ShiftsContentToExactNewPosition()
    {
        await using var engine = NewEngine();
        var canvas = new SizeI(256, 256);
        var doc = await DocWithRectSelection(engine, canvas, new RectI(30, 30, 20, 20));

        var result = await doc.ExecuteAsync(new TranslateSelectionCommand(new PointI(13, 7)), null, Ct);

        Assert.True(result.Succeeded);
        var mask = doc.CurrentRevision.Selection.Active.Mask;
        Assert.Equal(new RectI(43, 37, 20, 20), doc.CurrentRevision.Selection.Active.Bounds);
        // Interior of the shifted rect is fully selected; the old footprint is fully cleared.
        Assert.Equal(255, SampleMask(mask, 50, 45));
        Assert.Equal(0, SampleMask(mask, 35, 35));
    }

    // ── NoActiveSelection typed throw (both the command and the session-begin path) ───────────────────

    [Fact]
    public async Task TranslateSelection_NoActiveSelection_FailsTyped()
    {
        await using var engine = NewEngine();
        var doc = await engine.Documents.CreateAsync(
            new SizeI(64, 64),
            72,
            ColorDepth.Bpc8,
            ColorProfileId.SRgb,
            BackgroundFill.White,
            Ct
        );

        var result = await doc.ExecuteAsync(new TranslateSelectionCommand(new PointI(5, 5)), null, Ct);

        Assert.False(result.Succeeded);
        Assert.Equal(nameof(InvalidSelectionOperationException), result.Failure!.Code);
    }

    [Fact]
    public async Task BeginTransformSelection_NoActiveSelection_ThrowsTyped_AndDocumentStaysReusable()
    {
        await using var engine = NewEngine();
        var doc = await engine.Documents.CreateAsync(
            new SizeI(64, 64),
            72,
            ColorDepth.Bpc8,
            ColorProfileId.SRgb,
            BackgroundFill.White,
            Ct
        );

        var ex = Assert.Throws<InvalidSelectionOperationException>(() =>
            doc.BeginTransformSelection(new TransformSelectionDescriptor(SelectionTransformKind.Affine))
        );
        Assert.Equal(SelectionErrorReason.NoActiveSelection, ex.Reason);

        // The failed Begin must unwind the interactive slot: a fresh Begin (now with a selection) works.
        await doc.ExecuteAsync(
            new SetSelectionShapeCommand(new RectangleShape(new RectD(0, 0, 10, 10)), SelectionCombineMode.Replace),
            null,
            Ct
        );
        using var s = doc.BeginTransformSelection(new TransformSelectionDescriptor(SelectionTransformKind.Affine));
        s.Cancel();
    }

    // ── Homography NotSupported (X1's TransformModel has no Perspective case; X9 seam) ────────────────

    [Fact]
    public async Task BeginTransformSelection_Homography_ThrowsNotSupported_AndDocumentStaysReusable()
    {
        await using var engine = NewEngine();
        var doc = await DocWithRectSelection(engine, new SizeI(64, 64), new RectI(0, 0, 20, 20));

        Assert.Throws<NotSupportedException>(() =>
            doc.BeginTransformSelection(new TransformSelectionDescriptor(SelectionTransformKind.Homography))
        );

        // Unwound: Affine still works right after.
        using var s = doc.BeginTransformSelection(new TransformSelectionDescriptor(SelectionTransformKind.Affine));
        s.Cancel();
    }

    // ── Scale+translate commit correctness ─────────────────────────────────────────────────────────

    [Fact]
    public async Task TransformSelection_ScaleAndTranslate_CommitProducesTransformedBounds()
    {
        await using var engine = NewEngine();
        var canvas = new SizeI(200, 200);
        var doc = await DocWithRectSelection(engine, canvas, new RectI(20, 20, 40, 30)); // x[20,60) y[20,50)

        using (var s = doc.BeginTransformSelection(new TransformSelectionDescriptor(SelectionTransformKind.Affine)))
        {
            // p' = 2p + (10, 5): corners (20,20)->(50,45), (60,50)->(130,105).
            var m = Matrix3x2D.Translation(10, 5) * Matrix3x2D.Scale(2.0, 2.0);
            s.SetMatrix(m);
            var result = await s.CommitAsync(Ct);
            Assert.True(result.Succeeded);
        }

        var mask = doc.CurrentRevision.Selection.Active.Mask;
        var bounds = Threshold50Bounds(mask, canvas);
        Assert.InRange(bounds.X, 49, 51);
        Assert.InRange(bounds.Y, 44, 46);
        Assert.InRange(bounds.Right, 129, 131);
        Assert.InRange(bounds.Bottom, 104, 106);
    }

    // ── Rotation coverage gap (task-S7-review.md item c): scale+translate alone can't distinguish a
    // reversed rotation direction, since an axis-preserving transform's bounding box IS the shape. A
    // rotated rect's bbox is direction-agnostic, so this test compares actual geometry pointwise. ────

    [Fact]
    public async Task TransformSelection_Rotate30Degrees_PreviewAgreesWithCommittedOutline_PointwiseWithin1_5px()
    {
        await using var engine = NewEngine();
        var canvas = new SizeI(300, 300);
        // Comfortably inside the canvas so a 30-degree rotation about the rect's own center never
        // clips against the canvas edge (which would exercise the partial/off-canvas paths instead of
        // the plain rotate-in-place path this test targets).
        var rect = new RectI(100, 100, 80, 60);
        var doc = await DocWithRectSelection(engine, canvas, rect);
        var canvasRect = new RectI(0, 0, canvas.Width, canvas.Height);
        var center = new PointD(rect.X + rect.Width / 2.0, rect.Y + rect.Height / 2.0);

        using var s = doc.BeginTransformSelection(new TransformSelectionDescriptor(SelectionTransformKind.Affine));
        var m = Matrix3x2D.Rotation(Math.PI / 6, center); // 30 degrees about the rect's own center
        s.SetMatrix(m);

        var preview = doc.GetSelectionOutline(doc.CurrentRevision, canvasRect, 0);
        Assert.NotNull(preview);

        var result = await s.CommitAsync(Ct);
        Assert.True(result.Succeeded);

        var committed = SelectionOutlineExtractor.Extract(doc.CurrentRevision, canvasRect, level: 0);

        // Nearest-point (point-to-segment) distance, not bbox comparison: a bug that reversed the
        // rotation direction (e.g. a transposed submatrix or a sign error interacting with Invert) would
        // rotate this non-square rect by -30 degrees instead of +30. For this rect's half-diagonal
        // (~50px), the two candidate corners sit 60 degrees apart on the same radius, i.e. ~50px apart
        // (2*R*sin(30 deg)) — vastly more than the 1.5px tolerance below, so a reversed rotation fails
        // this assertion by a wide margin rather than marginally.
        var maxDeviation = MaxNearestPointDistance(preview!.Polylines, committed.Polylines);
        Assert.True(maxDeviation <= 1.5, $"preview/committed rotation disagreement of {maxDeviation:F3}px exceeds 1.5px");
    }

    // ── Non-invertible matrix mid-gesture: dropped silently (X8 convention), never throws ─────────────

    [Fact]
    public async Task SetMatrix_NonInvertible_DropsUpdateSilently_KeepsPriorPreview()
    {
        await using var engine = NewEngine();
        var canvas = new SizeI(200, 200);
        var doc = await DocWithRectSelection(engine, canvas, new RectI(20, 20, 40, 30));
        var canvasRect = new RectI(0, 0, canvas.Width, canvas.Height);

        using var s = doc.BeginTransformSelection(new TransformSelectionDescriptor(SelectionTransformKind.Affine));
        s.SetMatrix(Matrix3x2D.Translation(15, 5));
        var goodPreview = Bounds(doc.GetSelectionOutline(doc.CurrentRevision, canvasRect, 0)!);

        s.SetMatrix(Matrix3x2D.Scale(0, 0)); // singular: must be dropped silently, not throw

        var afterPreview = Bounds(doc.GetSelectionOutline(doc.CurrentRevision, canvasRect, 0)!);
        Assert.Equal(goodPreview.MinX, afterPreview.MinX);
        Assert.Equal(goodPreview.MinY, afterPreview.MinY);
        Assert.Equal(goodPreview.MaxX, afterPreview.MaxX);
        Assert.Equal(goodPreview.MaxY, afterPreview.MaxY);
        s.Cancel();
    }

    // ── Cancel restores the pinned baseline ────────────────────────────────────────────────────────

    [Fact]
    public async Task TransformSelection_Cancel_RestoresBaseline()
    {
        await using var engine = NewEngine();
        var canvas = new SizeI(200, 200);
        var doc = await DocWithRectSelection(engine, canvas, new RectI(20, 20, 40, 30));
        var before = doc.CurrentRevision;
        var boundsBefore = before.Selection.Active.Bounds;

        var s = doc.BeginTransformSelection(new TransformSelectionDescriptor(SelectionTransformKind.Affine));
        s.SetMatrix(Matrix3x2D.Translation(50, 50));
        s.Cancel();

        Assert.Same(before, doc.CurrentRevision);
        Assert.Equal(boundsBefore, doc.CurrentRevision.Selection.Active.Bounds);
        s.Dispose();
    }

    // ── Transform to fully off-canvas: auto-deselect with a warning ───────────────────────────────────

    [Fact]
    public async Task TransformSelection_ToFullyOffCanvas_AutoDeselectsWithWarning()
    {
        await using var engine = NewEngine();
        var canvas = new SizeI(200, 200);
        var doc = await DocWithRectSelection(engine, canvas, new RectI(20, 20, 40, 30));

        using var s = doc.BeginTransformSelection(new TransformSelectionDescriptor(SelectionTransformKind.Affine));
        s.SetMatrix(Matrix3x2D.Translation(5000, 5000)); // clips the resample dest to nothing
        var result = await s.CommitAsync(Ct);

        Assert.True(result.Succeeded);
        Assert.Contains(result.Warnings, w => w.Code == "NoPixelsSelected");
        Assert.False(doc.CurrentRevision.Selection.Active.IsActive);
    }

    // ── Pool balance ────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public async Task TransformSelection_CommitThenClose_ReturnsPoolToBaseline()
    {
        await using var engine = NewEngine();
        var pool = engine.Store.Pool;
        var canvas = new SizeI(256, 256);
        var doc = await DocWithRectSelection(engine, canvas, new RectI(20, 20, 40, 30));

        using (var s = doc.BeginTransformSelection(new TransformSelectionDescriptor(SelectionTransformKind.Affine)))
        {
            s.SetMatrix(Matrix3x2D.Translation(15, 10));
            await s.CommitAsync(Ct);
        }

        Assert.True(pool.ResidentBytes > 0);
        await engine.Documents.CloseAsync(doc.Id);
        Assert.Equal(0, pool.ResidentBytes);
    }

    [Fact]
    public async Task TranslateSelection_CommitThenClose_ReturnsPoolToBaseline()
    {
        await using var engine = NewEngine();
        var pool = engine.Store.Pool;
        var canvas = new SizeI(256, 256);
        var doc = await DocWithRectSelection(engine, canvas, new RectI(20, 20, 40, 30));

        await doc.ExecuteAsync(new TranslateSelectionCommand(new PointI(13, 7)), null, Ct);

        Assert.True(pool.ResidentBytes > 0);
        await engine.Documents.CloseAsync(doc.Id);
        Assert.Equal(0, pool.ResidentBytes);
    }

    // ── helpers ─────────────────────────────────────────────────────────────────────────────────────

    private static (double MinX, double MinY, double MaxX, double MaxY) Bounds(SelectionOutline o)
    {
        double minX = double.MaxValue,
            minY = double.MaxValue,
            maxX = double.MinValue,
            maxY = double.MinValue;
        foreach (var pl in o.Polylines)
        foreach (var p in pl.Points.Span)
        {
            minX = Math.Min(minX, p.X);
            minY = Math.Min(minY, p.Y);
            maxX = Math.Max(maxX, p.X);
            maxY = Math.Max(maxY, p.Y);
        }
        return (minX, minY, maxX, maxY);
    }

    // 50%-coverage bounds: the same threshold SelectionOutlineExtractor contours at, and — unlike the
    // "any nonzero" TightBounds envelope — stable to within about half a pixel under bilinear resampling,
    // since a symmetric ramp's midpoint tracks the true geometric edge regardless of the ramp's width.
    private static RectI Threshold50Bounds(MaskSurface mask, SizeI canvas)
    {
        int minX = int.MaxValue,
            minY = int.MaxValue,
            maxX = int.MinValue,
            maxY = int.MinValue;
        for (int y = 0; y < canvas.Height; y++)
        for (int x = 0; x < canvas.Width; x++)
        {
            if (SampleMask(mask, x, y) < 128)
                continue;
            minX = Math.Min(minX, x);
            maxX = Math.Max(maxX, x);
            minY = Math.Min(minY, y);
            maxY = Math.Max(maxY, y);
        }
        return maxX < minX ? default : new RectI(minX, minY, maxX - minX + 1, maxY - minY + 1);
    }

    // Worst-case (max over subject vertices) nearest-point distance from `subject`'s polyline vertices
    // to `reference`'s polyline EDGES (not just its vertices): the two outlines come from independent
    // pipelines with unrelated vertex density (an exact affine map of the begin-time contour vs. a
    // fresh marching-squares re-trace of the resampled mask), so comparing to the nearest point ON the
    // reference's boundary — not just its sampled vertices — is what actually verifies "same shape."
    private static double MaxNearestPointDistance(
        ImmutableArray<SelectionPolyline> subject,
        ImmutableArray<SelectionPolyline> reference
    )
    {
        double worst = 0;
        foreach (var subjectPolyline in subject)
        foreach (var p in subjectPolyline.Points.Span)
        {
            double nearest = double.MaxValue;
            foreach (var refPolyline in reference)
            {
                var pts = refPolyline.Points.Span;
                int segments = refPolyline.IsClosed ? pts.Length : pts.Length - 1;
                for (int i = 0; i < segments; i++)
                {
                    var a = pts[i];
                    var b = pts[(i + 1) % pts.Length];
                    nearest = Math.Min(nearest, DistancePointToSegment(p, a, b));
                }
            }
            worst = Math.Max(worst, nearest);
        }
        return worst;
    }

    private static double DistancePointToSegment(Vector2 p, Vector2 a, Vector2 b)
    {
        var ab = b - a;
        var lenSq = Vector2.Dot(ab, ab);
        if (lenSq < 1e-12f)
            return Vector2.Distance(p, a);
        var t = Math.Clamp(Vector2.Dot(p - a, ab) / lenSq, 0f, 1f);
        var proj = a + t * ab;
        return Vector2.Distance(p, proj);
    }

    private static int SampleMask(MaskSurface m, int x, int y)
    {
        var tile = new TileIndex(x / TileSize, y / TileSize);
        if (m.Surface.TryGetUniform(tile, out var v))
            return (byte)v;
        using var lease = m.Surface.ReadTile(tile);
        return lease.Pixels[((y % TileSize) * TileSize) + (x % TileSize)];
    }

    [Fact]
    public async Task Commit_ReportsProgress_AndStopsWhenCancelled()
    {
        await using var engine = NewEngine();
        var doc = await DocWithRectSelection(engine, new SizeI(1200, 1200), new RectI(100, 100, 900, 900));
        var matrix = Matrix3x2D.Translation(3, 4) * Matrix3x2D.Scale(1.1, 0.9);
        var steps = new List<double?>();
        using var stop = new CancellationTokenSource();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            doc.ExecuteAsync(new TransformSelectionCommitCommand(matrix), new CancelAtFirstReport(steps, stop), stop.Token)
        );

        Assert.NotEmpty(steps);
    }
}
