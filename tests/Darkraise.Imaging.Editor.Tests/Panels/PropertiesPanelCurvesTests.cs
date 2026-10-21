using System.Reflection;
using Darkraise.Imaging.Adjustments;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Editor.Panels;
using Darkraise.Imaging.Editor.Testing.Fakes;
using Darkraise.Imaging.Primitives;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Theming;
using Xunit;

namespace Darkraise.Imaging.Editor.Tests.Panels;

[Collection("ThemeManager")]
public sealed class PropertiesPanelCurvesTests
{
    public PropertiesPanelCurvesTests() => ThemeInitializer.Initialize();

    private sealed record Rig(Panel Host, PropertiesPanelViewModel Model, FakeScrubPort Port, IDisposable Attachment)
    {
        public CurveEditorControl Curve => PropertiesPanelView.CurveEditorsForTest(Host).Single();

        public SegmentedControl Channels => PropertiesPanelView.CurveControlsForTest(Host).Channels;

        public ScrubField Input => PropertiesPanelView.CurveControlsForTest(Host).Input;

        public ScrubField Output => PropertiesPanelView.CurveControlsForTest(Host).Output;

        public PointD TopEnd => Model.Curves.Composite.Points[^1].Position;

        /// <summary>A press and release on the composite curve's top-right end point, which selects it.</summary>
        public void SelectTopEnd()
        {
            var (x, y) = Curve.ToPixel(new PointD(1, 1));
            Curve.MouseDownForTest(MouseButton.Left, x, y);
            Curve.MouseUpForTest(MouseButton.Left, x, y);
        }
    }

    private static Rig Open()
    {
        var port = new FakeScrubPort();
        var model = new PropertiesPanelViewModel(port, new FakeHistogramPort());
        var host = new Panel();
        var attachment = PropertiesPanelView.Attach(host, model);
        model.Select(new LayerId(4), AdjustmentKind.Curves, AdjustmentDefaults.For(AdjustmentKind.Curves));
        var rig = new Rig(host, model, port, attachment);
        // The square the panel's layout gives the full-width plot; nothing lays a host out in a test.
        rig.Curve.Width = 200;
        rig.Curve.Height = 200;
        return rig;
    }

    private static async Task Settle()
    {
        for (int i = 0; i < 6; i++)
            await Task.Yield();
    }

    [Fact]
    public void ThePlotFillsThePanelsWidth_WithAxisBars()
    {
        var rig = Open();

        Assert.True(rig.Curve.FillWidth);
        Assert.True(rig.Curve.AxisBars);
    }

    [Fact]
    public void TheChannelButtonsNameTheFourChannels_WithTheActiveOneSelected()
    {
        var rig = Open();

        Assert.Equal(["RGB", "Red", "Green", "Blue"], rig.Channels.Items.ToArray());
        Assert.Equal(0, rig.Channels.SelectedIndex);
    }

    [Fact]
    public void EachChannelButton_CarriesADotInThatChannelsColour()
    {
        var rig = Open();
        var picker = Assert.IsType<CurveChannelPicker>(rig.Channels);
        picker.Width = 400;
        picker.Height = 28;
        var ctx = new RecordingDrawingContext();

        picker.PaintDotsForTest(ctx);

        Assert.Equal(
            [
                CurveChannelColors.Ink(CurveChannel.Composite, ThemeManager.Current),
                CurveChannelColors.Ink(CurveChannel.Red, ThemeManager.Current),
                CurveChannelColors.Ink(CurveChannel.Green, ThemeManager.Current),
                CurveChannelColors.Ink(CurveChannel.Blue, ThemeManager.Current),
            ],
            ctx.Ellipses.Where(e => e.Filled).Select(e => e.Color).ToArray()
        );
        var xs = ctx.Ellipses.Select(e => e.X).ToArray();
        Assert.Equal(xs.Order(), xs);
        for (int i = 0; i < xs.Length; i++)
            Assert.InRange(xs[i], i * 100f, (i + 1) * 100f);
    }

