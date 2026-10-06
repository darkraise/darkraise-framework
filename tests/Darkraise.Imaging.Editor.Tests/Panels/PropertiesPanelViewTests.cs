using System.Reflection;
using Darkraise.Imaging.Editor.Controls;
using Darkraise.Imaging.Editor.Panels;
using Darkraise.Imaging.Editor.Testing.Fakes;
using Darkraise.Imaging.Adjustments;
using Darkraise.Imaging.Documents;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Theming;
using Xunit;

namespace Darkraise.Imaging.Editor.Tests.Panels;

[Collection("ThemeManager")]
public sealed class PropertiesPanelViewTests
{
    public PropertiesPanelViewTests() => ThemeInitializer.Initialize();

    private static (Panel Host, PropertiesPanelViewModel Model) Build()
    {
        var model = new PropertiesPanelViewModel(new FakeScrubPort(), new FakeHistogramPort());
        var host = new Panel();
        PropertiesPanelView.Attach(host, model);
        return (host, model);
    }

    [Fact]
    public void WithNothingSelectedItSaysSo()
    {
        var (host, _) = Build();

        Assert.Contains(
            PropertiesPanelView.LabelsForTest(host),
            l => l.Text.Contains("Select an adjustment layer")
        );
    }

    [Fact]
    public void SelectingABrightnessLayerBuildsItsTwoSliders()
    {
        var (host, model) = Build();

        model.Select(
            new LayerId(4),
            AdjustmentKind.BrightnessContrast,
            AdjustmentDefaults.For(AdjustmentKind.BrightnessContrast)
        );

        Assert.Equal(2, PropertiesPanelView.SlidersForTest(host).Count());
    }

    /// <summary>
    /// A slider's range must come from the form spec, not from the control's defaults. A slider left at
    /// 0..100 would silently refuse the negative half of brightness.
    /// </summary>
    [Fact]
    public void SlidersTakeTheirRangeFromTheFormSpec()
    {
        var (host, model) = Build();

        model.Select(
            new LayerId(4),
            AdjustmentKind.BrightnessContrast,
            AdjustmentDefaults.For(AdjustmentKind.BrightnessContrast)
        );

        var brightness = PropertiesPanelView.SlidersForTest(host).First();
        Assert.Equal(-150, brightness.Min);
        Assert.Equal(150, brightness.Max);
    }

    /// <summary>
    /// A value change with NO drag under it — which is what an arrow key on a focused slider produces.
    /// The framework <c>Slider</c> raises <c>ValueChanged</c> for arrow keys and no drag terminator at
    /// all (<c>Slider.OnKeyDown</c>), so a change that merely opened a session would leave one open
    /// that nothing ever closes: it holds the document's SINGLE interactive slot, and with it every
    /// later brush stroke, transform drag and adjustment scrub, for the rest of the document's life.
    ///
    /// <para>One nudge is also one history entry, which is the right shape for a discrete change.</para>
    ///
    /// <para><b>This test used to assert the opposite</b> — begin with no commit — under the name
    /// "DraggingASliderScrubsAndReleasingCommitsOnce". It could not have been about dragging: setting
    /// <c>Value</c> from a test leaves <see cref="Control.IsPressed"/> false, which is precisely the
    /// keyboard path. It pinned the leak as expected behaviour. A genuine drag cannot be staged from
    /// here at all, because <c>IsPressed</c>'s setter is protected internal to the framework assembly;
    /// the drag path is covered on the glass by GuiVerify's <c>adjustment-layer</c> check, which does a
    /// real <c>LeftDrag</c> on the Brightness slider.</para>
    /// </summary>
    [Fact]
    public async Task AValueChangeWithNoDragUnderIt_CommitsRatherThanLeavingTheSessionOpen()
    {
        var port = new FakeScrubPort();
        var model = new PropertiesPanelViewModel(port, new FakeHistogramPort());
        var host = new Panel();
        PropertiesPanelView.Attach(host, model);
        model.Select(
            new LayerId(4),
            AdjustmentKind.BrightnessContrast,
            AdjustmentDefaults.For(AdjustmentKind.BrightnessContrast)
        );

        var slider = PropertiesPanelView.SlidersForTest(host).First();
        slider.Value = 40;
        await Task.Yield();
        await Task.Yield();

        Assert.Equal(1, port.BeginCount);
        Assert.Equal(1, port.UpdateCount);
        Assert.Equal(1, port.CommitCount);
        Assert.False(port.SessionActive);
    }

