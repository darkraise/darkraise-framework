using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Editor.Canvas;
using Darkraise.Imaging.Editor.Testing.Fakes;
using Darkraise.Imaging.Editor.Tools;
using Darkraise.Imaging.Ops.Paint;
using Darkraise.Imaging.Primitives;
using Darkraise.Win32UI.Controls;
using Xunit;

namespace Darkraise.Imaging.Editor.Tests.Tools;

/// <summary>
/// FR-TOOL-07: "Clone stamp with Alt-click source set, aligned and non-aligned modes, and
/// sample-all-layers."
///
/// <para>
/// <b>The engine half was already complete and it told us how to drive it.</b> <c>CloneOptions</c>
/// carries a mutable aligned-offset cache, and its own comment explains why the APP must own the
/// lifetime: one <c>IInteractiveSession</c> is one stroke, so a per-stroke applier cannot hold state
/// across strokes. The app is instructed to create ONE <c>CloneOptions</c> on Alt-click and pass that
/// same instance into every later stroke until the next Alt-click. A fresh instance per stroke would
/// break aligned mode silently — the strokes would each look right and the offset would reset — which
/// is exactly this row's first acceptance clause, so it is the first thing pinned below.
/// </para>
/// </summary>
public sealed class CloneToolControllerTests
{
    private static CanvasPointerEvent At(double x, double y, KeyModifiers mods = KeyModifiers.None) =>
        new(new PointD(x, y), new PointD(x, y), PointerButton.Left, mods, 1);

    private static CanvasPointerEvent AltAt(double x, double y) => At(x, y, KeyModifiers.Alt);

    private static (CloneToolController Tool, RecordingPaintPort Port, List<string> Reports) New(
        bool aligned = true,
        bool sampleAllLayers = false,
        LayerId? target = null,
        BrushToolKind kind = BrushToolKind.CloneStamp
    )
    {
        var port = new RecordingPaintPort();
        var reports = new List<string>();
        var options = new CloneOptionsViewModel { Aligned = aligned, SampleAllLayers = sampleAllLayers };
        var tool = new CloneToolController(ToolId.Clone, options, reports.Add, kind);
        tool.Activate(
            new ToolContext(
                () => new CanvasViewState(1.0, new PointD(0, 0)),
                _ => { },
                new ToolColorState(),
                () => port,
                () => target ?? new LayerId(3)
            )
        );
        return (tool, port, reports);
    }

    private static void Stroke(CloneToolController tool, double x, double y)
    {
        tool.PointerDown(At(x, y));
        tool.PointerMove(At(x + 5, y));
        tool.PointerUp(At(x + 5, y));
    }

    [Fact]
    public void AltHeldMidStroke_DoesNotShowTheSourcePicker()
    {
        var (tool, port, _) = New();
        var view = new CanvasViewState(1.0, new PointD(0, 0));
        tool.PointerDown(AltAt(40, 60));
        tool.PointerUp(AltAt(40, 60));
        Assert.Equal(ToolCursors.SourcePick, tool.CursorFor(KeyModifiers.Alt, view, 1.0));

        tool.PointerDown(At(10, 10));

        Assert.Equal(1, port.BeginCalls);
        Assert.Equal(ToolCursors.Cross, tool.CursorFor(KeyModifiers.Alt, view, 1.0));
    }

    // ── The source pin ────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void AltClickPinsTheSource_AndPaintsNothing()
    {
        var (tool, port, reports) = New();

        tool.PointerDown(AltAt(40, 60));
        tool.PointerUp(AltAt(40, 60));

        Assert.Equal(0, port.BeginCalls); // an Alt-click sets the source; it does not draw
        Assert.Empty(reports);
    }

    /// <summary>
    /// Cloning from nowhere is the one thing the tool must refuse. Photoshop says the same, and without
    /// this the first stroke would sample from the origin — a plausible-looking smear from the corner of
    /// the picture.
    /// </summary>
    [Fact]
    public void PaintingBeforeAnySourceIsPinned_RefusesAndStartsNoStroke()
    {
        var (tool, port, reports) = New();

        Stroke(tool, 10, 10);

        Assert.Equal(0, port.BeginCalls);
        Assert.Equal(CloneToolController.NoSource, Assert.Single(reports));
    }

    // ── The acceptance clauses ────────────────────────────────────────────────────────────────────

    /// <summary>
    /// "Aligned mode keeps the source offset across strokes." Pinned through the INSTANCE the port was
    /// handed, because that is the mechanism: the engine caches the resolved offset on the CloneOptions
    /// it is given, so the same instance arriving on stroke two is what makes the offset persist. A
    /// controller that rebuilt the options each stroke would pass this test's sibling assertions and
    /// fail the person.
    /// </summary>
    [Fact]
    public void Aligned_PassesTheSameCloneOptionsInstanceToEveryStrokeOfTheGesture()
    {
        var (tool, port, _) = New(aligned: true);
        tool.PointerDown(AltAt(40, 60));
        tool.PointerUp(AltAt(40, 60));

        Stroke(tool, 10, 10);
        var first = port.LastSpec!.CloneOptions;
        Stroke(tool, 200, 200);
        var second = port.LastSpec!.CloneOptions;

        Assert.NotNull(first);
        Assert.Same(first, second);
        Assert.True(first!.Aligned);
        Assert.Equal(new PointD(40, 60), first.SourcePoint);
    }

