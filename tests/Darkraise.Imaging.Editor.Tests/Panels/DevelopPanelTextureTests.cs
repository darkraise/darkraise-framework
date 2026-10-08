using Darkraise.Imaging.Develop;
using Darkraise.Imaging.Editor.Panels;
using Darkraise.Imaging.Editor.Testing.Fakes;
using Darkraise.Win32UI.Controls;
using Xunit;

namespace Darkraise.Imaging.Editor.Tests.Panels;

public sealed class DevelopPanelTextureTests
{
    private static readonly string[] NewProperties =
    [
        nameof(DevelopPanelViewModel.Texture),
        nameof(DevelopPanelViewModel.NoiseLuminanceDetail),
        nameof(DevelopPanelViewModel.NoiseLuminanceContrast),
        nameof(DevelopPanelViewModel.NoiseColorDetail),
        nameof(DevelopPanelViewModel.NoiseColorSmoothness),
    ];

    private static DevelopPresetsViewModel NoPresets(DevelopPanelViewModel model) =>
        new(
            new DevelopPresetStore(Path.Combine(Path.GetTempPath(), "df-develop-texture-" + Path.GetRandomFileName())),
            model,
            DevelopPresetSourceKind.Any,
            _ => { }
        );

    private static (Panel Host, IDisposable Attachment, FakeDevelopPort Port) Attach(bool altHeld)
    {
        var port = new FakeDevelopPort();
        var host = new Panel();
        var model = new DevelopPanelViewModel(port);
        var attachment = DevelopPanelView.Attach(
            host,
            model,
            NoPresets(model),
            _ => false,
            (_, _) => { },
            altHeld ? () => KeyModifiers.Alt : () => KeyModifiers.None
        );
        return (host, attachment, port);
    }