    /// <summary>
    /// Two nudges are two entries, and — the part that matters — the second one can still open a
    /// session. A fix that committed without releasing the slot would pass the test above and wedge
    /// here on the second change.
    /// </summary>
    [Fact]
    public async Task TwoNudges_EachOpenAndCloseTheirOwnSession()
    {
        var port = new FakeScrubPort();
        var model = new PropertiesPanelViewModel(port, new FakeHistogramPort());
        var host = new Panel();
        PropertiesPanelView.Attach(host, model);
        model.Select(
            new LayerId(4),
            AdjustmentKind.BrightnessContrast,
            AdjustmentDefaults.For(AdjustmentKind.BrightnessContrast)
        );

        var slider = PropertiesPanelView.SlidersForTest(host).First();
        slider.Value = 40;
        await Task.Yield();
        await Task.Yield();
        slider.Value = 55;
        await Task.Yield();
        await Task.Yield();

        Assert.Equal(2, port.BeginCount);
        Assert.Equal(2, port.CommitCount);
        Assert.False(port.SessionActive);
    }

    [Fact]
    public void SwitchingKindsRebuildsTheForm()
    {
        var (host, model) = Build();
        model.Select(
            new LayerId(4),
            AdjustmentKind.BrightnessContrast,
            AdjustmentDefaults.For(AdjustmentKind.BrightnessContrast)
        );

        model.Select(
            new LayerId(5),
            AdjustmentKind.Vibrance,
            AdjustmentDefaults.For(AdjustmentKind.Vibrance)
        );

        Assert.Equal(2, PropertiesPanelView.SlidersForTest(host).Count());
        Assert.Contains(PropertiesPanelView.LabelsForTest(host), l => l.Text == "Vibrance");
    }

    /// <summary>
    /// Task 9's confirmed defect: Kind and Fields both no-op (Set raises nothing when the new value
    /// already equals the cached one) when the newly selected layer is a DIFFERENT one of the SAME
    /// kind, so a rebuild keyed only on those two would leave the sliders showing the PREVIOUSLY
    /// selected layer's values. Two Brightness/Contrast layers, +50 and 0 — clicking the +50 one then
    /// the 0 one must show 0, not the stale +50.
    /// </summary>
    [Fact]
    public void SelectingADifferentLayerOfTheSameKindRefreshesTheSliders()
    {
        var (host, model) = Build();
        model.Select(
            new LayerId(4),
            AdjustmentKind.BrightnessContrast,
            new BrightnessContrastParameters(50, 0)
        );

        model.Select(
            new LayerId(5),
            AdjustmentKind.BrightnessContrast,
            new BrightnessContrastParameters(0, 0)
        );

        var brightness = PropertiesPanelView.SlidersForTest(host).First();
        Assert.Equal(0, brightness.Value);
    }

    /// <summary>
    /// Fix round 2: pushing a genuinely different value into an unpressed slider fires that slider's own
    /// ValueChanged exactly as a real drag would. Left unguarded, that reaches FireScrub and opens a real
    /// interactive session on the newly selected layer that nothing ever releases — the document's one
    /// interactive slot stays held until the NEXT selection change happens to free it, which reads to a
    /// person as the whole application hanging on their next drag or transform. A same-kind reselection
    /// that changes the displayed values must open no session at all.
    /// </summary>
    [Fact]
    public void SameKindReselectionDoesNotOpenASession()
    {
        var port = new FakeScrubPort();
        var model = new PropertiesPanelViewModel(port, new FakeHistogramPort());
        var host = new Panel();
        PropertiesPanelView.Attach(host, model);
        model.Select(
            new LayerId(4),
            AdjustmentKind.BrightnessContrast,
            new BrightnessContrastParameters(50, 0)
        );

        model.Select(
            new LayerId(5),
            AdjustmentKind.BrightnessContrast,
            new BrightnessContrastParameters(0, 0)
        );

        Assert.Equal(0, port.BeginCount);
        Assert.False(port.SessionActive);
    }

