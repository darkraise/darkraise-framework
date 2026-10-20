using Darkraise.Imaging.Editor.Canvas;
using Darkraise.Imaging.Editor.Ports;
using Darkraise.Imaging.Editor.Testing.Fakes;
using Darkraise.Imaging.Primitives;
using Xunit;

namespace Darkraise.Imaging.Editor.Tests.Canvas;

/// <summary>Spec §6.5's before-frame capture, driven frame by frame against the develop port's fake.</summary>
public sealed class CompareCaptureTests
{
    private static readonly SizeI Frame = new(2, 2);

    // Two rows of three pixels (stride 12) for a frame two pixels wide: the third pixel of each row is padding
    // the cache must not copy. Every byte of pixel (x, y) holds y * 10 + x.
    private static byte[] Rows()
    {
        var pixels = new byte[24];
        for (int y = 0; y < 2; y++)
        for (int x = 0; x < 3; x++)
        for (int c = 0; c < 4; c++)
            pixels[(y * 12) + (x * 4) + c] = (byte)((y * 10) + x);
        return pixels;
    }

    private static FakeFramePayload Exact() => new(Rows(), 12, new RectI(0, 0, 2, 2));

    private static FakeFramePayload Preview() => new(Rows(), 12, new RectI(0, 0, 2, 2), preview: true);

    private static FakeFramePayload Partial() => new(Rows(), 12, new RectI(0, 0, 1, 2));

    [Fact]
    public async Task EnablingWaitsOutTheDebounce_ThenHoldsPreviewsAndAsksForBefore()
    {
        using var h = new Harness();

        h.Capture.Enabled = true;

        Assert.Equal(CompareCapturePhase.Waiting, h.Capture.Phase);
        Assert.Equal(DevelopCompareMode.Off, h.Port.CompareMode);
        Assert.Empty(h.Comparing);

        await h.ElapseAsync();

        Assert.Equal([true], h.Comparing);
        Assert.Equal(DevelopCompareMode.Before, h.Port.CompareMode);
        Assert.Equal(CompareCapturePhase.Capturing, h.Capture.Phase);
        Assert.True(h.Capture.OwnsCompare);
        Assert.Equal(1, h.FullFrames);
    }

    [Fact]
    public async Task OnlyTheFirstExactFullFrameIsKept_AndNothingIsPresentedMeanwhile()
    {
        using var h = new Harness();
        await h.StartCaptureAsync();

        Assert.True(h.Capture.Withhold(Preview(), Frame, null));
        Assert.True(h.Capture.Withhold(Partial(), Frame, null));
        Assert.False(h.Capture.HasFrame);

        var view = new CanvasViewState(1.0, new PointD(3, 4));
        Assert.True(h.Capture.Withhold(Exact(), Frame, view));
        await h.Capture.DrainForTest();

        Assert.True(h.Capture.HasFrame);
        Assert.True(h.Capture.IsCurrent);
        Assert.Equal(1, h.Capture.Revision);
        Assert.Same(view, h.Capture.View);
        Assert.Equal(Frame, h.Capture.FrameSize);
        Assert.Equal(8, h.Capture.Stride);
        Assert.Equal(new byte[] { 0, 0, 0, 0, 1, 1, 1, 1, 10, 10, 10, 10, 11, 11, 11, 11 }, h.Capture.Pixels.ToArray());
        Assert.Equal(DevelopCompareMode.Off, h.Port.CompareMode);
        Assert.Equal([true, false], h.Comparing);
        Assert.Equal(CompareCapturePhase.Resuming, h.Capture.Phase);
    }

    [Fact]
    public async Task PresentingResumesWithTheNextExactFullFrame()
    {
        using var h = new Harness();
        await h.StartCaptureAsync();
        h.Capture.Withhold(Exact(), Frame, null);
        await h.Capture.DrainForTest();

        Assert.True(h.Capture.Withhold(Preview(), Frame, null));
        Assert.False(h.Capture.Withhold(Exact(), Frame, null));

        Assert.Equal(CompareCapturePhase.Idle, h.Capture.Phase);
        Assert.False(h.Capture.OwnsCompare);
        Assert.Equal(2, h.FullFrames);
        Assert.False(h.Capture.Withhold(Preview(), Frame, null));
    }

