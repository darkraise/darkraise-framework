using Darkraise.Imaging.Develop;
using Darkraise.Imaging.Editor.Panels;
using Darkraise.Win32UI.Controls;
using Xunit;

namespace Darkraise.Imaging.Editor.Tests.Panels;

public sealed class PanelSliderPreviewTests
{
    private static (PanelSlider Slider, List<string> Events) Slider(SharpeningPreview mode, KeyModifiers held)
    {
        var events = new List<string>();
        var slider = new PanelSlider { Preview = mode, ReadModifiers = () => held };
        slider.PreviewStarted += m => events.Add($"start:{m}");
        slider.PreviewEnded += () => events.Add("end");
        return (slider, events);
    }

    [Theory]
    [InlineData(SharpeningPreview.Amount)]
    [InlineData(SharpeningPreview.Radius)]
    [InlineData(SharpeningPreview.Detail)]
    [InlineData(SharpeningPreview.Masking)]
    public void AnAltHeldLeftPress_StartsItsPreview_AndTheReleaseEndsIt(SharpeningPreview mode)
    {
        var (slider, events) = Slider(mode, KeyModifiers.Alt);

        slider.BeginPress(MouseButton.Left);
        slider.EndPress(MouseButton.Left);

        Assert.Equal([$"start:{mode}", "end"], events);
    }

    [Fact]
    public void ACancelledDrag_EndsThePreview_AndTheLaterReleaseRaisesNothingMore()
    {
        var (slider, events) = Slider(SharpeningPreview.Masking, KeyModifiers.Alt);

        slider.BeginPress(MouseButton.Left);
        slider.CancelDragForTest();
        slider.EndPress(MouseButton.Left);

        Assert.Equal(["start:Masking", "end"], events);
    }

    [Fact]
    public void APressWithoutAlt_StartsNone()
    {
        var (slider, events) = Slider(SharpeningPreview.Masking, KeyModifiers.None);

        slider.BeginPress(MouseButton.Left);
        slider.EndPress(MouseButton.Left);

        Assert.Empty(events);
    }

    [Fact]
    public void ASliderWithNoMode_NeverStartsOne()
    {
        var (slider, events) = Slider(SharpeningPreview.None, KeyModifiers.Alt);

        slider.BeginPress(MouseButton.Left);
        slider.EndPress(MouseButton.Left);

        Assert.Empty(events);
    }

    [Fact]
    public void ARightPress_StartsNone_AndARightReleaseEndsNothing()
    {
        var (slider, events) = Slider(SharpeningPreview.Masking, KeyModifiers.Alt);

        slider.BeginPress(MouseButton.Right);
        Assert.Empty(events);

        slider.BeginPress(MouseButton.Left);
        slider.EndPress(MouseButton.Right);
        Assert.Equal(["start:Masking"], events);
    }

    [Fact]
    public void ADisabledSlider_StartsNone()
    {
        var (slider, events) = Slider(SharpeningPreview.Masking, KeyModifiers.Alt);
        slider.Enabled = false;

        slider.BeginPress(MouseButton.Left);

        Assert.Empty(events);
    }

    [Fact]
    public void AltIsReadOnlyAtThePress()
    {
        var held = KeyModifiers.Alt;
        var events = new List<string>();
        var slider = new PanelSlider { Preview = SharpeningPreview.Radius, ReadModifiers = () => held };
        slider.PreviewStarted += m => events.Add($"start:{m}");
        slider.PreviewEnded += () => events.Add("end");

        slider.BeginPress(MouseButton.Left);
        held = KeyModifiers.None;
        slider.EndPress(MouseButton.Left);

        Assert.Equal(["start:Radius", "end"], events);
    }

    [Fact]
    public void ARealPressAndRelease_StartsAndEndsThePreview()
    {
        var (slider, events) = Slider(SharpeningPreview.Masking, KeyModifiers.Alt);

        slider.PressForTest(MouseButton.Left, 10, 5);
        Assert.Equal(["start:Masking"], events);

        slider.ReleaseForTest(MouseButton.Left, 10, 5);
        Assert.Equal(["start:Masking", "end"], events);
    }

    [Fact]
    public void ADisabledSliderMidPress_EndsThePreviewOnce_ThroughTheFrameworksDragCancelled()
    {
        var (slider, events) = Slider(SharpeningPreview.Masking, KeyModifiers.Alt);
        slider.PressForTest(MouseButton.Left, 10, 5);

        slider.Enabled = false;
        Assert.Equal(["start:Masking", "end"], events);

        slider.ReleaseForTest(MouseButton.Left, 10, 5);
        Assert.Equal(["start:Masking", "end"], events);
    }

    [Fact]
    public void ADisposedSliderMidPress_EndsThePreviewOnce_ThroughTheFrameworksDragCancelled()
    {
        var (slider, events) = Slider(SharpeningPreview.Masking, KeyModifiers.Alt);
        slider.PressForTest(MouseButton.Left, 10, 5);

        slider.Dispose();
        Assert.Equal(["start:Masking", "end"], events);

        slider.ReleaseForTest(MouseButton.Left, 10, 5);
        Assert.Equal(["start:Masking", "end"], events);
    }
}