    /// <summary>
    /// The important half of fix round 2: a suppression that leaks past its own write-back window would
    /// silently make the panel read-only, which is a worse bug than the session leak it fixes. A real
    /// drag step made immediately after the same-kind reselection above must still scrub normally.
    /// </summary>
    [Fact]
    public async Task AGenuineEditImmediatelyAfterASameKindReselectionStillScrubs()
    {
        var port = new FakeScrubPort();
        var model = new PropertiesPanelViewModel(port, new FakeHistogramPort());
        var host = new Panel();
        PropertiesPanelView.Attach(host, model);
        model.Select(
            new LayerId(4),
            AdjustmentKind.BrightnessContrast,
            new BrightnessContrastParameters(50, 0)
        );
        model.Select(
            new LayerId(5),
            AdjustmentKind.BrightnessContrast,
            new BrightnessContrastParameters(0, 0)
        );
        Assert.Equal(0, port.BeginCount); // sanity: the reselection itself opened nothing

        var slider = PropertiesPanelView.SlidersForTest(host).First();
        slider.BeginDragForTest(); // a real drag step: without the press this is the keyboard path
        slider.Value = 30;
        await Task.Yield();

        Assert.Equal(1, port.BeginCount);
        Assert.Equal(new LayerId(5), port.LastLayer);
        Assert.True(port.SessionActive);
    }

    /// <summary>
    /// The refresh that fixes the gap above must not fight a live drag: every accepted scrub step also
    /// changes Parameters (PropertiesPanelViewModel.ScrubToAsync writes it back), so the very act of
    /// dragging one slider must not snap it back under the person's own pointer.
    /// </summary>
    [Fact]
    public async Task DraggingASliderKeepsFollowingThePointerAcrossItsOwnParameterUpdates()
    {
        var port = new FakeScrubPort();
        var model = new PropertiesPanelViewModel(port, new FakeHistogramPort());
        var host = new Panel();
        PropertiesPanelView.Attach(host, model);
        model.Select(
            new LayerId(4),
            AdjustmentKind.BrightnessContrast,
            AdjustmentDefaults.For(AdjustmentKind.BrightnessContrast)
        );
        var slider = PropertiesPanelView.SlidersForTest(host).First();

        slider.Value = 40;
        await Task.Yield();
        slider.Value = 45;
        await Task.Yield();

        Assert.Equal(45, slider.Value);
    }

    /// <summary>
    /// Fix round 1, finding 1: the real engine's async round trip can resolve out of issue order — a
    /// LATER drag step's reply landing first, then an EARLIER step's reply landing after it — and
    /// nothing serializes AdjustmentScrubBinder's calls against each other. Before this, the earlier
    /// (stale) reply would silently win the write-back, showing a value the document does not hold.
    /// FakeScrubPort.GateUpdates holds each engine reply open so the test can release them out of
    /// order and prove the control keeps the LATER value.
    /// </summary>
    [Fact]
    public async Task AnOlderScrubReplyArrivingAfterANewerOneDoesNotOverwriteTheControl()
    {
        var port = new FakeScrubPort { GateUpdates = true };
        var model = new PropertiesPanelViewModel(port, new FakeHistogramPort());
        var host = new Panel();
        PropertiesPanelView.Attach(host, model);
        model.Select(
            new LayerId(4),
            AdjustmentKind.BrightnessContrast,
            AdjustmentDefaults.For(AdjustmentKind.BrightnessContrast)
        );
        var slider = PropertiesPanelView.SlidersForTest(host).First();

        slider.Value = 10; // drag step 1 — held open
        await Task.Yield();
        slider.Value = 50; // drag step 2 — held open
        await Task.Yield();
        Assert.Equal(2, port.PendingUpdates.Count);

        // Out of order: the NEWER step's reply lands first, then the OLDER step's reply lands late.
        port.PendingUpdates[1].Complete();
        await Task.Yield();
        port.PendingUpdates[0].Complete();
        await Task.Yield();

        Assert.Equal(50, slider.Value);
    }