    [Fact]
    public async Task PickingAChannel_EditsThatChannel_WithoutAnEngineEdit()
    {
        var rig = Open();
        await Settle();

        rig.Channels.SelectedIndex = 2;

        Assert.Equal(CurveChannel.Green, rig.Model.Curves.ActiveChannel);
        Assert.Same(rig.Model.Curves.Green, rig.Model.Curves.Active);
        Assert.Equal(0, rig.Port.BeginCount);
    }

    [Fact]
    public async Task WithNoPointSelected_TheFieldsAreDisabledAndBlank_AndSelectingOneFillsThem()
    {
        var rig = Open();
        Assert.False(rig.Input.Enabled);
        Assert.False(rig.Output.Enabled);
        Assert.True(rig.Input.IsBlank);
        Assert.True(rig.Output.IsBlank);

        rig.SelectTopEnd();
        await Settle();

        Assert.True(rig.Input.Enabled);
        Assert.True(rig.Output.Enabled);
        Assert.Equal(255, rig.Input.Value);
        Assert.Equal(255, rig.Output.Value);
        Assert.False(rig.Input.IsBlank);
        Assert.False(rig.Output.IsBlank);
    }

    [Fact]
    public async Task PickingAChannel_ClearsTheSelectedPoint()
    {
        var rig = Open();
        rig.SelectTopEnd();
        await Settle();

        rig.Channels.SelectedIndex = 1;

        Assert.Null(rig.Curve.SelectedPoint);
        Assert.False(rig.Output.Enabled);
    }

    [Fact]
    public async Task ReselectingACurvesLayer_ClearsTheSelectedPoint()
    {
        var rig = Open();
        rig.SelectTopEnd();
        await Settle();

        rig.Model.Select(new LayerId(5), AdjustmentKind.Curves, AdjustmentDefaults.For(AdjustmentKind.Curves));

        Assert.Null(rig.Curve.SelectedPoint);
        Assert.False(rig.Input.Enabled);
    }

    [Fact]
    public async Task ReloadingTheActiveCurve_ClearsTheSelectedPoint_AndBlanksTheFields()
    {
        var rig = Open();
        rig.SelectTopEnd();
        await Settle();

        // LoadFrom on the live control, as a reselect does to the curves; a reselect through Select also rebuilds the form, which would replace the control and never reach the clearing path.
        rig.Model.Curves.LoadFrom(
            AdjustmentDefaults.For(AdjustmentKind.Curves) as CurvesParameters ?? throw new InvalidOperationException()
        );
        await Settle();

        Assert.Null(rig.Curve.SelectedPoint);
        Assert.False(rig.Input.Enabled);
        Assert.False(rig.Output.Enabled);
        Assert.True(rig.Input.IsBlank);
        Assert.True(rig.Output.IsBlank);
    }

    [Fact]
    public async Task WhileAScrubRuns_TheFieldsAreTheSourceAndAreNotWrittenBack()
    {
        var rig = Open();
        rig.SelectTopEnd();
        await Settle();

        PropertiesPanelView.BeginPointScrubForTest(rig.Attachment);
        rig.Output.Value = 100.4;
        await Settle();

        Assert.Equal(100.4, rig.Output.Value);
        PropertiesPanelView.EndPointScrubForTest(rig.Attachment, committed: true);
        await Settle();
    }

    [Fact]
    public async Task ATypedOutput_MovesTheSelectedPoint_AsOneEntry()
    {
        var rig = Open();
        rig.SelectTopEnd();
        await Settle();
        int begun = rig.Port.BeginCount;
        int committed = rig.Port.CommitCount;

        rig.Output.Value = 128;
        await Settle();

        Assert.Equal(1.0, rig.TopEnd.X, precision: 6);
        Assert.Equal(128 / 255.0, rig.TopEnd.Y, precision: 6);
        Assert.Equal(begun + 1, rig.Port.BeginCount);
        Assert.Equal(committed + 1, rig.Port.CommitCount);
        Assert.False(rig.Port.SessionActive);
    }

