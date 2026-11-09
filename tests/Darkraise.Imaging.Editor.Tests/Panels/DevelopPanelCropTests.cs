using Darkraise.Imaging.Develop;
using Darkraise.Imaging.Editor.Develop;
using Darkraise.Imaging.Editor.Panels;
using Darkraise.Imaging.Editor.Testing.Fakes;
using Darkraise.Imaging.Editor.Tools;
using Darkraise.Imaging.Primitives;
using Xunit;

namespace Darkraise.Imaging.Editor.Tests.Panels;

public sealed class DevelopPanelCropTests
{
    private static (DevelopPanelViewModel Model, FakeDevelopPort Port) Open()
    {
        var port = new FakeDevelopPort();
        return (new DevelopPanelViewModel(port), port);
    }

    [Fact]
    public void TheModel_OpensOnThePortsCrop()
    {
        var (m, port) = Open();
        Assert.Equal(port.Crop, m.Crop);
        Assert.False(m.CropMode);
        Assert.Equal(new SizeI(512, 384), m.OrientedSize);
    }

    [Fact]
    public void EnteringCropMode_PostsIt_AndSettles()
    {
        var (m, port) = Open();
        int settled = 0;
        m.CropModeSettled += _ => settled++;
        m.CropMode = true;
        Assert.Equal((port.Crop, true), port.CropPosts[^1]);
        Assert.Equal(1, settled);
    }

    [Fact]
    public void TheAngle_KeepsTheFrameInsideAndEntersCropMode()
    {
        var (m, port) = Open();
        m.CropAngle = 10;
        var (crop, mode) = port.CropPosts[^1];
        Assert.True(mode);
        Assert.Equal(10, crop.AngleDegrees);
        Assert.True(CropFrameMath.FrameInside(m.OrientedSize, 10, crop.Frame));
    }

    [Fact]
    public void Cancel_RestoresTheCropFromBeforeCropMode()
    {
        var (m, port) = Open();
        var before = m.Crop;
        m.CropMode = true;
        m.CropAngle = 7;
        m.CancelCrop();
        Assert.Equal((before, false), port.CropPosts[^1]);
    }

    [Fact]
    public void Apply_LeavesCropMode_WithWholePixelEdges()
    {
        var (m, port) = Open();
        m.CropMode = true;
        m.SetCrop(0, new RectD(100.4, 150.6, 200.2, 100.9));
        m.ApplyCrop();
        var (crop, mode) = port.CropPosts[^1];
        Assert.False(mode);
        Assert.Equal(new RectD(101, 151, 199, 100), crop.Frame);
    }

    [Fact]
    public void ApplyingAnUntouchedCrop_KeepsItsFrameExactly()
    {
        var (_, port) = Open();
        port.Crop = new DevelopCrop(2.5, new RectD(100.25, 150.75, 200, 100));
        var model = new DevelopPanelViewModel(port);
        model.CropMode = true;
        model.ApplyCrop();
        Assert.Equal(port.Crop.Frame, port.CropPosts[^1].Crop.Frame);
    }

    [Fact]
    public void ASquareAspect_LocksTheFrameToSquare()
    {
        var (m, port) = Open();
        m.CropAspectLocked = true;
        m.CropAspect = AspectPreset.Square;
        var frame = port.CropPosts[^1].Crop.Frame;
        Assert.Equal(frame.Width, frame.Height, 9);
        Assert.Equal(1.0, m.CropRatio);
    }

    [Fact]
    public void Swap_InvertsTheRatio()
    {
        var (m, _) = Open();
        m.CropAspectLocked = true;
        m.CropAspect = AspectPreset.ThreeTwo;
        m.SwapCropAspect();
        Assert.Equal(2.0 / 3, m.CropRatio!.Value, 9);
    }

    [Fact]
    public void Reset_IsTheWholePhotographAtNoAngle()
    {
        var (m, port) = Open();
        m.CropAngle = 12;
        m.ResetCrop();
        Assert.Equal(new DevelopCrop(0, new RectD(64, 128, 512, 384)), port.CropPosts[^1].Crop);
    }

    [Fact]
    public void ARefusedCropMode_IsRolledBack()
    {
        var faults = new List<Exception>();
        var port = new FakeDevelopPort { UpdateCropThrows = new InvalidOperationException("beyond the document limits") };
        var m = new DevelopPanelViewModel(port, faults.Add);
        m.CropMode = true;
        Assert.False(m.CropMode);
        Assert.Single(faults);
    }

    [Fact]
    public void ChoosingAnAspectUnlocked_StillEntersCropMode()
    {
        var (m, _) = Open();
        m.CropAspect = AspectPreset.Square;
        Assert.True(m.CropMode);
    }

    [Fact]
    public void Straightening_EntersCropMode()
    {
        var (m, _) = Open();
        m.Straightening = true;
        Assert.True(m.CropMode);
    }

    [Fact]
    public void TheVignetteSliders_PostClampedParameters()
    {
        var (m, port) = Open();
        m.VignetteAmount = -150;
        m.VignetteFeather = 30;
        Assert.Equal(-100, port.Current.Effects.Vignette.Amount);
        Assert.Equal(30, port.Current.Effects.Vignette.Feather);
    }

    [Fact]
    public void Free_HasNoRatio_EvenLocked()
    {
        var (m, _) = Open();
        m.CropAspectLocked = true;
        m.CropAspect = AspectPreset.Free;
        Assert.Null(m.CropRatio);
    }

    [Fact]
    public void Custom_TakesATypedRatio()
    {
        var (m, _) = Open();
        m.CropAspectLocked = true;
        m.SetCustomAspect(5, 2);
        Assert.Equal(AspectPreset.Custom, m.CropAspect);
        Assert.Equal(2.5, m.CropRatio!.Value, 9);
    }
}