    /// <summary>
    /// "Non-aligned restarts at the source." Same instance sharing would be harmless for the engine —
    /// non-aligned never reads the cache — but the controller must still not invent a new source point,
    /// so what is pinned here is that every stroke keeps naming the pinned point.
    /// </summary>
    [Fact]
    public void NonAligned_KeepsTheSourcePointAndSaysItIsNotAligned()
    {
        var (tool, port, _) = New(aligned: false);
        tool.PointerDown(AltAt(40, 60));
        tool.PointerUp(AltAt(40, 60));

        Stroke(tool, 10, 10);
        Stroke(tool, 200, 200);

        Assert.False(port.LastSpec!.CloneOptions!.Aligned);
        Assert.Equal(new PointD(40, 60), port.LastSpec.CloneOptions.SourcePoint);
    }

    /// <summary>
    /// A second Alt-click is a NEW gesture, so it must not inherit the first one's aligned offset. The
    /// engine has no way to reset that cache, which is why the app has to hand it a fresh instance.
    /// </summary>
    [Fact]
    public void ASecondAltClick_StartsAFreshGesture()
    {
        var (tool, port, _) = New(aligned: true);
        tool.PointerDown(AltAt(40, 60));
        tool.PointerUp(AltAt(40, 60));
        Stroke(tool, 10, 10);
        var first = port.LastSpec!.CloneOptions;

        tool.PointerDown(AltAt(300, 300));
        tool.PointerUp(AltAt(300, 300));
        Stroke(tool, 10, 10);
        var second = port.LastSpec!.CloneOptions;

        Assert.NotSame(first, second);
        Assert.Equal(new PointD(300, 300), second!.SourcePoint);
    }

    /// <summary>
    /// "Sampling the composite clones onto an empty retouch layer." Null is how the engine says
    /// "read the composite" (<c>CloneApplier</c> falls back to <c>CloneSourceReader.FromComposite</c>
    /// when <c>SourceLayer</c> is null), so what the app owes is the null — the engine suite's own
    /// CloneStampTests already prove what it does with one.
    /// </summary>
    [Theory]
    [InlineData(true, null)]
    [InlineData(false, 3u)]
    public void SampleAllLayers_DecidesWhetherASourceLayerIsNamed(bool sampleAll, uint? expected)
    {
        var (tool, port, _) = New(sampleAllLayers: sampleAll, target: new LayerId(3));
        tool.PointerDown(AltAt(40, 60));
        tool.PointerUp(AltAt(40, 60));

        Stroke(tool, 10, 10);

        Assert.Equal(expected is { } id ? new LayerId(id) : null, port.LastSpec!.CloneOptions!.SourceLayer);
    }

    [Fact]
    public void TheStrokeIsACloneStampStroke()
    {
        var (tool, port, _) = New();
        tool.PointerDown(AltAt(40, 60));
        tool.PointerUp(AltAt(40, 60));

        Stroke(tool, 10, 10);

        Assert.Equal(BrushToolKind.CloneStamp, port.LastSpec!.Tool);
    }

    [Fact]
    public void TheNoSourceHint_NamesASourcePoint_ForBothTools()
    {
        Assert.Equal("Alt-click to set a source point first.", CloneToolController.NoSource);
    }

    [Fact]
    public void AHealingBrushController_SendsHealingBrushStrokes_WithTheSameGesture()
    {
        var (tool, port, _) = New(kind: BrushToolKind.HealingBrush);

        tool.PointerDown(AltAt(40, 60));
        tool.PointerUp(AltAt(40, 60));
        Stroke(tool, 10, 10);
        var first = port.LastSpec!.CloneOptions;
        Stroke(tool, 30, 10);

        Assert.Equal(BrushToolKind.HealingBrush, tool.Kind);
        Assert.Equal(BrushToolKind.HealingBrush, port.LastSpec!.Tool);
        Assert.Same(first, port.LastSpec!.CloneOptions); // one gesture, one CloneOptions, as for the clone
    }

