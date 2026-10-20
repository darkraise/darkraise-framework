using System.Linq;
using Darkraise.Imaging.Adjustments;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Editor.Panels;
using Darkraise.Imaging.Editor.Testing.Fakes;
using Darkraise.Imaging.Primitives;
using Xunit;

namespace Darkraise.Imaging.Editor.Tests.Panels;

public sealed class PropertiesPanelViewModelTests
{
    [Fact]
    public void Select_SeedsTheCurveEditorFromTheLayerParameters()
    {
        var vm = new PropertiesPanelViewModel(new FakeScrubPort(), new FakeHistogramPort());
        var curve = new CurveDefinition([new PointD(0, 0), new PointD(0.5, 0.8), new PointD(1, 1)]);

        vm.Select(new LayerId(3), AdjustmentKind.Curves, new CurvesParameters(curve, null, null, null));

        Assert.True(vm.ShowsCurveEditor);
        Assert.Equal(3, vm.Curves.Composite.Points.Count);
        // X and Y are adjacent doubles on PointD; assert the whole point so a transposition shows.
        Assert.Equal(new PointD(0.5, 0.8), vm.Curves.Composite.Points[1].Position);
        Assert.True(vm.Curves.Red.IsIdentity);
    }

    [Fact]
    public void Select_OfANonCurvesLayer_HidesTheCurveEditor()
    {
        var vm = new PropertiesPanelViewModel(new FakeScrubPort(), new FakeHistogramPort());
        var raised = new List<string?>();
        vm.PropertyChanged += (_, e) => raised.Add(e.PropertyName);

        vm.Select(new LayerId(4), AdjustmentKind.Levels, Levels());

        Assert.False(vm.ShowsCurveEditor);
        Assert.True(vm.ShowsHistogramUnderlay);
        Assert.Contains(nameof(PropertiesPanelViewModel.ShowsCurveEditor), raised);
        Assert.Contains(nameof(PropertiesPanelViewModel.ShowsHistogramUnderlay), raised);
    }

    [Fact]
    public async Task RefreshHistogram_AsksForTheAdjustmentInputOfTheSelectedLayer()
    {
        var histogram = new FakeHistogramPort { PreviewQuality = true };
        var vm = new PropertiesPanelViewModel(new FakeScrubPort(), histogram);
        vm.Select(new LayerId(9), AdjustmentKind.Levels, Levels());

        await vm.RefreshHistogramAsync(TestContext.Current.CancellationToken);

        Assert.Equal(HistogramScope.AdjustmentInput, histogram.LastRequest!.Scope);
        Assert.Equal(new LayerId(9), histogram.LastRequest.Node);
        Assert.False(histogram.LastRequest.RespectSelection);
        Assert.False(histogram.LastRequest.ExactFullRes); // an underlay redraw must not go full-res
        Assert.NotNull(vm.Histogram);
        // Ignoring this flag draws a preview-quality histogram as if it were exact.
        Assert.True(vm.HistogramIsPreviewQuality);
    }

    [Fact]
    public async Task RefreshHistogram_CarriesAnExactResultThrough()
    {
        var histogram = new FakeHistogramPort { PreviewQuality = false };
        var vm = new PropertiesPanelViewModel(new FakeScrubPort(), histogram);
        vm.Select(new LayerId(9), AdjustmentKind.Levels, Levels());

        await vm.RefreshHistogramAsync(TestContext.Current.CancellationToken);

        Assert.False(vm.HistogramIsPreviewQuality);
    }

    [Fact]
    public async Task RefreshHistogram_BeforeASelection_AsksForNothing()
    {
        var histogram = new FakeHistogramPort();
        var vm = new PropertiesPanelViewModel(new FakeScrubPort(), histogram);

        await vm.RefreshHistogramAsync(TestContext.Current.CancellationToken);

        Assert.Null(histogram.LastRequest);
        Assert.Null(vm.Histogram);
    }

    [Fact]
    public async Task ScrubBeforeASelection_DoesNothing()
    {
        var port = new FakeScrubPort();
        var vm = new PropertiesPanelViewModel(port, new FakeHistogramPort());

        Assert.False(await vm.ScrubAsync(Levels(), TestContext.Current.CancellationToken));
        Assert.Equal(0, port.BeginCount);
    }

    [Fact]
    public async Task ScrubAfterASelection_TargetsTheSelectedLayer()
    {
        var port = new FakeScrubPort();
        var vm = new PropertiesPanelViewModel(port, new FakeHistogramPort());
        var ct = TestContext.Current.CancellationToken;
        vm.Select(new LayerId(9), AdjustmentKind.Levels, Levels());

        Assert.True(await vm.ScrubAsync(Levels(), ct));
        Assert.True(await vm.ScrubAsync(Levels(), ct));
        await vm.ReleaseAsync(ct);

        Assert.Equal(new LayerId(9), port.LastLayer);
        Assert.Equal(1, port.BeginCount);
        Assert.Equal(1, port.CommitCount);
    }

    [Fact]
    public void SelectKeepsTheParametersItWasGiven()
    {
        var vm = new PropertiesPanelViewModel(new FakeScrubPort(), new FakeHistogramPort());
        var parameters = new BrightnessContrastParameters(10, 20);

        vm.Select(new LayerId(3), AdjustmentKind.BrightnessContrast, parameters);

        Assert.Same(parameters, vm.Parameters);
        Assert.Equal(2, vm.Fields.Length);
    }