    [Fact]
    public async Task AViewChangeDuringACapture_RearmsItFromStepTwo()
    {
        using var h = new Harness();
        await h.StartCaptureAsync();

        h.Capture.Invalidate();
        await h.Capture.DrainForTest();

        Assert.Equal(CompareCapturePhase.Capturing, h.Capture.Phase);
        Assert.Equal([true, true], h.Comparing);
        Assert.Equal(2, h.FullFrames);
        Assert.Equal(1, h.Port.CompareChangeCount);
        Assert.Equal(1, h.DebouncesStarted);
    }

    [Fact]
    public async Task AViewChangeAfterACapture_DimsTheCache_AndRecapturesAfterTheDebounce()
    {
        using var h = new Harness();
        await h.StartCaptureAsync();
        h.Capture.Withhold(Exact(), Frame, null);
        await h.Capture.DrainForTest();
        h.Capture.Withhold(Exact(), Frame, null);
        int changes = h.Changes;

        h.Capture.Invalidate();

        Assert.False(h.Capture.IsCurrent);
        Assert.True(h.Capture.HasFrame);
        Assert.Equal(changes + 1, h.Changes);
        Assert.Equal(CompareCapturePhase.Waiting, h.Capture.Phase);

        await h.ElapseAsync();

        Assert.Equal(CompareCapturePhase.Capturing, h.Capture.Phase);
    }

    [Fact]
    public async Task ChangesInsideTheDebounce_RestartIt()
    {
        using var h = new Harness();

        h.Capture.Enabled = true;
        h.Capture.Invalidate();
        h.Capture.Invalidate();

        Assert.Equal(3, h.DebouncesStarted);
        Assert.Equal(DevelopCompareMode.Off, h.Port.CompareMode);

        await h.ElapseAsync();

        Assert.Equal(DevelopCompareMode.Before, h.Port.CompareMode);
    }

    [Fact]
    public async Task ThePersonsOwnBefore_BlocksACapture()
    {
        using var h = new Harness();
        await h.Port.SetCompareAsync(DevelopCompareMode.Before);

        h.Capture.Enabled = true;
        await h.ElapseAsync();

        Assert.Equal(CompareCapturePhase.Idle, h.Capture.Phase);
        Assert.Empty(h.Comparing);
        Assert.False(h.Capture.OwnsCompare);
    }

    [Fact]
    public async Task HoldStopsCaptures_UntilReleased()
    {
        using var h = new Harness();

        h.Capture.Hold(true);
        h.Capture.Enabled = true;

        Assert.Equal(CompareCapturePhase.Idle, h.Capture.Phase);
        Assert.Equal(0, h.DebouncesStarted);

        h.Capture.Hold(false);
        Assert.Equal(CompareCapturePhase.Waiting, h.Capture.Phase);

        await h.ElapseAsync();
        Assert.Equal(CompareCapturePhase.Capturing, h.Capture.Phase);
    }

    [Fact]
    public async Task Settle_EndsACapture_AndCompletesOnceTheSessionIsOff()
    {
        using var h = new Harness();
        await h.StartCaptureAsync();
        h.Port.HoldCompare = true;

        var settled = h.Capture.SettleAsync();

        Assert.False(settled.IsCompleted);
        Assert.Equal(DevelopCompareMode.Before, h.Port.CompareMode);

        h.Port.CompleteCompare();
        await settled;

        Assert.Equal(DevelopCompareMode.Off, h.Port.CompareMode);
        Assert.Equal([true, false], h.Comparing);
        Assert.False(h.Capture.HasFrame);
    }

    [Fact]
    public async Task Settle_WithNothingInFlight_CompletesAtOnce()
    {
        using var h = new Harness();
        h.Capture.Enabled = true;

        var settled = h.Capture.SettleAsync();

        Assert.True(settled.IsCompleted);
        Assert.Equal(CompareCapturePhase.Idle, h.Capture.Phase);
        await settled;
    }