    private static void Set(DevelopPanelViewModel model, string property, double value)
    {
        switch (property)
        {
            case nameof(DevelopPanelViewModel.Texture):
                model.Texture = value;
                break;
            case nameof(DevelopPanelViewModel.NoiseLuminanceDetail):
                model.NoiseLuminanceDetail = value;
                break;
            case nameof(DevelopPanelViewModel.NoiseLuminanceContrast):
                model.NoiseLuminanceContrast = value;
                break;
            case nameof(DevelopPanelViewModel.NoiseColorDetail):
                model.NoiseColorDetail = value;
                break;
            case nameof(DevelopPanelViewModel.NoiseColorSmoothness):
                model.NoiseColorSmoothness = value;
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(property));
        }
    }

    private static double Get(DevelopPanelViewModel model, string property) =>
        property switch
        {
            nameof(DevelopPanelViewModel.Texture) => model.Texture,
            nameof(DevelopPanelViewModel.NoiseLuminanceDetail) => model.NoiseLuminanceDetail,
            nameof(DevelopPanelViewModel.NoiseLuminanceContrast) => model.NoiseLuminanceContrast,
            nameof(DevelopPanelViewModel.NoiseColorDetail) => model.NoiseColorDetail,
            nameof(DevelopPanelViewModel.NoiseColorSmoothness) => model.NoiseColorSmoothness,
            _ => throw new ArgumentOutOfRangeException(nameof(property)),
        };

    [Theory]
    [InlineData(nameof(DevelopPanelViewModel.Texture), 150, 100)]
    [InlineData(nameof(DevelopPanelViewModel.Texture), -150, -100)]
    [InlineData(nameof(DevelopPanelViewModel.NoiseLuminanceDetail), 120, 100)]
    [InlineData(nameof(DevelopPanelViewModel.NoiseLuminanceContrast), 150, 100)]
    [InlineData(nameof(DevelopPanelViewModel.NoiseColorDetail), 40, 40)]
    [InlineData(nameof(DevelopPanelViewModel.NoiseColorDetail), -5, 0)]
    [InlineData(nameof(DevelopPanelViewModel.NoiseColorSmoothness), 101, 100)]
    public void EachNewProperty_ClampsPostsAndRaises(string property, double set, double expected)
    {
        var port = new FakeDevelopPort();
        var model = new DevelopPanelViewModel(port);
        var raised = new List<string?>();
        model.PropertyChanged += (_, e) => raised.Add(e.PropertyName);

        Set(model, property, set);

        Assert.Equal(expected, Get(model, property));
        Assert.Contains(property, raised);
        Assert.NotNull(port.LastUpdate);
    }

    [Fact]
    public void TheNewProperties_ReachTheRecord()
    {
        var port = new FakeDevelopPort();
        var model = new DevelopPanelViewModel(port);

        model.Texture = -40;
        model.NoiseLuminanceDetail = 20;
        model.NoiseLuminanceContrast = 30;
        model.NoiseColorDetail = 60;
        model.NoiseColorSmoothness = 70;

        var p = port.LastUpdate!;
        Assert.Equal(-40, p.Presence.Texture);
        Assert.Equal(
            new NoiseReductionSettings
            {
                LuminanceDetail = 20,
                LuminanceContrast = 30,
                ColorDetail = 60,
                ColorSmoothness = 70,
            },
            p.Detail.NoiseReduction
        );
    }

    [Fact]
    public void ResetAndAdopt_RaiseTheNewProperties()
    {
        var model = new DevelopPanelViewModel(new FakeDevelopPort());
        var raised = new List<string?>();
        model.PropertyChanged += (_, e) => raised.Add(e.PropertyName);

        model.Adopt(DevelopParameters.Defaults with { Presence = new PresenceSettings { Texture = 25 } });
        model.Reset();

        foreach (string name in NewProperties)
            Assert.True(raised.Count(n => n == name) >= 2, $"{name} was not raised by both Adopt and Reset");
    }

    [Theory]
    [InlineData("Amount", SharpeningPreview.Amount)]
    [InlineData("Radius", SharpeningPreview.Radius)]
    [InlineData("Detail", SharpeningPreview.Detail)]
    [InlineData("Masking", SharpeningPreview.Masking)]
    public void AnAltPressOnASharpeningSlider_PreviewsThroughThePort(string label, SharpeningPreview mode)
    {
        var (host, attachment, port) = Attach(altHeld: true);
        using var _ = attachment;
        var slider = DevelopPanelView.SliderForTest(host, label);

        slider.BeginPress(MouseButton.Left);
        slider.EndPress(MouseButton.Left);

        Assert.Equal([mode, SharpeningPreview.None], port.Previews);
    }

    [Fact]
    public void APressWithoutAlt_PreviewsNothing()
    {
        var (host, attachment, port) = Attach(altHeld: false);
        using var _ = attachment;
        var slider = DevelopPanelView.SliderForTest(host, "Masking");

        slider.BeginPress(MouseButton.Left);
        slider.EndPress(MouseButton.Left);

        Assert.Empty(port.Previews);
    }

    [Fact]
    public void OnlyTheFourSharpeningSliders_NameAPreview()
    {
        var (host, attachment, _) = Attach(altHeld: false);
        using var _ = attachment;

        Assert.Equal(
            ["Amount", "Radius", "Detail", "Masking"],
            DevelopPanelView.SlidersForTest(host).Where(s => s.Preview != SharpeningPreview.None).Select(s => s.Name).ToArray()
        );
    }

    [Fact]
    public void APanelDetachedMidPress_EndsThePreviewItWasShowing()
    {
        var (host, attachment, port) = Attach(altHeld: true);
        DevelopPanelView.SliderForTest(host, "Masking").BeginPress(MouseButton.Left);

        attachment.Dispose();

        Assert.Equal([SharpeningPreview.Masking, SharpeningPreview.None], port.Previews);
    }

    [Fact]
    public void APanelDetachedWithNoPressHeld_SendsNoPreview()
    {
        var (_, attachment, port) = Attach(altHeld: true);

        attachment.Dispose();

        Assert.Empty(port.Previews);
    }
}