    [Fact]
    public void ClearDropsEverything()
    {
        var vm = new PropertiesPanelViewModel(new FakeScrubPort(), new FakeHistogramPort());
        vm.Select(new LayerId(3), AdjustmentKind.Vibrance, AdjustmentDefaults.For(AdjustmentKind.Vibrance));

        vm.Clear();

        Assert.Null(vm.Parameters);
        Assert.Null(vm.Kind);
        Assert.Null(vm.Layer);
        Assert.Empty(vm.Fields);
    }

    /// <summary>
    /// Scrubbing a field must advance the view-model's own record, not just the engine's. Otherwise the
    /// second drag of a two-slider adjustment would start from the first slider's stale value and silently
    /// undo it.
    /// </summary>
    [Fact]
    public async Task ScrubbingAFieldAdvancesTheHeldParameters()
    {
        var port = new FakeScrubPort();
        var vm = new PropertiesPanelViewModel(port, new FakeHistogramPort());
        vm.Select(new LayerId(3), AdjustmentKind.BrightnessContrast, AdjustmentDefaults.For(AdjustmentKind.BrightnessContrast));
        var brightness = vm.Fields.OfType<SliderField>().Single(f => f.Label == "Brightness");
        var contrast = vm.Fields.OfType<SliderField>().Single(f => f.Label == "Contrast");
        var ct = TestContext.Current.CancellationToken;

        Assert.True(await vm.ScrubFieldAsync(brightness, 50, ct));
        Assert.True(await vm.ScrubFieldAsync(contrast, 25, ct));

        var held = Assert.IsType<BrightnessContrastParameters>(vm.Parameters);
        Assert.Equal(50, held.Brightness);
        Assert.Equal(25, held.Contrast);
    }

    [Fact]
    public async Task ScrubbingWithNothingSelectedIsRefusedRatherThanThrowing()
    {
        var vm = new PropertiesPanelViewModel(new FakeScrubPort(), new FakeHistogramPort());
        var field = AdjustmentFormSpec.Fields(AdjustmentKind.Vibrance).OfType<SliderField>().First();

        Assert.False(await vm.ScrubFieldAsync(field, 10, TestContext.Current.CancellationToken));
    }

    /// <summary>
    /// A curve drag goes through the same scrub as a slider drag, so a curve edit is also one history
    /// entry. CurvesEditorState.ToParameters() is the only place curve state becomes a parameter record.
    /// </summary>
    [Fact]
    public async Task ScrubbingCurvesSendsTheCurveState()
    {
        var port = new FakeScrubPort();
        var vm = new PropertiesPanelViewModel(port, new FakeHistogramPort());
        vm.Select(new LayerId(3), AdjustmentKind.Curves, AdjustmentDefaults.For(AdjustmentKind.Curves));
        vm.Curves.Composite.AddPoint(new PointD(0.5, 0.75));

        Assert.True(await vm.ScrubCurvesAsync(TestContext.Current.CancellationToken));

        var sent = Assert.IsType<CurvesParameters>(vm.Parameters);
        Assert.NotNull(sent.Composite);
    }

    /// <summary>
    /// A queued curve-drag callback firing after the selection has already moved to a different kind must
    /// not silently send a stale CurvesParameters record for a layer that isn't Curves.
    /// </summary>
    [Fact]
    public async Task ScrubbingCurvesWithANonCurvesLayerSelectedIsRefused()
    {
        var port = new FakeScrubPort();
        var vm = new PropertiesPanelViewModel(port, new FakeHistogramPort());
        vm.Select(new LayerId(3), AdjustmentKind.BrightnessContrast, AdjustmentDefaults.For(AdjustmentKind.BrightnessContrast));

        Assert.False(await vm.ScrubCurvesAsync(TestContext.Current.CancellationToken));
        Assert.Equal(0, port.BeginCount);
    }

    /// <summary>
    /// Otherwise a later Select of a non-Curves layer would leave the previous curve behind for a queued
    /// ScrubCurvesAsync to inherit if the kind guard were ever bypassed or removed.
    /// </summary>
    [Fact]
    public void ClearResetsTheCurveStateSoNothingStaleIsLeftBehind()
    {
        var vm = new PropertiesPanelViewModel(new FakeScrubPort(), new FakeHistogramPort());
        vm.Select(new LayerId(3), AdjustmentKind.Curves, AdjustmentDefaults.For(AdjustmentKind.Curves));
        vm.Curves.Composite.AddPoint(new PointD(0.5, 0.75));

        vm.Clear();

        Assert.True(vm.Curves.Composite.IsIdentity);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ResettingAnExplicitIdentityCurve_RecordsNothing(bool withMidpoint)
    {
        var port = new FakeScrubPort();
        var vm = new PropertiesPanelViewModel(port, new FakeHistogramPort());
        CurveDefinition Identity() =>
            withMidpoint
                ? new CurveDefinition([new PointD(0, 0), new PointD(0.5, 0.5), new PointD(1, 1)])
                : new CurveDefinition([new PointD(0, 0), new PointD(1, 1)]);
        vm.Select(new LayerId(3), AdjustmentKind.Curves, new CurvesParameters(Identity(), Identity(), Identity(), Identity()));

        Assert.False(await vm.ResetAsync(TestContext.Current.CancellationToken));
        Assert.Equal(0, port.BeginCount);
    }

    private static LevelsParameters Levels() => new(new LevelsChannel(0, 1, 1, 0, 1), null, null, null);
}
