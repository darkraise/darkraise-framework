using Darkraise.Imaging.Editor.Panels;
using Darkraise.Imaging.Editor.Testing.Fakes;
using Darkraise.Imaging.Develop;
using Xunit;

namespace Darkraise.Imaging.Editor.Tests.Panels;

public sealed class DevelopPanelViewModelDetailTests
{
    private static readonly string[] Names =
    [
        nameof(DevelopPanelViewModel.Clarity),
        nameof(DevelopPanelViewModel.Dehaze),
        nameof(DevelopPanelViewModel.SharpenAmount),
        nameof(DevelopPanelViewModel.SharpenRadius),
        nameof(DevelopPanelViewModel.SharpenDetail),
        nameof(DevelopPanelViewModel.SharpenMasking),
        nameof(DevelopPanelViewModel.NoiseLuminance),
        nameof(DevelopPanelViewModel.NoiseColor),
    ];

    [Fact]
    public void EveryDetailControl_MapsOntoTheParameterRecord()
    {
        var port = new FakeDevelopPort();
        var vm = new DevelopPanelViewModel(port)
        {
            Clarity = 11,
            Dehaze = -12,
            SharpenAmount = 13,
            SharpenRadius = 1.4,
            SharpenDetail = 15,
            SharpenMasking = 16,
            NoiseLuminance = 17,
            NoiseColor = 18,
        };

        var p = port.LastUpdate!;
        Assert.Equal(11, p.Presence.Clarity);
        Assert.Equal(-12, p.Presence.Dehaze);
        Assert.Equal(13, p.Detail.Sharpening.Amount);
        Assert.Equal(1.4, p.Detail.Sharpening.Radius);
        Assert.Equal(15, p.Detail.Sharpening.Detail);
        Assert.Equal(16, p.Detail.Sharpening.Masking);
        Assert.Equal(17, p.Detail.NoiseReduction.Luminance);
        Assert.Equal(18, p.Detail.NoiseReduction.Color);
        Assert.Equal(1.4, vm.SharpenRadius);
    }

    [Theory]
    [InlineData(nameof(DevelopPanelViewModel.Clarity), -100.0, 100.0)]
    [InlineData(nameof(DevelopPanelViewModel.Dehaze), -100.0, 100.0)]
    [InlineData(nameof(DevelopPanelViewModel.SharpenAmount), 0.0, 150.0)]
    [InlineData(nameof(DevelopPanelViewModel.SharpenRadius), 0.5, 3.0)]
    [InlineData(nameof(DevelopPanelViewModel.SharpenDetail), 0.0, 100.0)]
    [InlineData(nameof(DevelopPanelViewModel.SharpenMasking), 0.0, 100.0)]
    [InlineData(nameof(DevelopPanelViewModel.NoiseLuminance), 0.0, 100.0)]
    [InlineData(nameof(DevelopPanelViewModel.NoiseColor), 0.0, 100.0)]
    public void EveryDetailSlider_ClampsToTheRangeTheEngineValidates(
        string name,
        double min,
        double max
    )
    {
        var port = new FakeDevelopPort();
        var vm = new DevelopPanelViewModel(port);
        var property = typeof(DevelopPanelViewModel).GetProperty(name)!;

        property.SetValue(vm, max + 1000);
        Assert.Equal(max, (double)property.GetValue(vm)!);
        port.LastUpdate!.Validate();

        property.SetValue(vm, min - 1000);
        Assert.Equal(min, (double)property.GetValue(vm)!);
        port.LastUpdate!.Validate();
    }

    [Fact]
    public void Reset_ClearsTheDetailControls_AndRaisesEveryOne()
    {
        var port = new FakeDevelopPort();
        var vm = new DevelopPanelViewModel(port)
        {
            Clarity = 30,
            SharpenAmount = 40,
            SharpenRadius = 2,
            NoiseColor = 20,
        };
        var raised = new List<string?>();
        vm.PropertyChanged += (_, e) => raised.Add(e.PropertyName);

        vm.Reset();

        Assert.Equal(DevelopParameters.Defaults, port.LastUpdate);
        Assert.Equal(1.0, vm.SharpenRadius);
        foreach (string name in Names)
            Assert.Contains(name, raised);
    }

    [Fact]
    public void Adopt_LoadsAndRaisesEveryDetailControl()
    {
        var vm = new DevelopPanelViewModel(new FakeDevelopPort());
        var raised = new List<string?>();
        vm.PropertyChanged += (_, e) => raised.Add(e.PropertyName);

        vm.Adopt(
            DevelopParameters.Defaults with
            {
                Presence = new PresenceSettings { Dehaze = 15 },
                Detail = new DetailSettings
                {
                    NoiseReduction = new NoiseReductionSettings { Color = 35 },
                },
            }
        );

        Assert.Equal(15, vm.Dehaze);
        Assert.Equal(35, vm.NoiseColor);
        foreach (string name in Names)
            Assert.Contains(name, raised);
    }

    [Fact]
    public void RestoreApplied_PutsTheDetailControlsBack_AndRaisesEveryOne()
    {
        var vm = new DevelopPanelViewModel(new FakeDevelopPort()) { SharpenAmount = 40 };
        vm.Adopt(
            DevelopParameters.Defaults with
            {
                Detail = new DetailSettings { Sharpening = new SharpeningSettings { Amount = 90 } },
            }
        );
        var raised = new List<string?>();
        vm.PropertyChanged += (_, e) => raised.Add(e.PropertyName);

        Assert.True(vm.RestoreApplied());

        Assert.Equal(40, vm.SharpenAmount);
        foreach (string name in Names)
            Assert.Contains(name, raised);
    }

    [Fact]
    public void EachDetailControl_RaisesItsOwnChange()
    {
        var vm = new DevelopPanelViewModel(new FakeDevelopPort());
        var raised = new List<string?>();
        vm.PropertyChanged += (_, e) => raised.Add(e.PropertyName);

        foreach (string name in Names)
            typeof(DevelopPanelViewModel).GetProperty(name)!.SetValue(vm, 1.5);

        Assert.Equal(Names, raised.Where(n => Names.Contains(n)).ToArray());
    }
}