    [Fact]
    public async Task DisablingMidCapture_TurnsCompareOff()
    {
        using var h = new Harness();
        await h.StartCaptureAsync();

        h.Capture.Enabled = false;
        await h.Capture.DrainForTest();

        Assert.Equal(DevelopCompareMode.Off, h.Port.CompareMode);
        Assert.Equal([true, false], h.Comparing);
    }

    [Fact]
    public async Task DisablingAfterACapture_ReleasesTheKeptFrame_AndTheNextEnableCapturesAFreshOne()
    {
        using var h = new Harness();
        await h.StartCaptureAsync();
        h.Capture.Withhold(Exact(), Frame, new CanvasViewState(1.0, new PointD(3, 4)));
        await h.Capture.DrainForTest();
        h.Capture.Withhold(Exact(), Frame, null);
        Assert.True(h.Capture.HasFrame);

        h.Capture.Enabled = false;

        Assert.False(h.Capture.HasFrame);
        Assert.True(h.Capture.Pixels.IsEmpty);
        Assert.Equal(0, h.Capture.Stride);
        Assert.Null(h.Capture.View);

        h.Capture.Enabled = true;
        await h.ElapseAsync();
        Assert.True(h.Capture.Withhold(Exact(), Frame, null));
        await h.Capture.DrainForTest();

        Assert.True(h.Capture.HasFrame);
        Assert.Equal(2, h.Capture.Revision);
    }

    [Fact]
    public async Task DisposingReleasesTheKeptFrame()
    {
        var h = new Harness();
        await h.StartCaptureAsync();
        h.Capture.Withhold(Exact(), Frame, null);
        await h.Capture.DrainForTest();
        Assert.True(h.Capture.HasFrame);

        h.Capture.Dispose();

        Assert.False(h.Capture.HasFrame);
        Assert.True(h.Capture.Pixels.IsEmpty);
    }

    [Fact]
    public async Task DisposingMidCapture_PutsTheSessionBackOnOff()
    {
        var h = new Harness();
        await h.StartCaptureAsync();

        h.Capture.Dispose();

        Assert.Equal(DevelopCompareMode.Off, h.Port.CompareMode);
        Assert.Equal(CompareCapturePhase.Idle, h.Capture.Phase);
    }

    [Fact]
    public async Task AHoldWhileBeforeIsPending_EndsOnOff()
    {
        using var h = new Harness();
        h.Port.HoldCompare = true;
        h.Capture.Enabled = true;
        h.Fire();
        Assert.Equal(CompareCapturePhase.Entering, h.Capture.Phase);

        h.Capture.Hold(true);
        h.Port.HoldCompare = false;
        h.Port.CompleteCompare();
        await h.Capture.DrainForTest();

        Assert.Equal(DevelopCompareMode.Off, h.Port.CompareMode);
        Assert.Equal([true, false], h.Comparing);
    }

    [Fact]
    public async Task DisablingWhileBeforeIsPending_EndsOnOff()
    {
        using var h = new Harness();
        h.Port.HoldCompare = true;
        h.Capture.Enabled = true;
        h.Fire();
        Assert.Equal(CompareCapturePhase.Entering, h.Capture.Phase);

        h.Capture.Enabled = false;
        h.Port.HoldCompare = false;
        h.Port.CompleteCompare();
        await h.Capture.DrainForTest();

        Assert.Equal(DevelopCompareMode.Off, h.Port.CompareMode);
        Assert.Equal([true, false], h.Comparing);
    }

    [Fact]
    public async Task ASettleWhileBeforeIsPending_EndsOnOff()
    {
        using var h = new Harness();
        h.Port.HoldCompare = true;
        h.Capture.Enabled = true;
        h.Fire();
        Assert.Equal(CompareCapturePhase.Entering, h.Capture.Phase);

        var settled = h.Capture.SettleAsync();
        h.Port.HoldCompare = false;
        h.Port.CompleteCompare();
        await settled;

        Assert.Equal(DevelopCompareMode.Off, h.Port.CompareMode);
        Assert.Equal([true, false], h.Comparing);
    }

