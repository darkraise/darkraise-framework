// tests/Darkraise.Imaging.Editor.Tests/Tools/TextOptionsViewModelTests.cs
using Darkraise.Imaging.Editor.Tools;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Text;
using Xunit;

namespace Darkraise.Imaging.Editor.Tests.Tools;

/// <summary>
/// FR-TXT-02's eight properties. They are exactly <see cref="TextStyle"/>'s, so this view-model is a
/// projection of one rather than a parallel model — the mapping is where the mistakes would be.
/// </summary>
public sealed class TextOptionsViewModelTests
{
    [Fact]
    public void TheDefaultsAreAReadableFaceAtAReadableSize()
    {
        var vm = new TextOptionsViewModel();

        Assert.Equal("Segoe UI", vm.FontFamily);
        Assert.Equal(24, vm.SizePt);
        Assert.Equal(FontWeights.Regular, vm.Weight);
        Assert.Equal(FontStyle.Normal, vm.Style);
        Assert.Equal(TextAlignment.Left, vm.Alignment);
    }

    [Fact]
    public void EveryPropertyReachesTheStyleItBuilds()
    {
        var vm = new TextOptionsViewModel
        {
            FontFamily = "Arial",
            SizePt = 36,
            Weight = FontWeights.Bold,
            Style = FontStyle.Italic,
            Color = new ColorRgba(10, 20, 30, 255),
            Alignment = TextAlignment.Center,
            LineHeightFactor = 1.5,
            TrackingPerMille = 40,
        };

        var style = vm.ToStyle();

        Assert.Equal("Arial", style.FontFamily);
        Assert.Equal(36, style.SizePt);
        Assert.Equal(new FontWeight(700), style.Weight);
        Assert.Equal(FontStyle.Italic, style.Style);
        Assert.Equal(new ColorRgba(10, 20, 30, 255), style.Color);
        Assert.Equal(TextAlignment.Center, style.Alignment);
        Assert.Equal(1.5, style.LineHeightFactor);
        Assert.Equal(40, style.TrackingPerMille);
    }

    [Fact]
    public void AZeroLineHeightMeansAutomatic_BecauseANumberFieldHasNoNull()
    {
        // TextStyle.LineHeightFactor is nullable and null means "whatever the font's own metrics say".
        // A spinner cannot express that, so zero carries it — and must not reach the engine as a zero
        // line height, which would stack every line on top of the last.
        var vm = new TextOptionsViewModel { LineHeightFactor = 0 };

        Assert.Null(vm.ToStyle().LineHeightFactor);
    }

    [Fact]
    public void SizeIsClamped_SoANegativeOrAbsurdValueNeverReachesDirectWrite()
    {
        var vm = new TextOptionsViewModel();

        vm.SizePt = -5;
        Assert.Equal(TextOptionsViewModel.MinSizePt, vm.SizePt);

        vm.SizePt = 100_000;
        Assert.Equal(TextOptionsViewModel.MaxSizePt, vm.SizePt);
    }

    [Fact]
    public void AStyleReadBackIn_RoundTripsThroughTheViewModel()
    {
        // Re-entering a layer has to show that layer's styling in the strip, not the defaults the strip
        // happened to be left at.
        var original = new TextStyle
        {
            FontFamily = "Consolas",
            Weight = new FontWeight(600),
            Style = FontStyle.Oblique,
            SizePt = 18,
            Color = new ColorRgba(1, 2, 3, 200),
            Alignment = TextAlignment.Justify,
            LineHeightFactor = 2.0,
            TrackingPerMille = -15,
        };
        var vm = new TextOptionsViewModel();

        vm.LoadFrom(original);

        Assert.Equal(original, vm.ToStyle());
    }

    [Fact]
    public void AnAutomaticLineHeightSurvivesTheRoundTrip_AsZero()
    {
        var vm = new TextOptionsViewModel { LineHeightFactor = 1.5 };

        vm.LoadFrom(vm.ToStyle() with { LineHeightFactor = null });

        Assert.Equal(0, vm.LineHeightFactor);
        Assert.Null(vm.ToStyle().LineHeightFactor);
    }

    [Fact]
    public void ChangingAnyPropertyRaisesPropertyChanged()
    {
        // The controller's whole write-through path hangs off this: without the notification a font
        // chosen mid-edit would change nothing on screen until the next session.
        var vm = new TextOptionsViewModel();
        var seen = new List<string?>();
        vm.PropertyChanged += (_, e) => seen.Add(e.PropertyName);

        vm.FontFamily = "Arial";
        vm.SizePt = 30;
        vm.Weight = FontWeights.Bold;
        vm.Style = FontStyle.Italic;
        vm.Color = new ColorRgba(9, 9, 9, 255);
        vm.Alignment = TextAlignment.Center;
        vm.LineHeightFactor = 1.2;
        vm.TrackingPerMille = 3;

        Assert.Equal(
            [
                nameof(TextOptionsViewModel.FontFamily),
                nameof(TextOptionsViewModel.SizePt),
                nameof(TextOptionsViewModel.Weight),
                nameof(TextOptionsViewModel.Style),
                nameof(TextOptionsViewModel.Color),
                nameof(TextOptionsViewModel.Alignment),
                nameof(TextOptionsViewModel.LineHeightFactor),
                nameof(TextOptionsViewModel.TrackingPerMille),
            ],
            seen
        );
    }

    [Fact]
    public void SettingAPropertyToWhatItAlreadyIs_RaisesNothing()
    {
        // Otherwise the write-through would re-style the live session on every rebuild of the strip.
        var vm = new TextOptionsViewModel { FontFamily = "Arial" };
        var seen = new List<string?>();
        vm.PropertyChanged += (_, e) => seen.Add(e.PropertyName);

        vm.FontFamily = "Arial";

        Assert.Empty(seen);
    }
}