    [Fact]
    public void AnInvertLayerShowsNoControlsButDoesNotSayNothingIsSelected()
    {
        var (host, model) = Build();

        model.Select(new LayerId(6), AdjustmentKind.Invert, new InvertParameters());

        Assert.Empty(PropertiesPanelView.SlidersForTest(host));
        Assert.DoesNotContain(
            PropertiesPanelView.LabelsForTest(host),
            l => l.Text.Contains("Select an adjustment layer")
        );
    }

    // ── Additional coverage beyond the brief's seed test, exercising the checkbox gesture and the
    // scrub-cancel/dispose paths that the slider events alone don't reach. ─────────────────────────

    [Fact]
    public async Task TogglingACheckboxScrubsAndReleasesAsOneGesture()
    {
        var port = new FakeScrubPort();
        var model = new PropertiesPanelViewModel(port, new FakeHistogramPort());
        var host = new Panel();
        PropertiesPanelView.Attach(host, model);
        model.Select(
            new LayerId(4),
            AdjustmentKind.HueSaturation,
            AdjustmentDefaults.For(AdjustmentKind.HueSaturation)
        );

        var colorize = PropertiesPanelView
            .CheckBoxesForTest(host)
            .Single(c => c.Name == "Colorize");
        colorize.IsChecked = true;
        await Task.Yield();

        Assert.Equal(1, port.BeginCount);
        Assert.Equal(1, port.CommitCount);
    }

    [Fact]
    public async Task EscapeCancelsWithoutCommitting()
    {
        var port = new FakeScrubPort();
        var model = new PropertiesPanelViewModel(port, new FakeHistogramPort());
        var host = new Panel();
        PropertiesPanelView.Attach(host, model);
        model.Select(
            new LayerId(4),
            AdjustmentKind.BrightnessContrast,
            AdjustmentDefaults.For(AdjustmentKind.BrightnessContrast)
        );
        var slider = PropertiesPanelView.SlidersForTest(host).First();
        slider.BeginDragForTest(); // a real drag: without the press this is the keyboard path
        slider.Value = 40;
        await Task.Yield();

        RaiseDragCancelled(slider);
        await Task.Yield();

        Assert.Equal(1, port.BeginCount);
        Assert.Equal(0, port.CommitCount);
        Assert.Equal(1, port.CancelCount);
        Assert.False(port.SessionActive);
    }

    [Fact]
    public async Task ReleasingCommitsExactlyOneHistoryEntry()
    {
        var port = new FakeScrubPort();
        var model = new PropertiesPanelViewModel(port, new FakeHistogramPort());
        var host = new Panel();
        PropertiesPanelView.Attach(host, model);
        model.Select(
            new LayerId(4),
            AdjustmentKind.BrightnessContrast,
            AdjustmentDefaults.For(AdjustmentKind.BrightnessContrast)
        );
        var slider = PropertiesPanelView.SlidersForTest(host).First();
        slider.Value = 40;
        await Task.Yield();

        RaiseDragCompleted(slider, 40);
        await Task.Yield();

        Assert.Equal(1, port.BeginCount);
        Assert.Equal(1, port.CommitCount);
        Assert.False(port.SessionActive);
    }

