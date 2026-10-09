namespace Darkraise.Win32UI.Tests;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;
using Xunit;

/// <summary>
/// Task 8.3 Wave 0 (S3): the busy pattern's shared driver, hoisted from Button. The §6 contract:
/// the control keeps its footprint, content swaps to a spinner, activation is ignored.
/// </summary>
[Collection("ThemeManager")]
public class BusySpinnerTests
{
    public BusySpinnerTests() => ThemeManager.Initialize();

    [Fact]
    public void Phase_AccumulatesAndWraps_OneRevPerSecond()
    {
        var spinner = new BusySpinner();

        spinner.OnFrameTick(250f);
        Assert.Equal(0.25f, spinner.Progress, precision: 3);

        spinner.OnFrameTick(1000f); // a full extra revolution wraps back
        Assert.Equal(0.25f, spinner.Progress, precision: 3);
    }

    [Fact]
    public void BusyButton_PaintsSpinnerArcInsteadOfLabel()
    {
        var btn = new Button { Text = "Confirm", IsBusy = true };
        var ctx = new RecordingDrawingContext();

        btn.OnPaintContent(ctx, new Rectangle(0, 0, 96, 32));

        Assert.Empty(ctx.Texts); // label swapped out …
        Assert.NotEmpty(ctx.PathPointCounts); // … for the SpinnerArc path geometry
    }

    [Fact]
    public void BusyButton_KeepsItsMeasuredFootprint()
    {
        // §6 Busy row: "control keeps its footprint" — Text stays set while busy, so measurement
        // resolves the same width it always did.
        var idle = new Button { Text = "Confirm" };
        var busy = new Button { Text = "Confirm", IsBusy = true };

        Assert.Equal(idle.MeasureOverride(new Size(500, 100)), busy.MeasureOverride(new Size(500, 100)));
    }
}
