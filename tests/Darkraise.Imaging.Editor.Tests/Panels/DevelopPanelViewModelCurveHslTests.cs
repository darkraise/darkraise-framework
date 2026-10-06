using Darkraise.Imaging.Editor.Panels;
using Darkraise.Imaging.Develop;
using Darkraise.Imaging.Primitives;
using Xunit;

namespace Darkraise.Imaging.Editor.Tests.Panels;

public sealed class DevelopPanelViewModelCurveHslTests
{
    private static DevelopCurve Curve(params (double X, double Y)[] points) =>
        new([.. points.Select(p => new PointD(p.X, p.Y))]);

    [Fact]
    public void ACurveSlider_PostsTheToneCurveGroup()
    {
        var port = new RecordingDevelopPort();
        var vm = new DevelopPanelViewModel(port) { CurveShadows = 40 };

        Assert.Equal(40, port.Posts[^1].ToneCurve.Shadows);
        Assert.Equal(40, vm.CurveShadows);
    }

    [Fact]
    public void SplitSliders_StopAgainstTheirNeighbours()
    {
        var port = new RecordingDevelopPort();
        var vm = new DevelopPanelViewModel(port) { MidtoneSplit = 10 };
        Assert.Equal(25 + DevelopPanelViewModel.SplitGap, vm.MidtoneSplit);

        vm.ShadowSplit = 80;
        Assert.Equal(vm.MidtoneSplit - DevelopPanelViewModel.SplitGap, vm.ShadowSplit);

        vm.HighlightSplit = 200;
        Assert.Equal(DevelopPanelViewModel.MaxSplit, vm.HighlightSplit);

        port.Posts[^1].Validate();
    }

    [Fact]
    public void HslSliders_ReadAndWriteTheSelectedMode()
    {
        var port = new RecordingDevelopPort();
        var vm = new DevelopPanelViewModel(port) { HslMode = HslMode.Saturation };

        vm.SetHsl(HslBandId.Blue, -60);

        Assert.Equal(-60, port.Posts[^1].Hsl.Blue.Saturation);
        Assert.Equal(0, port.Posts[^1].Hsl.Blue.Hue);
        Assert.Equal(-60, vm.GetHsl(HslBandId.Blue));
        vm.HslMode = HslMode.Hue;
        Assert.Equal(0, vm.GetHsl(HslBandId.Blue));
    }

    [Fact]
    public void SwitchingTheHslMode_PostsNothing()
    {
        var port = new RecordingDevelopPort();
        var vm = new DevelopPanelViewModel(port);
        int before = port.Posts.Count;

        vm.HslMode = HslMode.Luminance;

        Assert.Equal(before, port.Posts.Count);
    }

    [Fact]
    public void ACurveEdit_PostsEveryChannel_AndIdentityChannelsAsNull()
    {
        var port = new RecordingDevelopPort();
        var vm = new DevelopPanelViewModel(port);
        vm.Curves.Red.AddPoint(new PointD(0.5, 0.7));

        vm.OnCurveEdited();

        var tc = port.Posts[^1].ToneCurve;
        Assert.Null(tc.Composite);
        Assert.Equal(3, tc.Red!.Points.Length);
        Assert.Null(tc.Green);
        Assert.Null(tc.Blue);
    }

    [Fact]
    public void ARolledBackEdit_PostsTheRolledBackCurve()
    {
        var port = new RecordingDevelopPort();
        var vm = new DevelopPanelViewModel(port);
        var id = vm.Curves.Composite.AddPoint(new PointD(0.5, 0.7))!.Value;
        vm.OnCurveEdited();
        Assert.NotNull(port.Posts[^1].ToneCurve.Composite);

        vm.Curves.Composite.RemovePoint(id); // what the control does on Escape
        vm.OnCurveEdited();

        Assert.Null(port.Posts[^1].ToneCurve.Composite);
    }

    [Fact]
    public void AnotherSetter_DoesNotReloadTheCurves()
    {
        var port = new RecordingDevelopPort();
        var vm = new DevelopPanelViewModel(port);
        var id = vm.Curves.Composite.AddPoint(new PointD(0.5, 0.7))!.Value;
        vm.OnCurveEdited();

        vm.Contrast = 10;
        vm.SetHsl(HslBandId.Red, 5);

        Assert.Contains(vm.Curves.Composite.Points, p => p.Id == id);
    }

    [Fact]
    public void OpeningOnACurvedDocument_SeedsTheEditor()
    {
        var port = new RecordingDevelopPort
        {
            Current = DevelopParameters.Defaults with
            {
                ToneCurve = new ToneCurveSettings { Blue = Curve((0, 0), (0.5, 0.4), (1, 1)) },
            },
        };

        var vm = new DevelopPanelViewModel(port);

        Assert.Equal(3, vm.Curves.Blue.Points.Count);
        Assert.True(vm.Curves.Composite.IsIdentity);
    }

    [Fact]
    public void AdoptAndRestoreApplied_LoadTheCurves()
    {
        var port = new RecordingDevelopPort();
        var vm = new DevelopPanelViewModel(port);
        var curved = DevelopParameters.Defaults with
        {
            ToneCurve = new ToneCurveSettings { Green = Curve((0, 0), (0.5, 0.6), (1, 1)) },
        };

        vm.Adopt(curved);
        Assert.Equal(3, vm.Curves.Green.Points.Count);

        Assert.True(vm.RestoreApplied());
        Assert.True(vm.Curves.Green.IsIdentity);
    }

    [Fact]
    public void Reset_ClearsCurveAndHsl()
    {
        var port = new RecordingDevelopPort();
        var vm = new DevelopPanelViewModel(port) { CurveLights = 20 };
        vm.SetHsl(HslBandId.Green, 30);
        vm.Curves.Red.AddPoint(new PointD(0.5, 0.7));
        vm.OnCurveEdited();

        vm.Reset();

        Assert.Equal(new ToneCurveSettings(), port.Posts[^1].ToneCurve);
        Assert.Equal(new HslSettings(), port.Posts[^1].Hsl);
        Assert.True(vm.Curves.Red.IsIdentity);
    }

    [Fact]
    public void TheUiState_SeedsAndRecordsModeAndChannel()
    {
        var ui = new DevelopPanelUiState
        {
            HslMode = HslMode.Luminance,
            CurveChannel = CurveChannel.Green,
        };
        var vm = new DevelopPanelViewModel(new RecordingDevelopPort(), null, ui);

        Assert.Equal(HslMode.Luminance, vm.HslMode);
        Assert.Equal(CurveChannel.Green, vm.Curves.ActiveChannel);

        vm.HslMode = HslMode.Hue;
        vm.CurveChannel = CurveChannel.Blue;

        Assert.Equal(HslMode.Hue, ui.HslMode);
        Assert.Equal(CurveChannel.Blue, ui.CurveChannel);
        Assert.Equal(CurveChannel.Blue, vm.Curves.ActiveChannel);
    }
}