    [Fact]
    public async Task AScrub_IsOneSessionAndOneCommit()
    {
        var rig = Open();
        rig.SelectTopEnd();
        await Settle();
        int begun = rig.Port.BeginCount;
        int updated = rig.Port.UpdateCount;
        int committed = rig.Port.CommitCount;

        PropertiesPanelView.BeginPointScrubForTest(rig.Attachment);
        rig.Output.Value = 200;
        rig.Output.Value = 190;
        await Settle();
        Assert.True(rig.Port.SessionActive);
        PropertiesPanelView.EndPointScrubForTest(rig.Attachment, committed: true);
        await Settle();

        Assert.Equal(begun + 1, rig.Port.BeginCount);
        Assert.Equal(updated + 2, rig.Port.UpdateCount);
        Assert.Equal(committed + 1, rig.Port.CommitCount);
        Assert.False(rig.Port.SessionActive);
        Assert.Equal(190 / 255.0, rig.TopEnd.Y, precision: 6);
    }

    [Fact]
    public async Task AnEscapedScrub_PutsThePointBack_AndCancels()
    {
        var rig = Open();
        rig.SelectTopEnd();
        await Settle();
        int cancelled = rig.Port.CancelCount;
        int committed = rig.Port.CommitCount;

        PropertiesPanelView.BeginPointScrubForTest(rig.Attachment);
        rig.Output.Value = 100;
        // On Escape the field restores its start value, then reports the scrub as not committed.
        rig.Output.Value = 255;
        PropertiesPanelView.EndPointScrubForTest(rig.Attachment, committed: false);
        await Settle();

        Assert.Equal(1.0, rig.TopEnd.Y, precision: 6);
        Assert.Equal(cancelled + 1, rig.Port.CancelCount);
        Assert.Equal(committed, rig.Port.CommitCount);
        Assert.False(rig.Port.SessionActive);
    }

    [Fact]
    public async Task DraggingAPointOnThePlot_UpdatesTheFields_WithoutAnEditOfTheirOwn()
    {
        var rig = Open();
        await Settle();
        int updated = rig.Port.UpdateCount;

        rig.Curve.MouseDownForTest(MouseButton.Left, 100, 100); // adds and selects a point: one edit
        rig.Curve.MouseMoveForTest(120, 60); // moves it: a second edit
        await Settle();

        var id = Assert.NotNull(rig.Curve.SelectedPoint);
        var point = rig.Model.Curves.Composite.Points.Single(p => p.Id == id).Position;
        Assert.Equal(Math.Round(point.X * 255), rig.Input.Value);
        Assert.Equal(Math.Round(point.Y * 255), rig.Output.Value);
        Assert.Equal(updated + 2, rig.Port.UpdateCount);
        rig.Curve.MouseUpForTest(MouseButton.Left, 120, 60);
    }

    [Fact]
    public async Task AProgrammaticCurveChange_UpdatesTheFields_WithoutOpeningASession()
    {
        var rig = Open();
        rig.SelectTopEnd();
        await Settle();
        int begun = rig.Port.BeginCount;
        int updated = rig.Port.UpdateCount;
        var id = Assert.NotNull(rig.Curve.SelectedPoint);

        rig.Model.Curves.Composite.MovePoint(id, new PointD(1, 0.3999));
        await Settle();

        Assert.Equal(Math.Round(0.3999 * 255), rig.Output.Value);
        Assert.Equal(0.3999, rig.TopEnd.Y, precision: 9);
        Assert.Equal(begun, rig.Port.BeginCount);
        Assert.Equal(updated, rig.Port.UpdateCount);
        Assert.False(rig.Port.SessionActive);
    }

    [Fact]
    public async Task TheReleaseOfAScrub_WaitsForAStepStillInFlight()
    {
        var rig = Open();
        rig.SelectTopEnd();
        await Settle();
        int committed = rig.Port.CommitCount;
        rig.Port.GateUpdates = true;

        PropertiesPanelView.BeginPointScrubForTest(rig.Attachment);
        rig.Output.Value = 200;
        await Settle();
        PropertiesPanelView.EndPointScrubForTest(rig.Attachment, committed: true);
        await Settle();

        Assert.Equal(committed, rig.Port.CommitCount);
        Assert.True(rig.Port.SessionActive);

        rig.Port.PendingUpdates.Single().Complete();
        await Settle();

        Assert.Equal(committed + 1, rig.Port.CommitCount);
        Assert.False(rig.Port.SessionActive);
    }