    [Fact]
    public async Task DisposingWhileBeforeIsPending_EndsOnOff()
    {
        var h = new Harness();
        h.Port.HoldCompare = true;
        h.Capture.Enabled = true;
        h.Fire();
        Assert.Equal(CompareCapturePhase.Entering, h.Capture.Phase);

        h.Capture.Dispose();
        h.Port.HoldCompare = false;
        h.Port.CompleteCompare();
        await h.Capture.DrainForTest();

        Assert.Equal(DevelopCompareMode.Off, h.Port.CompareMode);
    }

    [Fact]
    public async Task ARefusedBefore_IsReported_AndNothingIsWithheld()
    {
        using var h = new Harness(_ => Task.FromException(new InvalidOperationException("refused")));

        h.Capture.Enabled = true;
        await h.ElapseAsync();

        Assert.Equal("refused", Assert.Single(h.Errors).Message);
        Assert.Equal(CompareCapturePhase.Idle, h.Capture.Phase);
        Assert.Equal([true, false], h.Comparing);
        Assert.False(h.Capture.Withhold(Exact(), Frame, null));
    }

    [Fact]
    public async Task WhenTheSessionLeavesBeforeUnderTheCapture_TheFrameIsPresentedNotKept()
    {
        using var h = new Harness();
        await h.StartCaptureAsync();
        await h.Port.SetCompareAsync(DevelopCompareMode.Off);

        Assert.False(h.Capture.Withhold(Exact(), Frame, null));

        Assert.False(h.Capture.HasFrame);
        Assert.Equal([true, false], h.Comparing);
        Assert.Equal(CompareCapturePhase.Waiting, h.Capture.Phase);
    }

    [Fact]
    public async Task AParameterChange_RearmsOnlyACaptureInFlight()
    {
        using var h = new Harness();

        h.Capture.ParametersChanged();
        Assert.Equal(CompareCapturePhase.Idle, h.Capture.Phase);

        await h.StartCaptureAsync();
        h.Capture.ParametersChanged();
        await h.Capture.DrainForTest();

        Assert.Equal(CompareCapturePhase.Capturing, h.Capture.Phase);
        Assert.Equal(2, h.FullFrames);
    }

    [Fact]
    public async Task EnablingTwice_StartsOneDebounce()
    {
        using var h = new Harness();

        h.Capture.Enabled = true;
        h.Capture.Enabled = true;
        await h.ElapseAsync();

        Assert.Equal(1, h.DebouncesStarted);
        Assert.Equal([true], h.Comparing);
    }

    [Fact]
    public async Task FramesArePresented_WhileWaitingAndWhileIdle()
    {
        using var h = new Harness();
        Assert.False(h.Capture.Withhold(Exact(), Frame, null));

        h.Capture.Enabled = true;

        Assert.Equal(CompareCapturePhase.Waiting, h.Capture.Phase);
        Assert.False(h.Capture.Withhold(Exact(), Frame, null));
        Assert.False(h.Capture.HasFrame);
        await h.ElapseAsync();
    }

    [Fact]
    public async Task FramesAreWithheld_WhileEntering_AndWhileLeaving()
    {
        using var h = new Harness();
        h.Port.HoldCompare = true;
        h.Capture.Enabled = true;
        h.Fire();

        Assert.Equal(CompareCapturePhase.Entering, h.Capture.Phase);
        Assert.True(h.Capture.Withhold(Exact(), Frame, null));
        Assert.False(h.Capture.HasFrame);

        h.Port.CompleteCompare();
        await h.Capture.DrainForTest();
        Assert.Equal(CompareCapturePhase.Capturing, h.Capture.Phase);

        h.Port.HoldCompare = true;
        h.Capture.Hold(true);

        Assert.Equal(CompareCapturePhase.Leaving, h.Capture.Phase);
        Assert.True(h.Capture.Withhold(Exact(), Frame, null));
        Assert.True(h.Capture.OwnsCompare);

        h.Port.CompleteCompare();
        await h.Capture.DrainForTest();
    }