    /// <summary>
    /// Invokes a control's own event the way a real drag eventually would, without one — mirrors
    /// <c>ColorPanelViewTests.RaiseClick</c>'s reflection-through-the-backing-field shape for the same
    /// reason: <see cref="Slider.DragCancelled"/>/<see cref="Slider.DragCompleted"/> can only be raised
    /// from inside <c>Darkraise.Win32UI</c> (a real mouse/keyboard path this headless test has none of),
    /// and that assembly grants <c>InternalsVisibleTo</c> only to its own test project, not
    /// <c>Darkraise.Imaging.Editor.Tests</c>.
    /// </summary>
    private static void RaiseDragCancelled(Slider slider)
    {
        var field = typeof(Slider).GetField(
            nameof(Slider.DragCancelled),
            BindingFlags.NonPublic | BindingFlags.Instance
        );
        ((Action?)field!.GetValue(slider))?.Invoke();
    }

    private static void RaiseDragCompleted(Slider slider, double value)
    {
        var field = typeof(Slider).GetField(
            nameof(Slider.DragCompleted),
            BindingFlags.NonPublic | BindingFlags.Instance
        );
        ((Action<double>?)field!.GetValue(slider))?.Invoke(value);
    }

    [Fact]
    public async Task AFaultedScrubIsReportedRatherThanThrown()
    {
        var port = new FakeScrubPort { FailUpdates = true };
        var model = new PropertiesPanelViewModel(port, new FakeHistogramPort());
        var host = new Panel();
        PropertiesPanelView.Attach(host, model);
        model.Select(
            new LayerId(4),
            AdjustmentKind.BrightnessContrast,
            AdjustmentDefaults.For(AdjustmentKind.BrightnessContrast)
        );
        var slider = PropertiesPanelView.SlidersForTest(host).First();

        slider.Value = 40; // must not throw out of the ValueChanged handler
        await Task.Yield();

        Assert.Contains(
            PropertiesPanelView.LabelsForTest(host),
            l => l.Name == "status" && l.Text.Length > 0
        );
    }

    [Fact]
    public async Task DisposingWithALiveScrubReleasesIt()
    {
        var port = new FakeScrubPort();
        var model = new PropertiesPanelViewModel(port, new FakeHistogramPort());
        var host = new Panel();
        var attachment = PropertiesPanelView.Attach(host, model);
        model.Select(
            new LayerId(4),
            AdjustmentKind.BrightnessContrast,
            AdjustmentDefaults.For(AdjustmentKind.BrightnessContrast)
        );
        var slider = PropertiesPanelView.SlidersForTest(host).First();
        // A drag interrupted by teardown, which is the case this test is about: the framework Slider
        // fires neither DragCompleted nor DragCancelled when capture is lost, so the session is still
        // open when Dispose runs. Without the press this would be the keyboard path, which now closes
        // its own session and would leave nothing for Dispose to release.
        slider.BeginDragForTest();
        slider.Value = 40;
        await Task.Yield();
        Assert.True(port.SessionActive);

        attachment.Dispose();
        await Task.Yield();

        Assert.False(port.SessionActive);
        Assert.Equal(0, port.CommitCount);
    }

    [Fact]
    public void DisposingUnsubscribesFromTheModel()
    {
        // host.Children losing the whole subtree on Dispose (proven by DisposingWithALiveScrubReleasesIt
        // and friends) already means SlidersForTest(host) reads empty either way, whether or not the
        // model subscription itself was released — that would not catch a leaked handler still firing
        // into an orphaned _formHost nobody looks at again. Counting live subscribers on the model's own
        // event is the only way to see a handler nobody else holds a reference to anymore, mirroring
        // ColorPanelViewTests.SubscriberCount for the same reason.
        var host = new Panel();
        var model = new PropertiesPanelViewModel(new FakeScrubPort(), new FakeHistogramPort());
        var baseline = SubscriberCount(model);
        var attachment = PropertiesPanelView.Attach(host, model);
        Assert.True(SubscriberCount(model) > baseline);

        attachment.Dispose();

        Assert.Equal(baseline, SubscriberCount(model));
    }

    private static int SubscriberCount(PropertiesPanelViewModel model)
    {
        var field = typeof(Darkraise.Imaging.Editor.Mvvm.ObservableObject).GetField(
            "PropertyChanged",
            BindingFlags.NonPublic | BindingFlags.Instance
        );
        var handler = (System.ComponentModel.PropertyChangedEventHandler?)field!.GetValue(model);
        return handler?.GetInvocationList().Length ?? 0;
    }