    [Fact]
    public async Task TheCancelOfAScrub_WaitsForAStepStillInFlight()
    {
        var rig = Open();
        rig.SelectTopEnd();
        await Settle();
        int cancelled = rig.Port.CancelCount;
        rig.Port.GateUpdates = true;

        PropertiesPanelView.BeginPointScrubForTest(rig.Attachment);
        rig.Output.Value = 200;
        await Settle();
        PropertiesPanelView.EndPointScrubForTest(rig.Attachment, committed: false);
        await Settle();

        Assert.Equal(cancelled, rig.Port.CancelCount);
        Assert.True(rig.Port.SessionActive);

        rig.Port.PendingUpdates.Single().Complete();
        await Settle();

        Assert.Equal(cancelled + 1, rig.Port.CancelCount);
        Assert.False(rig.Port.SessionActive);
    }

    [Fact]
    public async Task DisposingMidScrub_CancelsAfterTheStepStillInFlight()
    {
        var rig = Open();
        rig.SelectTopEnd();
        await Settle();
        int cancelled = rig.Port.CancelCount;
        rig.Port.GateUpdates = true;

        PropertiesPanelView.BeginPointScrubForTest(rig.Attachment);
        rig.Output.Value = 200;
        await Settle();
        rig.Attachment.Dispose();
        await Settle();

        Assert.Equal(cancelled, rig.Port.CancelCount);
        Assert.True(rig.Port.SessionActive);

        rig.Port.PendingUpdates.Single().Complete();
        await Settle();

        Assert.Equal(cancelled + 1, rig.Port.CancelCount);
        Assert.False(rig.Port.SessionActive);
    }

    [Fact]
    public async Task DisposingTheAttachment_DetachesEveryHandlerItAdded()
    {
        var rig = Open();
        rig.SelectTopEnd();
        await Settle();
        var (curve, channels, input, output) = (rig.Curve, rig.Channels, rig.Input, rig.Output);
        var curves = rig.Model.Curves;

        rig.Attachment.Dispose();
        await Settle();

        Assert.Equal(0, HandlerCount(curve, nameof(CurveEditorControl.Edited)));
        Assert.Equal(0, HandlerCount(curve, nameof(CurveEditorControl.EditFinished)));
        Assert.Equal(0, HandlerCount(curve, nameof(CurveEditorControl.EditCancelled)));
        Assert.Equal(0, HandlerCount(curve, nameof(CurveEditorControl.SelectionChanged)));
        Assert.Equal(0, HandlerCount(channels, nameof(SegmentedControl.SelectionChanged)));
        int baseline = HandlerCount(new ScrubField(), nameof(ScrubField.ValueChanged));
        foreach (var field in new[] { input, output })
        {
            Assert.Equal(baseline, HandlerCount(field, nameof(ScrubField.ValueChanged)));
            Assert.Equal(0, HandlerCount(field, nameof(ScrubField.ScrubStarted)));
            Assert.Equal(0, HandlerCount(field, nameof(ScrubField.ScrubCompleted)));
        }
        foreach (var channel in new[] { curves.Composite, curves.Red, curves.Green, curves.Blue })
            Assert.Equal(0, HandlerCount(channel, nameof(CurveModel.Changed)));
    }

    [Fact]
    public async Task AfterDisposal_TheControlsNoLongerDriveTheEngineOrTheModel()
    {
        var rig = Open();
        rig.SelectTopEnd();
        await Settle();
        var (channels, output) = (rig.Channels, rig.Output);
        int begun = rig.Port.BeginCount;

        rig.Attachment.Dispose();
        output.Value = 100;
        channels.SelectedIndex = 3;
        await Settle();

        Assert.Equal(1.0, rig.TopEnd.Y, precision: 6);
        Assert.Equal(CurveChannel.Composite, rig.Model.Curves.ActiveChannel);
        Assert.Equal(begun, rig.Port.BeginCount);
    }

    private static int HandlerCount(object owner, string eventName)
    {
        for (var type = owner.GetType(); type is not null; type = type.BaseType)
        {
            var field = type.GetField(eventName, BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
            if (field is not null)
                return (field.GetValue(owner) as Delegate)?.GetInvocationList().Length ?? 0;
        }
        throw new InvalidOperationException($"{owner.GetType().Name}.{eventName} is not a field-like event");
    }
}