    [Fact]
    public async Task HoldWhileWaiting_CancelsTheDebounce()
    {
        using var h = new Harness();
        h.Capture.Enabled = true;

        h.Capture.Hold(true);
        await h.Capture.DrainForTest();

        Assert.Equal(CompareCapturePhase.Idle, h.Capture.Phase);
        Assert.Equal(DevelopCompareMode.Off, h.Port.CompareMode);
        Assert.Empty(h.Comparing);
    }

    [Fact]
    public async Task HoldDuringACapture_EndsIt_AndReleasingRecapturesOncePresentingResumed()
    {
        using var h = new Harness();
        await h.StartCaptureAsync();

        h.Capture.Hold(true);
        await h.Capture.DrainForTest();

        Assert.Equal(CompareCapturePhase.Resuming, h.Capture.Phase);
        Assert.Equal(DevelopCompareMode.Off, h.Port.CompareMode);
        Assert.Equal([true, false], h.Comparing);
        Assert.False(h.Capture.HasFrame);

        h.Capture.Hold(false);
        Assert.Equal(CompareCapturePhase.Resuming, h.Capture.Phase);

        Assert.False(h.Capture.Withhold(Exact(), Frame, null));

        Assert.Equal(CompareCapturePhase.Waiting, h.Capture.Phase);
        await h.ElapseAsync();
        Assert.Equal(CompareCapturePhase.Capturing, h.Capture.Phase);
    }

    [Fact]
    public async Task ReleasingAHold_WithACurrentCache_DoesNotRecapture()
    {
        using var h = new Harness();
        await h.StartCaptureAsync();
        h.Capture.Withhold(Exact(), Frame, null);
        await h.Capture.DrainForTest();
        h.Capture.Withhold(Exact(), Frame, null);
        h.Capture.Hold(true);

        h.Capture.Hold(false);

        Assert.True(h.Capture.IsCurrent);
        Assert.Equal(CompareCapturePhase.Idle, h.Capture.Phase);
    }

    [Fact]
    public async Task AViewChangeWhilePresentingResumes_RecapturesAfterTheNextExactFrame()
    {
        using var h = new Harness();
        await h.StartCaptureAsync();
        h.Capture.Withhold(Exact(), Frame, null);
        await h.Capture.DrainForTest();
        Assert.Equal(CompareCapturePhase.Resuming, h.Capture.Phase);

        h.Capture.Invalidate();

        Assert.Equal(CompareCapturePhase.Resuming, h.Capture.Phase);
        Assert.Equal(1, h.DebouncesStarted);

        Assert.False(h.Capture.Withhold(Exact(), Frame, null));

        Assert.Equal(CompareCapturePhase.Waiting, h.Capture.Phase);
        Assert.Equal(2, h.DebouncesStarted);
    }

    [Fact]
    public async Task ASecondKeptFrame_ReplacesThePixels_AndAdvancesTheRevision()
    {
        using var h = new Harness();
        await h.StartCaptureAsync();
        h.Capture.Withhold(Exact(), Frame, null);
        await h.Capture.DrainForTest();
        h.Capture.Withhold(Exact(), Frame, null);
        h.Capture.Invalidate();
        await h.ElapseAsync();
        var second = Rows();
        for (int i = 0; i < second.Length; i++)
            second[i] = (byte)(second[i] + 100);

        h.Capture.Withhold(new FakeFramePayload(second, 12, new RectI(0, 0, 2, 2)), Frame, null);

        Assert.Equal(2, h.Capture.Revision);
        Assert.Equal(100, h.Capture.Pixels[0]);
        Assert.Equal(111, h.Capture.Pixels[^1]);
    }