    // ── Histogram underlay (task 11): when it refreshes, and — the important half — when it must NOT.
    // ─────────────────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public async Task SelectingALevelsLayerRequestsAHistogramOfItsAdjustmentInput()
    {
        var histogram = new FakeHistogramPort();
        var model = new PropertiesPanelViewModel(new FakeScrubPort(), histogram);
        var host = new Panel();
        PropertiesPanelView.Attach(host, model);

        model.Select(
            new LayerId(4),
            AdjustmentKind.Levels,
            AdjustmentDefaults.For(AdjustmentKind.Levels)
        );
        await Task.Yield();

        Assert.Equal(1, histogram.ComputeCallCount);
        Assert.Equal(HistogramScope.AdjustmentInput, histogram.LastRequest!.Scope);
        Assert.Equal(new LayerId(4), histogram.LastRequest.Node);
    }

    /// <summary>A kind with no HistogramField (ShowsHistogramUnderlay false) must ask for nothing.</summary>
    [Fact]
    public async Task SelectingANonHistogramKindRequestsNoHistogram()
    {
        var histogram = new FakeHistogramPort();
        var model = new PropertiesPanelViewModel(new FakeScrubPort(), histogram);
        var host = new Panel();
        PropertiesPanelView.Attach(host, model);

        model.Select(
            new LayerId(4),
            AdjustmentKind.BrightnessContrast,
            AdjustmentDefaults.For(AdjustmentKind.BrightnessContrast)
        );
        await Task.Yield();

        Assert.Equal(0, histogram.ComputeCallCount);
    }

    /// <summary>
    /// The constraint most likely to regress silently: a 256-bin pass per mouse-move would compete with
    /// the render lanes the scrub itself is using and stutter the drag. Every step below changes
    /// Parameters, exactly the property the selection-change refresh also piggybacks on — proving the
    /// in-flight guard, not just the absence of a separate per-sample call site.
    /// </summary>
    [Fact]
    public async Task DraggingALevelsSliderDoesNotRequestAHistogramPerSample()
    {
        var histogram = new FakeHistogramPort();
        var model = new PropertiesPanelViewModel(new FakeScrubPort(), histogram);
        var host = new Panel();
        PropertiesPanelView.Attach(host, model);
        model.Select(
            new LayerId(4),
            AdjustmentKind.Levels,
            AdjustmentDefaults.For(AdjustmentKind.Levels)
        );
        await Task.Yield();
        Assert.Equal(1, histogram.ComputeCallCount); // the selection's own refresh

        var slider = PropertiesPanelView.SlidersForTest(host).First();
        slider.BeginDragForTest(); // a real drag: without the press this is the keyboard path
        slider.Value = 0.1;
        await Task.Yield();
        slider.Value = 0.2;
        await Task.Yield();
        slider.Value = 0.3;
        await Task.Yield();

        Assert.Equal(1, histogram.ComputeCallCount);

        RaiseDragCompleted(slider, 0.3);
        await Task.Yield();

        // The commit — one whole gesture, not one histogram request per step — is what asks again.
        Assert.Equal(2, histogram.ComputeCallCount);
    }

    [Fact]
    public async Task ReselectingADifferentLevelsLayerRequestsAFreshHistogram()
    {
        var histogram = new FakeHistogramPort();
        var model = new PropertiesPanelViewModel(new FakeScrubPort(), histogram);
        var host = new Panel();
        PropertiesPanelView.Attach(host, model);
        model.Select(
            new LayerId(4),
            AdjustmentKind.Levels,
            AdjustmentDefaults.For(AdjustmentKind.Levels)
        );
        await Task.Yield();
        Assert.Equal(1, histogram.ComputeCallCount);

        model.Select(
            new LayerId(5),
            AdjustmentKind.Levels,
            AdjustmentDefaults.For(AdjustmentKind.Levels)
        );
        await Task.Yield();

        Assert.Equal(2, histogram.ComputeCallCount);
        Assert.Equal(new LayerId(5), histogram.LastRequest!.Node);
    }