    [Fact]
    public void AControllerForAToolThatTakesNoSource_IsRefused()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            new CloneToolController(ToolId.Clone, new CloneOptionsViewModel(), null, BrushToolKind.Brush)
        );
    }

    // ── Ending a stroke ───────────────────────────────────────────────────────────────────────────

    private static readonly KeyChord Escape = new(0x1B, false, false, false); // VK_ESCAPE

    private static (CloneToolController Tool, RecordingPaintPort Port) Pinned()
    {
        var (tool, port, _) = New();
        tool.PointerDown(AltAt(40, 60));
        tool.PointerUp(AltAt(40, 60));
        return (tool, port);
    }

    /// <summary>
    /// A commit releases nothing on its own: the stroke's baseline pin, its preview tiles and its private
    /// source compositor are freed only when the handle is disposed.
    /// </summary>
    [Fact]
    public void ACommittedStroke_IsDisposed()
    {
        var (tool, port) = Pinned();

        Stroke(tool, 10, 10);

        Assert.Equal(1, port.Handle.Disposals);
    }

    [Fact]
    public void AStrokeStillCommitting_IsDisposedOnlyOnceItsCommitFinishes()
    {
        var (tool, port) = Pinned();
        var gate = new TaskCompletionSource<object?>();

        tool.PointerDown(At(10, 10));
        port.Handle.CommitGate = gate;
        tool.PointerUp(At(15, 10));
        int whileCommitting = port.Handle.Disposals;
        gate.SetResult(null);

        Assert.Equal((0, 1), (whileCommitting, port.Handle.Disposals));
    }

    [Fact]
    public void AFaultedCommit_IsStillDisposed()
    {
        var (tool, port) = Pinned();

        tool.PointerDown(At(10, 10));
        port.Handle.CommitFault = new InvalidOperationException("disk full");
        tool.PointerUp(At(15, 10));

        Assert.Equal(1, port.Handle.Disposals);
    }

    [Fact]
    public void EscapeMidStroke_CancelsAndDisposesIt()
    {
        var (tool, port) = Pinned();

        tool.PointerDown(At(10, 10));
        bool handled = tool.HandleKey(Escape);

        Assert.True(handled);
        Assert.Equal((1, 1), (port.Handle.Cancels, port.Handle.Disposals));
    }

    [Fact]
    public void AfterEscape_ReleasingTheButtonCommitsNothing()
    {
        var (tool, port) = Pinned();

        tool.PointerDown(At(10, 10));
        tool.HandleKey(Escape);
        tool.PointerUp(At(15, 10));

        Assert.Equal(0, port.Handle.Commits);
    }

    [Fact]
    public void EscapeWithNoStroke_IsNotHandled()
    {
        var (tool, _) = Pinned();

        Assert.False(tool.HandleKey(Escape));
    }

    [Fact]
    public void DeactivatingMidStroke_DisposesTheStroke()
    {
        var (tool, port) = Pinned();

        tool.PointerDown(At(10, 10));
        tool.Deactivate();

        Assert.Equal(1, port.Handle.Disposals);
    }

    // ── The source marker ─────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// Nothing to point at before a source is pinned.
    /// </summary>
    [Fact]
    public void NoSourceMarkerUntilSomethingIsPinned()
    {
        var (tool, _, _) = New();

        Assert.Null(tool.SourceMarkerFor(new CanvasViewState(1.0, new PointD(0, 0)), 1.0));
    }

    /// <summary>
    /// Between strokes the marker sits on the pin itself, which is where the next stroke would sample
    /// from in both modes — non-aligned always restarts there, and aligned has not yet resolved an
    /// offset.
    /// </summary>
    [Fact]
    public void BeforeTheFirstStroke_TheMarkerSitsOnThePin()
    {
        var (tool, _, _) = New();
        tool.PointerDown(AltAt(40, 60));
        tool.PointerUp(AltAt(40, 60));

        Assert.Equal(new PointD(40, 60), tool.SourceMarkerFor(new CanvasViewState(1.0, new PointD(0, 0)), 1.0));
    }

    /// <summary>
    /// During a stroke the marker tracks the pointer, displaced by the same offset the engine resolves:
    /// <c>SourcePoint − firstDab</c>. This mirrors <c>CloneApplier.ResolveOffset</c> deliberately and
    /// must not drift from it, or the crosshair would point somewhere the engine is not sampling.
    /// </summary>
    [Fact]
    public void DuringAStroke_TheMarkerTracksThePointerByTheEnginesOwnOffset()
    {
        var (tool, _, _) = New();
        tool.PointerDown(AltAt(40, 60));
        tool.PointerUp(AltAt(40, 60));

        tool.PointerDown(At(10, 10)); // offset = (40,60) - (10,10) = (30,50)
        tool.PointerMove(At(25, 30));

        Assert.Equal(new PointD(55, 80), tool.SourceMarkerFor(new CanvasViewState(1.0, new PointD(0, 0)), 1.0));
    }

    /// <summary>
    /// The two modes diverge once a stroke has ended, which is the visible half of "aligned keeps the
    /// offset": aligned goes on tracking the pointer, non-aligned returns to the pin because that is
    /// where its next stroke will start.
    /// </summary>
    [Theory]
    [InlineData(true, 130.0, 150.0)]
    [InlineData(false, 40.0, 60.0)]
    public void AfterAStroke_TheMarkerFollowsTheModesOwnRule(bool aligned, double x, double y)
    {
        var (tool, _, _) = New(aligned: aligned);
        tool.PointerDown(AltAt(40, 60));
        tool.PointerUp(AltAt(40, 60));
        Stroke(tool, 10, 10); // offset = (30,50)

        tool.PointerMove(At(100, 100)); // hovering, no button down

        Assert.Equal(new PointD(x, y), tool.SourceMarkerFor(new CanvasViewState(1.0, new PointD(0, 0)), 1.0));
    }
}