    [Fact]
    public async Task ARefusedOff_IsReported_AndThePhaseRecovers()
    {
        var calls = 0;
        Harness h = null!;
        h = new Harness(mode =>
            ++calls == 2 ? Task.FromException(new InvalidOperationException("no off")) : h.Port.SetCompareAsync(mode)
        );
        using var guard = h;
        await h.StartCaptureAsync();

        h.Capture.Withhold(Exact(), Frame, null);
        await h.Capture.DrainForTest();

        Assert.Equal("no off", Assert.Single(h.Errors).Message);
        Assert.Equal(CompareCapturePhase.Idle, h.Capture.Phase);
        Assert.Equal([true, false], h.Comparing);
    }

    [Fact]
    public async Task ADisposedCapture_IgnoresEveryCall()
    {
        var h = new Harness();
        h.Capture.Dispose();

        h.Capture.Enabled = true;
        h.Capture.Invalidate();
        h.Capture.ParametersChanged();
        h.Capture.Hold(true);

        Assert.False(h.Capture.Enabled);
        Assert.Equal(CompareCapturePhase.Idle, h.Capture.Phase);
        Assert.Equal(0, h.DebouncesStarted);
        Assert.False(h.Capture.Withhold(Exact(), Frame, null));
        await h.Capture.SettleAsync();
        h.Capture.Dispose();
    }

    [Fact]
    public async Task ACaptureDisposedMidCapture_PresentsTheNextFrame_AndKeepsNothing()
    {
        using var h = new Harness();
        await h.StartCaptureAsync();
        h.Port.HoldCompare = true;

        h.Capture.Dispose();

        Assert.Equal(DevelopCompareMode.Before, h.Port.CompareMode);
        Assert.False(h.Capture.Withhold(Exact(), Frame, null));
        Assert.False(h.Capture.HasFrame);
        Assert.Equal(0, h.Capture.Revision);

        h.Port.CompleteCompare();
        await h.Capture.DrainForTest();
        Assert.Equal(DevelopCompareMode.Off, h.Port.CompareMode);
    }

    [Fact]
    public async Task DisposingWhileWaiting_NeverCaptures()
    {
        var h = new Harness();
        h.Capture.Enabled = true;

        h.Capture.Dispose();
        await h.Capture.DrainForTest();

        Assert.Equal(CompareCapturePhase.Idle, h.Capture.Phase);
        Assert.Empty(h.Comparing);
        Assert.Equal(DevelopCompareMode.Off, h.Port.CompareMode);
    }

    [Fact]
    public async Task ASettleDuringLeaving_JoinsTheLeaveInFlight()
    {
        using var h = new Harness();
        await h.StartCaptureAsync();
        h.Port.HoldCompare = true;
        h.Capture.Hold(true);
        Assert.Equal(CompareCapturePhase.Leaving, h.Capture.Phase);

        var settled = h.Capture.SettleAsync();

        Assert.False(settled.IsCompleted);
        h.Port.CompleteCompare();
        await settled;
        Assert.Equal(DevelopCompareMode.Off, h.Port.CompareMode);
    }

    [Fact]
    public async Task SettleDuringWaiting_CancelsTheDebounce()
    {
        using var h = new Harness();
        h.Capture.Enabled = true;

        await h.Capture.SettleAsync();
        await h.Capture.DrainForTest();

        Assert.Equal(CompareCapturePhase.Idle, h.Capture.Phase);
        Assert.Empty(h.Comparing);
    }

    [Fact]
    public async Task AnAlreadyStaleCache_DoesNotRepaintAgain()
    {
        using var h = new Harness();
        await h.StartCaptureAsync();
        h.Capture.Withhold(Exact(), Frame, null);
        await h.Capture.DrainForTest();
        h.Capture.Withhold(Exact(), Frame, null);
        h.Capture.Invalidate();
        int changes = h.Changes;

        h.Capture.Invalidate();

        Assert.Equal(changes, h.Changes);
        await h.ElapseAsync();
    }

    [Fact]
    public async Task ADisabledCapture_KeepsItsFrameCurrent_WhenTheViewMoves()
    {
        using var h = new Harness();
        await h.StartCaptureAsync();
        h.Capture.Withhold(Exact(), Frame, null);
        await h.Capture.DrainForTest();
        h.Capture.Withhold(Exact(), Frame, null);
        h.Capture.Enabled = false;
        int changes = h.Changes;

        h.Capture.Invalidate();

        Assert.True(h.Capture.IsCurrent);
        Assert.Equal(changes, h.Changes);
        Assert.Equal(CompareCapturePhase.Idle, h.Capture.Phase);
    }