    [Fact]
    public async Task TogglingACheckboxCommitDoesNotRequestAHistogramForAKindWithNoUnderlay()
    {
        // HueSaturation has a CheckField but no HistogramField — this proves FireRelease's histogram
        // call is gated by ShowsHistogramUnderlay everywhere it runs, not only on the slider path.
        var histogram = new FakeHistogramPort();
        var model = new PropertiesPanelViewModel(new FakeScrubPort(), histogram);
        var host = new Panel();
        PropertiesPanelView.Attach(host, model);
        model.Select(
            new LayerId(4),
            AdjustmentKind.HueSaturation,
            AdjustmentDefaults.For(AdjustmentKind.HueSaturation)
        );
        await Task.Yield();

        var colorize = PropertiesPanelView
            .CheckBoxesForTest(host)
            .Single(c => c.Name == "Colorize");
        colorize.IsChecked = true;
        await Task.Yield();

        Assert.Equal(0, histogram.ComputeCallCount);
    }

    [Fact]
    public async Task SelectingACurvesLayerFeedsTheHistogramIntoTheCurveEditor()
    {
        var histogram = new FakeHistogramPort();
        var model = new PropertiesPanelViewModel(new FakeScrubPort(), histogram);
        var host = new Panel();
        PropertiesPanelView.Attach(host, model);

        model.Select(
            new LayerId(4),
            AdjustmentKind.Curves,
            new CurvesParameters(null, null, null, null)
        );
        await Task.Yield();

        var curveEditor = PropertiesPanelView.CurveEditorsForTest(host).Single();
        Assert.NotNull(curveEditor.Histogram);
        Assert.Same(model.Histogram, curveEditor.Histogram);
    }

    [Fact]
    public async Task FinishingACurveEditRequestsAFreshHistogramAfterTheCommit()
    {
        var histogram = new FakeHistogramPort();
        var model = new PropertiesPanelViewModel(new FakeScrubPort(), histogram);
        var host = new Panel();
        PropertiesPanelView.Attach(host, model);
        model.Select(
            new LayerId(4),
            AdjustmentKind.Curves,
            new CurvesParameters(null, null, null, null)
        );
        await Task.Yield();
        Assert.Equal(1, histogram.ComputeCallCount);

        var curveEditor = PropertiesPanelView.CurveEditorsForTest(host).Single();
        curveEditor.MouseDownForTest(MouseButton.Left, 100, 100); // adds a point: EditStarted + Edited
        await Task.Yield();
        Assert.Equal(1, histogram.ComputeCallCount); // Edited alone must not ask again mid-drag

        curveEditor.MouseUpForTest(MouseButton.Left, 100, 100); // EditFinished — the commit
        await Task.Yield();

        Assert.Equal(2, histogram.ComputeCallCount);
    }

    [Fact]
    public void AdjustmentSlidersAreAlignedRowsWithValues()
    {
        var (host, model) = Build();
        model.Select(
            new LayerId(4),
            AdjustmentKind.BrightnessContrast,
            AdjustmentDefaults.For(AdjustmentKind.BrightnessContrast)
        );

        var rows = PropertiesPanelView.RowsForTest(host);
        Assert.Equal(2, rows.Count);
        Assert.Single(rows.Select(r => r.LabelWidth).Distinct());
        Assert.Equal(0, ((Slider)rows[0].Control).FillOrigin); // Brightness spans zero
    }

    [Fact]
    public void TheLevelsHistogramSitsUnderTheSliderColumn()
    {
        var (host, model) = Build();
        model.Select(
            new LayerId(4),
            AdjustmentKind.Levels,
            AdjustmentDefaults.For(AdjustmentKind.Levels)
        );

        var backdrop = PropertiesPanelView.HistogramInsetsForTest(host);
        Assert.Equal(PropertiesPanelView.RowsForTest(host)[0].LabelWidth, backdrop.Left);
        Assert.Equal(ValueField.DefaultWidth, backdrop.Right);
    }
}