    [Fact]
    public async Task ASupersededBeforeRequest_FinishingLate_DoesNotAdvanceTheCapture()
    {
        var pending = new List<TaskCompletionSource>();
        Harness h = null!;
        h = new Harness(mode =>
        {
            if (mode != DevelopCompareMode.Before)
                return h.Port.SetCompareAsync(mode);
            var gate = new TaskCompletionSource();
            pending.Add(gate);
            return gate.Task;
        });
        using var guard = h;
        h.Capture.Enabled = true;
        h.Fire();
        h.Capture.ParametersChanged();
        Assert.Equal(2, pending.Count);

        pending[0].SetResult();
        await Task.Yield();

        Assert.Equal(CompareCapturePhase.Entering, h.Capture.Phase);
        Assert.Equal(0, h.FullFrames);

        await h.Port.SetCompareAsync(DevelopCompareMode.Before);
        pending[1].SetResult();
        await h.Capture.DrainForTest();

        Assert.Equal(CompareCapturePhase.Capturing, h.Capture.Phase);
        Assert.Equal(1, h.FullFrames);
    }

    [Fact]
    public void AFrameIsExactAndFull_OnlyWhenRefinedAndDirtyOverTheWholeFrame()
    {
        Assert.True(CompareCapture.IsExactFull(Exact(), Frame));
        Assert.False(CompareCapture.IsExactFull(Preview(), Frame));
        Assert.False(CompareCapture.IsExactFull(Partial(), Frame));
        Assert.False(CompareCapture.IsExactFull(Exact(), new SizeI(4, 2)));
        Assert.False(CompareCapture.IsExactFull(Exact(), default));
    }

    [Fact]
    public async Task TheCompareViewIsPerDocument_SingleByDefault_AndNotifies()
    {
        await using var document = new EditorDocument(new FakeDocumentSurface(), "photo.jpg", post: a => a());
        var raised = new List<string?>();
        document.PropertyChanged += (_, e) => raised.Add(e.PropertyName);

        Assert.Equal(DevelopCompareView.Single, document.CompareView);

        document.CompareView = DevelopCompareView.SideBySide;

        Assert.Equal(DevelopCompareView.SideBySide, document.CompareView);
        Assert.Equal([nameof(EditorDocument.CompareView)], raised);
    }

    private sealed class Harness : IDisposable
    {
        private TaskCompletionSource? _debounce;

        public Harness(Func<DevelopCompareMode, Task>? setCompare = null) =>
            Capture = new CompareCapture(
                setCompare ?? (mode => Port.SetCompareAsync(mode)),
                () => Port.CompareMode,
                Comparing.Add,
                () => FullFrames++,
                () => Changes++,
                Errors.Add,
                Delay
            );

        public FakeDevelopPort Port { get; } = new();

        public CompareCapture Capture { get; }

        public List<bool> Comparing { get; } = [];

        public List<Exception> Errors { get; } = [];

        public int FullFrames { get; private set; }

        public int Changes { get; private set; }

        public int DebouncesStarted { get; private set; }

        public async Task ElapseAsync()
        {
            _debounce!.SetResult();
            await Capture.DrainForTest();
        }

        public void Fire() => _debounce!.SetResult();

        public async Task StartCaptureAsync()
        {
            Capture.Enabled = true;
            await ElapseAsync();
            Assert.Equal(CompareCapturePhase.Capturing, Capture.Phase);
        }

        public void Dispose() => Capture.Dispose();

        private Task Delay(TimeSpan span, CancellationToken ct)
        {
            Assert.Equal(CompareCapture.Debounce, span);
            DebouncesStarted++;
            var gate = new TaskCompletionSource();
            ct.Register(() => gate.TrySetCanceled(ct));
            _debounce = gate;
            return gate.Task;
        }
    }
}
